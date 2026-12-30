# CIRSA .NET Engineer Technical Assessment

This repository contains both deliverables for the FunEvents technical assessment ([assessment instructions](docs/technical-assessment.pdf)).

The solution uses .NET 10, ASP.NET Core Minimal APIs, PostgreSQL, Entity Framework Core, and Docker Compose for local infrastructure.

## Part 1: Architecture

The complete Part 1 deliverable is [the FunEvents architecture](docs/architecture-fun-events.md).

It describes:

- The supported sales channels and Partner integration model.
- Service boundaries, shared PostgreSQL decision, and API contracts.
- The Event, Ticket, Reservation, Payment, and Order domain model.
- The business rules, idempotency, Reservation expiry, payment completion, security, and operational tradeoffs.

## Repository Contents

| Path                                                               | Purpose                                                   |
| ------------------------------------------------------------------ | --------------------------------------------------------- |
| [docs/architecture-fun-events.md](docs/architecture-fun-events.md) | Part 1 architecture.                                      |
| `src/ConsoleTester`                                                | Guided console client for the Part 2 demo.                |
| `src/FunEvents.Booking.Service`                                    | Booking API.                                              |
| `src/FunEvents.Payment.Service`                                    | Simulated Payment API and provider callback flow.         |
| `src/FunEvents.Repository`                                         | EF Core persistence model, migration, and demo seed data. |

## Part 2: Booking Journey Prototype

The Console Tester retrieves available Tickets, creates a Reservation, starts a Purchase, and polls Booking until it reports the resulting Order.

This is not a complete ticketing platform. Authentication, user and event administration, partner administration, a real payment provider, and production deployment are intentionally outside the prototype scope.

## Prerequisites

- .NET 10 SDK
- .NET EF Core CLI for .NET 10
- Docker with Docker Compose

## Configuration

- The Console Tester reads `Services:Booking:BaseUrl` (`http://localhost:5250`) from `appsettings.Development.json`.
- `DOTNET_ENVIRONMENT=Development` is set in `launchSettings.json`.
- Booking and Payment development settings are in their respective `appsettings.Development.json` files. Their database connection string and service URLs can be overridden using standard .NET configuration environment variables if needed.

## Start the application

From the repository root, restore dependencies and start PostgreSQL:

```sh
dotnet restore FunEvents.slnx
docker compose up -d
```

Apply the included migration. It creates the schema and seed data:

```sh
dotnet ef database update --project src/FunEvents.Repository
```

In separate terminals, start Booking and Payment. Keep both processes running while using the Console Tester:

```sh
dotnet run --project src/FunEvents.Booking.Service --launch-profile http
```

```sh
dotnet run --project src/FunEvents.Payment.Service --launch-profile http
```

Then start the Console Tester:

```sh
dotnet run --project src/ConsoleTester
```

To verify that the solution compiles before running it:

```sh
dotnet build FunEvents.slnx --no-restore
```

The local services use these default URLs:

- Booking Service: `http://localhost:5250`
- Payment Service: `http://localhost:5272`
- PostgreSQL: `localhost:5432`

## Run the Part 2 demo

The seeded data includes User ID `001`, Event code `MUSIC-FEST`, and four available Tickets.

Example:

```text
Event code: MUSIC-FEST
User ID: 001
Ticket Codes, separated by commas: MF-01, MF-02
```

- The console displays the available Tickets before asking for selection. It creates the Reservation, starts Payment, polls Booking while the demo provider completes its asynchronous callback, and prints a confirmed Order ID.
- The demo provider always confirms Payment. Error scenarios, failed Payments, expiration, and recovery are intentionally not demonstrated through the console.
- Each completed run sells the selected Tickets. Use another available Ticket for another run.

To return the local database to its initial seeded state, stop the services and run:

```sh
docker compose down -v
docker compose up -d
dotnet ef database update --project src/FunEvents.Repository
```
