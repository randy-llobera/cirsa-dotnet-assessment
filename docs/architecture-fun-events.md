# FunEvents Architecture

## 1. Purpose, Scope, and Architectural Drivers

FunEvents sells tickets through its own online portal, customer-service offices worldwide, and external Partner portals or point-of-sale (POS) applications. Partners retain their own buyer experience while integrating with FunEvents' central ticketing capabilities.

FunEvents is the central authority for Events, Tickets, availability, Reservations, Payments, and completed sales. The primary architectural invariant is that a Ticket must never be reserved or sold to two buyers at the same time. Every channel therefore uses the same Booking rules.

> Correctness takes priority over accepting every request: returning no availability is preferable to double selling.

### 1.1 Functional Requirements

| ID   | Requirement                                                                                                                               |
| ---- | ----------------------------------------------------------------------------------------------------------------------------------------- |
| FR-1 | Support ticket sales through the FunEvents web portal, customer-service offices, Partner portals, and Partner office or POS applications. |
| FR-2 | Allow Partners to integrate FunEvents ticketing into their own buyer experience.                                                          |
| FR-3 | Allow channels to discover Events and check indicative availability.                                                                      |
| FR-4 | Allow channels to create one temporary, expiring Reservation for one or more Tickets for a known User.                                    |
| FR-5 | Complete a sale only after a provider-confirmed Payment, creating one Order and marking its Tickets as Sold.                              |
| FR-6 | Make expired or cancelled Reservations stop blocking Tickets.                                                                             |

### 1.2 Non-Functional Requirements

| Priority | Quality goal                 | Architectural response                                                                                                                              |
| -------- | ---------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1        | Correctness                  | PostgreSQL is authoritative for availability. Reservation and Order operations use short transactions and row locks.                                |
| 2        | Availability                 | Stateless services can scale horizontally. Search or administration failures should not prevent booking tickets for a known Event.                  |
| 3        | Scalability                  | Read-heavy discovery and consistency-sensitive Booking are separated so they can scale independently.                                               |
| 4        | Reliable integration         | Versioned JSON APIs, idempotency, bounded retries, timeouts, and current-state responses support Partner and POS clients.                           |
| 5        | Security                     | Authentication, scoped authorization, HTTPS, protected provider callbacks, and tokenized payment capture protect channels and payment interactions. |
| 6        | Traceability and operability | Audit records, structured logs, traces, metrics, and reconciliation make failures and contention visible.                                           |

### 1.3 Assumptions

FunEvents is the availability authority; Reservations temporarily claim one or more individual Tickets; Partners need stable integration contracts but may use their own discovery experience.

### 1.4 Out of Scope

Seat maps, sections, Ticket categories, dynamic pricing, promotions, taxes, currencies, refunds, fraud detection, entry validation, complex User management, and production deployment automation.

---

## 2. Architecture Overview

### 2.1 System Context and External Integrations

```mermaid
flowchart LR
    Customer[Customer]
    Staff[Customer-service staff]
    Partner[Partner backend or POS]
    Identity[Identity provider]
    PaymentProvider[External payment provider]

    subgraph FunEvents[FunEvents ticketing platform]
        Platform[Central ticketing capabilities]
    end

    Customer -->|FunEvents portal| Platform
    Staff -->|Office application| Platform
    Partner -->|Versioned HTTPS APIs| Platform
    Customer -->|authenticate| Identity
    Staff -->|authenticate| Identity
    Partner -->|obtain scoped integration token| Identity
    Identity -->|token validation metadata| Platform
    Platform -->|payment request| PaymentProvider
    PaymentProvider -->|signed result callback| Platform
```

| Communication partner        | Purpose and interface                                                                                                                                                                       |
| ---------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| FunEvents portal             | First-party browsing, Reservation, and purchase experience through versioned JSON APIs over HTTPS.                                                                                          |
| Customer-service application | Staff-assisted sales through versioned JSON APIs over HTTPS with staff and SalesChannel authorization.                                                                                      |
| Partner backend or POS       | Partner backends preferably use server-to-server versioned JSON APIs over HTTPS. POS clients may connect directly or through Partner infrastructure and may have intermittent connectivity. |
| Identity provider            | OAuth 2.0 / OpenID Connect authentication and access tokens.                                                                                                                                |
| Payment provider             | Hosted capture or tokenization plus a signature-verified callback for payment outcomes.                                                                                                     |

> Cached Event data may be displayed during a connection problem, but a Reservation or purchase always requires connectivity to FunEvents.

### 2.2 Logical Architecture

```mermaid
flowchart LR
    subgraph Channels[Sales channels]
        Web[FunEvents portal]
        Office[Customer-service applications]
        PartnerClients[Partner portals and POS]
    end

    Gateway[HTTPS API entry point]

    subgraph Services[FunEvents services]
        Event[Event Service]
        Search[Search Service]
        Booking[Booking Service]
        PartnerSvc[Partner Service]
        Payment[Payment Service]
    end

    subgraph Background[Service-owned background jobs]
        ExpiryJob[Booking reservation housekeeping]
        ReconcileJob[Payment reconciliation]
    end

    Postgres[(Shared PostgreSQL)]
    Redis[(Optional Redis cache)]
    Provider[External payment provider]

    Web --> Gateway
    Office --> Gateway
    PartnerClients --> Gateway
    Gateway --> Event
    Gateway --> Search
    Gateway --> Booking
    Gateway --> PartnerSvc

    Event --> Postgres
    Search --> Postgres
    Booking --> Postgres
    PartnerSvc --> Postgres
    Payment --> Postgres

    Search -. caches Event and Search data .-> Redis
    Booking -->|create pending payment| Payment
    Payment -->|process payment| Provider
    Provider -->|result callback| Payment
    Payment -->|notify confirmed payment| Booking
    ExpiryJob --> Postgres
    ReconcileJob --> Postgres
    ReconcileJob -->|retry completion| Booking
    ReconcileJob -->|compensation request| Provider
```

| Service | Responsibility                                                                                                |
| ------- | ------------------------------------------------------------------------------------------------------------- |
| Event   | Manages Events, Venues, Performers, and initial Ticket creation.                                              |
| Search  | Provides read-heavy Event discovery and may maintain derived search data or cache entries.                    |
| Booking | Owns authoritative availability, Reservations, Orders, and Ticket sale-state changes. Orchestrates purchases. |
| Partner | Manages Partners, first-party and external SalesChannels, permissions, and configuration.                     |
| Payment | Records Payment attempts and outcomes; isolates provider-specific behavior from Booking.                      |

> The API entry point applies request validation and rate limits.

### 2.3 Core Decisions and Technology Choices

The services are independently deployable, but use one shared PostgreSQL database and schema. This is a deliberate pragmatic choice: Event, Ticket, Reservation, Payment, and Order data is tightly related, and relational integrity plus short ACID transactions is more valuable here than database-per-service autonomy. The cost is coordinated backward-compatible migrations, a shared database failure domain, and less service-level data independence.

Booking owns availability because one owner makes the no-double-sale rule explicit across every channel. Redis is optional, disposable infrastructure for Event and Search caching. It is never authoritative for availability, Reservations, or sales. Booking and Payment background jobs are operational components of their owning services.

| Concern                    | Proposed technology                                          | Reason                                                                                                 |
| -------------------------- | ------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------ |
| Service API implementation | .NET 10 or later, ASP.NET Core Minimal APIs                  | Provides a lightweight, modern implementation approach for the services.                               |
| Data persistence           | PostgreSQL                                                   | Provides transactions, foreign keys, row locks, constraints, and relational queries needed by Booking. |
| Optional read cache        | Redis                                                        | Suitable for disposable Event and Search caching.                                                      |
| Identity                   | External OAuth 2.0 / OpenID Connect identity provider        | Keeps credential management outside business services.                                                 |
| Payment capture            | External provider hosted capture or tokenization             | FunEvents does not receive or store raw card details.                                                  |
| Observability              | Structured logging, distributed tracing, metrics, and alerts | Supports diagnosis across channel, gateway, Booking, Payment, and provider interactions.               |

---

## 3. Domain, Data, and API Contracts

### 3.1 Domain and Data Rules

```mermaid
erDiagram
    VENUE o|--o{ EVENT : hosts
    PERFORMER }o--o{ EVENT : participates_in
    EVENT ||--|{ TICKET : offers

    USER ||--o{ RESERVATION : creates
    SALES_CHANNEL ||--o{ RESERVATION : originates
    PARTNER o|--|{ SALES_CHANNEL : operates

    RESERVATION ||--|{ RESERVATION_TICKET : contains
    TICKET ||--o{ RESERVATION_TICKET : participates_in

    RESERVATION ||--o{ PAYMENT : has
    RESERVATION ||--o| ORDER : becomes
    PAYMENT ||--o| ORDER : confirms
    USER ||--o{ ORDER : places
    ORDER o|--|{ TICKET : includes
```

### 3.2 Core Entities

This is a logical data model. The table lists architecture-relevant fields only, not a complete physical schema.

| Entity            | Core fields and relationships                                           |
| ----------------- | ----------------------------------------------------------------------- |
| Venue             | `Id`, `Name`                                                            |
| Performer         | `Id`, `Name`                                                            |
| Event             | `Id`, `EventCode`, `Name`, `StartsAtUtc`, `VenueId`                     |
| Ticket            | `Id`, `EventId`, required unique `TicketCode`, `Status`                 |
| User              | `Id`                                                                    |
| Partner           | `Id`, `Name`                                                            |
| SalesChannel      | `Id`, `Type`, `PartnerId` when external                                 |
| Reservation       | `Id`, `UserId`, `SalesChannelId`, `Status`, `ExpiresAtUtc`              |
| ReservationTicket | `ReservationId`, `TicketId`                                             |
| Payment           | `Id`, `ReservationId`, `Status`, `ProviderReference`, `ProviderEventId` |
| Order             | `Id`, `ReservationId`, `PaymentId`, `UserId`, `CompletedAtUtc`          |

Foreign keys preserve the relationships in the diagram. Important database guarantees are:

- `Ticket.TicketCode` is required and unique so channels can identify an individual Ticket through a stable external code.
- `Ticket.Status` has only the sale states `Available` and `Sold`; a Reservation claim does not change Ticket state. A Ticket is effectively claimed only while its Reservation has `Status = Active` and `ExpiresAtUtc` is later than PostgreSQL current UTC time.
- At most one Order per Reservation and at most one Order using a given Payment.
- Idempotency records keyed by caller, operation, and client-supplied key store the original request fingerprint and result. Reusing the same key with a different request fingerprint is rejected.
- Indexes for Ticket lookup by Event, ReservationTicket lookup by Ticket and Reservation, effective Reservation status and expiry checks, and successful Payments without Orders.
- The active-claim rule is enforced by Booking transactions and row locks, not by a time-dependent unique constraint.

### 3.3 API Contracts

| Caller            | Operation                        | Illustrative route                                                                                  | Notes                                                                         |
| ----------------- | -------------------------------- | --------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------- |
| Any sales channel | Discover or view Events          | `GET /v1/events`<br>`GET /v1/events/{eventCode}`                                                    | Discovery data may be cached.                                                 |
| Any sales channel | Check availability               | `GET /v1/events/{eventCode}/availability`                                                           | Informational only; Booking validates again when creating a Reservation.      |
| Any sales channel | Create or cancel Reservation     | `POST /v1/reservations`<br>`POST /v1/reservations/{reservationId}/cancel`                           | Creation includes known User, Ticket IDs, and an idempotency key.             |
| Any sales channel | Start purchase or get its result | `POST /v1/reservations/{reservationId}/purchase`<br>`GET /v1/reservations/{reservationId}/purchase` | Start returns current processing state; clients poll the result.              |
| Payment provider  | Report payment outcome           | Provider-specific HTTPS callback                                                                    | Terminates at Payment Service; signature and replay protection are mandatory. |
| Payment Service   | Notify payment completion        | Internal authenticated HTTPS notification to Booking                                                | Retryable; reconciliation handles failed delivery.                            |

> Partner and SalesChannel identity are derived from authenticated credentials rather than trusted solely from request body fields.

---

## 4. Critical Booking Flows

### 4.1 Create Reservation

```mermaid
sequenceDiagram
    actor Channel as Sales channel
    participant Gateway as API entry point
    participant Booking as Booking Service
    participant DB as PostgreSQL

    Channel->>Gateway: POST /v1/reservations + idempotency key
    Gateway->>Booking: Create Reservation
    Booking->>DB: Atomically create or find idempotency record
    alt Existing or in-progress matching request
        DB-->>Booking: Original or pending result
        Booking-->>Gateway: Current result
        Gateway-->>Channel: Current result
    else New request
        Booking->>DB: Lock Tickets by Ticket ID
        Booking->>DB: Validate unsold and no effective claim
        alt All Tickets available
            Booking->>DB: Save Reservation and ReservationTickets
            Booking->>DB: Commit transaction and idempotency result
            DB-->>Booking: Reservation and expiry
            Booking-->>Gateway: Reservation created
            Gateway-->>Channel: Reservation and expiry
        else Any Ticket unavailable
            Booking->>DB: Commit conflict result for idempotent retry
            Booking-->>Gateway: Availability conflict
            Gateway-->>Channel: Reservation not created
        end
    end
```

- A concurrent duplicate request with the same caller, operation, and key therefore waits for or retrieves the original result rather than creating a second Reservation.
- If any Ticket is unavailable, the whole Reservation fails with no partial claim.
- A Booking-owned housekeeping job transitions expired active Reservations to `Expired` in bounded batches for reporting and hygiene.
- Cancellation marks a Reservation `Cancelled` immediately. Neither action changes Ticket state.
- Natural expiry does not rely on a worker: once `ExpiresAtUtc` is no longer in the future according to PostgreSQL, the active Reservation no longer blocks its Tickets.

### 4.2 Payment Completion and Recovery

```mermaid
sequenceDiagram
    actor Channel as Sales channel
    participant Booking as Booking Service
    participant Payment as Payment Service
    participant Provider as Payment provider
    participant DB as PostgreSQL
    participant Reconcile as Payment reconciliation job

    Channel->>Booking: Start purchase
    Booking->>DB: Validate active, unexpired Reservation
    Booking->>Payment: Create or retrieve pending Payment
    Payment->>DB: Persist Pending Payment
    Payment-->>Booking: Payment pending
    Booking-->>Channel: Processing

    Payment->>Provider: Process payment
    Provider-->>Payment: Asynchronous result
    alt Payment confirmed
        Payment->>DB: Persist provider-confirmed result
        Payment->>Booking: Retryable completion notification
        Booking->>DB: Lock and revalidate Reservation
        alt Reservation active and unexpired
            Booking->>DB: Create Order, mark Tickets Sold, mark Reservation Completed
            Booking-->>Channel: Confirmed on later status query
        else Reservation expired or cancelled
            Booking-->>Payment: No Order can be created
            Payment->>DB: Record discrepancy or compensation case
        end
    else Payment declined or failed
        Payment->>DB: Persist final failure
    end

    opt Confirmed Payment notification failed or outcome unresolved
        Reconcile->>DB: Find successful Payments without Orders
        alt Reservation remains active and unexpired
            Reconcile->>Booking: Retry completion
        else Completion is impossible
            Reconcile->>Provider: Request compensation
        end
    end
```

- Booking locks and revalidates the Reservation. Only if it remains active and unexpired does Booking create an Order, mark Tickets Sold, and mark the Reservation `Completed` in one PostgreSQL transaction.
- Payment Service persists the provider-confirmed outcome before sending a retryable completion notification to Booking.
- There is no payment grace period. A provider-confirmed payment received after Reservation expiry or cancellation creates no Order. Payment records a compensation or manual-reconciliation case.

---

## 5. Quality Attributes and Tradeoffs

### Security and Authorization

- An external identity provider issues short-lived OAuth 2.0 / OpenID Connect JWT bearer tokens. The API entry point validates signature, issuer, audience, and expiration.
- Customers act only for themselves; staff act only through authorized SalesChannels; Partner backends use client-credentials tokens scoped to their Partner and permitted SalesChannels.
- A Partner may submit a valid known FunEvents User only from an authenticated, scoped integration.
- Payment callbacks require provider signature verification and replay protection.
- APIs use HTTPS, secrets remain outside source code, and raw card details never enter FunEvents systems.

### Resilience, Operations, and Scalability

- Booking and Payment use bounded retries with backoff and idempotency keys.
- If a Booking-to-Payment call has an ambiguous result, Booking returns `Processing` rather than creating another Payment attempt. Clients poll for the current purchase result.
- Audit records capture Reservation creation, cancellation, expiry, Payment outcomes, Order completion, and reconciliation actions.
- Important metrics include Reservation conflicts and expirations, Payment success or pending duration, duplicate requests, reconciliation backlog, invalid callbacks, and service or database availability failures.
- Reservation expiry is expected behavior and is measured rather than individually alerted.
- Services are stateless and can run in multiple instances. Search can scale for discovery without changing Booking capacity, although popular Events can still concentrate contention at PostgreSQL. **That is deliberate: correctness is preferred over accepting every request.**

### Key Tradeoffs and Evolution Triggers

| Risk or limitation                         | Current treatment                                                                             | Future trigger                                                                                                              |
| ------------------------------------------ | --------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------- |
| Shared database couples service changes    | Coordinate backward-compatible schema migrations and releases.                                | Service data needs become independently evolvable enough to justify stronger boundaries.                                    |
| High-demand Event contention               | Use deterministic row locking, short transactions, and clear availability-conflict responses. | Measured contention, database saturation, or demand patterns require admission control or a redesigned allocation strategy. |
| Payment confirmed after Reservation expiry | Create no Order; record a compensation or manual-reconciliation case.                         | Business policy requires an explicit grace period, automatic refund flow, or alternative fulfillment decision.              |
| Partner connectivity and retries           | Versioned APIs, idempotency, timeouts, current-state queries, and server-controlled expiry.   | Partner volume or offline requirements justify a dedicated asynchronous integration pattern.                                |

The architecture is intentionally evolutionary. It favors simple, explicit mechanisms for FunEvents' current needs and identifies the measurable conditions that would justify additional infrastructure or different service boundaries.
