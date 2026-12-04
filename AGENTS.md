# Repository Guide for AI Agents

This file gives coding agents the domain and architecture context needed to make safe, consistent changes in this repository. Read it before changing application code.

## Project at a glance

`MinimalAPI.sln` is a .NET 11 financial application. Its three primary business areas are people, accounts, and loans. Account and loan financial activity is integrated with a double-entry accounting model.

## Solution structure

| Project | Responsibility |
|---|---|
| `Minimal.Api` | ASP.NET Core Minimal API endpoints, feature handlers, validation, authentication, and application orchestration |
| `Minimal.DataAccess` | EF Core `ApplicationDbContext`, SQL Server persistence, entity configurations, migrations, seeds, and value generators |
| `Minimal.Domain` | Domain entities, enums, and identity domain types |
| `Minimal.IntegrationTest` | xUnit integration tests using the real API host and SQL Server |

Within `Minimal.Api`, business capabilities are organized under `Features/<FeatureName>`. A feature commonly contains its module/endpoints, commands and handlers, validators, queries and handlers, DTOs, and mapping code. Supporting features include authentication, banks, bank accounts, account/loan types, accounting transactions, and fund-account operations.

Typical request flow:

1. A feature module maps an authenticated HTTP endpoint.
2. The endpoint sends a MediatR command or query.
3. MediatR validation behaviors run FluentValidation validators.
4. The handler applies business rules and uses `ApplicationDbContext`.
5. Transactional requests implementing `ITransactionalRequest` run inside `TransactionBehavior`.

User-facing errors are handled by `ErrorHandlerMiddleware`; localized strings are in `Minimal.Api/Resources/SharedResource.fa.resx` and `SharedResource.en.resx`.

## Core domain areas

### People

`Person` stores member/person information and active status. People can be associated with accounts and bank accounts. The API feature is `Minimal.Api/Features/People`.

### Accounts

`Account` stores the operational account and its account type, people, dates, status, and related loans. Each account is associated with its own accounting `AccountDetail`.

Account opening, deposits, withdrawals, transfers, and closing with a non-zero balance produce accounting documents. Account balances are derived from account-detail document articles (`Credit - Debit`). Backdated withdrawals and transfers must be affordable at the transaction date and must not make a later balance negative. An account with any active related loan cannot be closed.

The relevant features are `Minimal.Api/Features/Accounts` and `Minimal.Api/Features/AccountTransactions`.

### Loans

`Loan` belongs to an `Account` and has its own accounting `AccountDetail`. Creating a loan generates installments and accounting documents. Payments are allocated to installments and create accounting documents; full payment closes the loan. Reversing a payment creates a reversal document and marks the original document as reversed. A payment must belong to the loan named in the reversal request.

Loan strategies are in `Minimal.Api/Features/Loans/Strategies`. The `GharzolHasanehLoanStrategy` is implemented; `StandardLoanStrategy` currently throws `NotImplementedException` and must not be assumed to be operational.

## Accounting model and invariants

- Each operational `Account` and each `Loan` has a one-to-one `AccountDetail` for its accounting activity.
- `Document` represents an accounting event; `DocumentArticle` contains its debit/credit rows and may reference an `AccountDetail` and/or an `AccountSubsid`.
- A valid document has at least one non-zero row, non-negative debit/credit amounts, and equal debit and credit totals. Reuse `DocumentValidator` and the existing accounting builders rather than hand-assembling unvalidated financial documents.
- Keep a financial command and its accounting records in the same database transaction. Preserve `ITransactionalRequest` on commands that need atomic writes.
- Preserve ownership boundaries: validate that related payments, accounts, and loans belong to the entity specified by the request.
- Account closure must remain blocked while a related loan is active.

## Change guidance

- Before editing a feature, inspect its endpoint module, command/query, handler, validator, DTO/mapper, domain entity/configuration, and integration tests as relevant.
- Follow existing feature organization and reuse existing handlers, accounting builders, validators, and error/localization patterns.
- Add user-visible error messages to both Persian and English resource files.
- If changing entity shape or relational mapping, inspect existing EF configurations and migrations; add a migration only when the schema actually changes.
- Keep changes focused. Do not edit generated `bin/` or `obj/` files.
- Do not put credentials, production connection strings, or other secrets in source or documentation.

## Tests and database safety

Integration tests run against SQL Server. By default, `Minimal.IntegrationTest` uses a database named `minimal_TestDB`; override its connection with `TEST_SQLSERVER_CONNECTION_STRING`. Never point integration tests at a production database.

The integration test collection is serialized because tests share a database. Tests should create unique records and clean up only the records they created; do not clear whole tables.

Useful commands:

```powershell
dotnet restore MinimalAPI.sln
dotnet build MinimalAPI.sln -c Release
dotnet test MinimalAPI.sln -c Release
```

For code changes, run the smallest relevant test set first, then the full suite when practical. The GitHub Actions workflow also builds, tests, and publishes the solution using .NET 11 and SQL Server.
