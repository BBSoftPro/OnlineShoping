# OnlineShoping project analysis

## Overview

OnlineShoping is a .NET 8 solution with three ASP.NET Core Web APIs, a shared library, and an Identity API test project. It uses SQL Server through Entity Framework Core, JWT bearer authentication, Swagger, and a common API response/error format. The repository contains backend services only; no frontend is present. The README documents inventory authorization and how to run the Identity tests.

| Project | Responsibility | Main code |
| --- | --- | --- |
| `Identity` | Registration, login, JWT/refresh tokens, OTP-based MFA, account and role management | `Identity/Services`, `Identity/Controllers`, `Identity/Data/ApplicationDbContext.cs` |
| `products` | Product catalog, pricing, availability, and stock changes | `products/Services/ProductsService.cs`, `products/Controllers/ProductsController.cs` |
| `Ordering` | Order creation, lookup, cancellation, status changes, and calls to the product API | `Ordering/Services/OrdersService.cs`, `Ordering/Controllers/OrdersController.cs` |
| `SharedLib` | Secret-key middleware, exception handling, request/response logging, filters, and response DTOs | `SharedLib/Middlewares`, `SharedLib/Filters` |

## Main flow

1. A client registers or logs in through `Identity`. JWTs carry the user ID, role, and an `amr` claim used by the MFA authorization policies. Refresh tokens and OTP tickets are stored in the identity database.
2. A client reads products through the product API. Administrators can create and update products.
3. A user creates an order with an `Idempotency-Key` header. `Ordering` calls the product API to check stock and current prices, saves a pending order, then calls the product API once per item to decrease stock. Cancellation and some status changes call the product API to restore stock.
4. Each API checks an `X-Secret-Key` header outside `/swagger`. `Ordering` forwards the caller's bearer token for stock checks and uses a short-lived service token with `inventory.write` for stock changes. The product API requires that permission on its stock mutation endpoints.

All three APIs use separate `DbContext` classes. The repository has no EF migration files, so database schema provisioning is not documented or reproducible from migrations in this tree.

## API surface

- Identity: `/api/auth` for registration, login, logout, refresh, and OTP; `/api/account/mfa-status`; `/api/roles` for administrator role operations.
- Products: `/api/products` for listing, details, create, update, bulk stock checks, and stock increase/decrease.
- Orders: `/api/orders` for creation, listing, detail, cancellation, and administrator status updates.
- Development controllers also exist under `/api/dev` in Identity and products.

Swagger is enabled in development. Runtime configuration requires SQL Server connection strings, JWT settings, `ServiceSecretKey`, and the product API URL for `Ordering`; Identity also uses an OTP secret. Configuration files should be reviewed before deployment and secrets supplied through an appropriate secret store or environment variables.

## Key findings, in priority order

1. **Stock mutations now require a service token.** `products/Controllers/ProductsController.cs` requires `InventoryWrite` on both `increase-stock` and `decrease-stock`. Ordinary user JWTs are rejected. A separate `InventoryAuth__SigningKey` can be configured for deployment; without it, the services use the existing JWT key, which is present in tracked configuration and should be replaced before deployment.
2. **Order and stock updates can diverge.** `Ordering/Services/OrdersService.cs` saves a pending order before decrementing stock. The product calls and order database write are separate operations; failures can leave a rejected order, partial stock changes, or incomplete rollback. Restoring stock also stops on the first failed call. Use durable coordination and reconciliation for cross-service inventory changes.
3. **A failed stock decrement may return success.** In `products/Services/ProductsService.cs`, `DecreaseStockAsync` checks the affected row count, but when the product exists and is active with insufficient stock, it proceeds to return the unchanged quantity. Return an explicit insufficient-stock error whenever the update affects zero rows.
4. **Idempotency is conflict detection, not replay protection.** `Ordering/Services/OrdersService.cs` rejects a repeated key with a conflict response and relies on a pre-insert lookup. Concurrent requests can pass that lookup unless the database enforces uniqueness. Consider a unique constraint on customer/key and return the original result for a genuine retry.
5. **Sensitive authentication data reaches console output.** `Identity/Services/AuthService.cs` writes OTP codes to the console, and `Identity/Program.cs` logs the full `Authorization` header for authenticated requests. Remove these paths before deployment; use a delivery provider for OTPs and redact credentials in logs.
6. **Development and release readiness are limited.** The `Identity.Tests` project covers login and token authorization, but there are no order or product tests or EF migration files. Add focused tests for stock depletion, concurrent order creation, rollback, and authorization; document database setup and local configuration.

## Verification

`dotnet build OnlineShoping.sln --no-restore -p:UseAppHost=false -p:OutputPath=bin/SolutionVerify/` succeeded with **0 errors**. `Identity.Tests` passed **18 tests** using an in-memory database. No product or order database integration tests were run.
