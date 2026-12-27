# Backend Engineering Portfolio — Muhammad Hamza Sajjad

[![Build and API integration tests](https://github.com/HamzaSajjad77/backend-engineering-portfolio/actions/workflows/ci.yml/badge.svg)](https://github.com/HamzaSajjad77/backend-engineering-portfolio/actions/workflows/ci.yml)

Two independent ASP.NET Core 8 sample services demonstrating business workflow correctness, REST contracts and reliable integration patterns. They use synthetic data and were created with ChatGPT assistance for portfolio purposes. They are not copied from or affiliated with any employer, client, or government system.

| Project | Demonstrates |
|---|---|
| [Invoice Gateway](src/InvoiceGateway/README.md) | Invoice validation, server-calculated totals, request idempotency, simulated integration, auditable state changes and pagination |
| [Stockroom](src/Stockroom/README.md) | All-or-nothing reservation, duplicate SKU normalization, retry-safe order transitions, concurrent oversell prevention |

## Quick start

Install [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and Python 3.10+ for integration tests.

```sh
dotnet run --project src/InvoiceGateway --urls http://localhost:5081
# In a separate terminal
dotnet run --project src/Stockroom --urls http://localhost:5082
```

Each service starts with in-memory state, reset on restart. No external services, credentials or databases are needed.

Run the HTTP contract tests on a clean process for each service:

```sh
dotnet build src/InvoiceGateway
dotnet build src/Stockroom
python tests/smoke.py InvoiceGateway
python tests/smoke.py Stockroom
```

The included GitHub Actions workflow builds and runs both suites on pushes and pull requests. Both projects passed the initial build and HTTP integration test suite. View the workflow badge for the current status.

## Design tradeoffs

The services use ASP.NET Core Minimal APIs, immutable records and a single synchronized state store per process. This illustrates atomic business operations without external dependencies. It is deliberately a small educational implementation, **not a production deployment**. A real multi-instance system should use a transactional database, database-level uniqueness and concurrency controls, durable idempotency records, authentication/authorization, structured logging, monitoring, rate limiting and integration-specific retry/security policies.

Portfolio website source is in `docs/` and is compatible with static hosting (including GitHub Pages from the main branch's `/docs` directory).

## About the developer

Muhammad Hamza Sajjad — backend software engineer in Lahore, Pakistan. Professional experience with C#, ASP.NET, EF/EF Core, SQL Server, Oracle, ERP workflows, REST integrations, and modernization of existing .NET applications.

Contact: hamxasajjad7@gmail.com

## Portfolio website

**[Visit my live portfolio website](https://hamzasajjad77.github.io/backend-engineering-portfolio/)**

The responsive portfolio is hosted on GitHub Pages from the `main` branch’s `/docs` folder.

[Browse the portfolio source](docs/index.html) · [Build and test workflow](.github/workflows/ci.yml)
