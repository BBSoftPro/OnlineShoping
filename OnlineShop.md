# OnlineShoping project analysis

## Overview

OnlineShoping is a .NET 8 solution with three ASP.NET Core Web APIs, a shared library, and an Identity API test project. It uses SQL Server through Entity Framework Core, JWT bearer authentication, Swagger, and a common API response/error format. The Android client is a separate repository, `BBSoftPro/OnlineShopAndroid`. The README documents inventory authorization and how to run the Identity tests.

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
4. Customer-facing routes use JWT authorization without `X-Secret-Key`. The key remains required for `/api/dev` and stock mutation routes. `Ordering` forwards the caller's bearer token for stock checks and uses a short-lived service token with `inventory.write` for stock changes. The product API requires that permission on its stock mutation endpoints.
5. A user can check and change the account's 2FA setting at `/api/account/mfa-status`. Changing it requires a verified, unexpired `ProfileUpdate` OTP ticket tied to the user and current JWT. The ticket is consumed and active refresh tokens are revoked. Login accepts only tickets created for the `Login` OTP purpose.

All three APIs use separate `DbContext` classes. Most pre-existing migration files are ignored by Git, so the full database schema setup is still not reproducible from the tracked repository. The persistent-cart migration is tracked as an exception.

## API surface

- Identity: `/api/auth` for registration, login, logout, refresh, and OTP; `GET` and `POST /api/account/mfa-status` for 2FA status and changes; `/api/roles` for administrator role operations.
- Products: `/api/products` for listing, details, create, update, bulk stock checks, and stock increase/decrease.
- Orders: `/api/orders` for creation, listing, detail, cancellation, and administrator status updates.
- Development controllers also exist under `/api/dev` in Identity and products.
- Ordering also exposes customer-owned carts at `GET /api/cart` and `PUT /api/cart`. The cart stores product IDs and quantities separately from submitted orders.

Swagger is enabled in development. Local HTTP endpoints do not redirect to HTTPS in Development so the Android debug app can reach them; other environments retain HTTPS redirection. Runtime configuration requires SQL Server connection strings, JWT settings, `ServiceSecretKey`, and the product API URL for `Ordering`; Identity also uses an OTP secret. Configuration files should be reviewed before deployment and secrets supplied through an appropriate secret store or environment variables.

## Key findings, in priority order

1. **Stock mutations now require a service token.** `products/Controllers/ProductsController.cs` requires `InventoryWrite` on both `increase-stock` and `decrease-stock`. Ordinary user JWTs are rejected. A separate `InventoryAuth__SigningKey` can be configured for deployment; without it, the services use the existing JWT key, which is present in tracked configuration and should be replaced before deployment.
2. **Order and stock updates can diverge.** `Ordering/Services/OrdersService.cs` saves a pending order before decrementing stock. The product calls and order database write are separate operations; failures can leave a rejected order, partial stock changes, or incomplete rollback. Restoring stock also stops on the first failed call. Use durable coordination and reconciliation for cross-service inventory changes.
3. **A failed stock decrement may return success.** In `products/Services/ProductsService.cs`, `DecreaseStockAsync` checks the affected row count, but when the product exists and is active with insufficient stock, it proceeds to return the unchanged quantity. Return an explicit insufficient-stock error whenever the update affects zero rows.
4. **Idempotency is conflict detection, not replay protection.** `Ordering/Services/OrdersService.cs` rejects a repeated key with a conflict response and relies on a pre-insert lookup. Concurrent requests can pass that lookup unless the database enforces uniqueness. Consider a unique constraint on customer/key and return the original result for a genuine retry.
5. **OTP delivery is development-only.** `Identity/Services/AuthService.cs` writes OTP codes to the console. The former debug logging of full bearer headers was removed. A real delivery method is needed before users can complete 2FA without access to the server console. No trusted-device exemption exists.
6. **Development and release readiness are limited.** `Identity.Tests` covers login, token authorization, and positive and negative 2FA setting cases, but there are no order or product tests. The new cart migration is tracked, while complete migration chains for the existing service schemas are not. Add focused tests for stock depletion, concurrent order creation, rollback, and authorization; document database setup and local configuration.

## Verification

`dotnet build OnlineShoping.sln --no-restore` with an isolated output directory succeeded with **0 errors**. `Identity.Tests` passed **21 tests** using an in-memory database. The Android debug app built and installed on a USB phone. No product or order database integration tests or automated end-to-end mobile login were run. Running APIs can lock normal Windows build outputs; stop them before a standard rebuild.

## Cart persistence update

- Commit `eddd250` (`feat(ordering): persist customer carts`) adds `CartItems`, an authenticated cart API, and a customer-scoped cart service. The API identifies the owner from the JWT; clients cannot supply another customer's ID.
- Ordering applies pending EF Core migrations at API startup with `Database.Migrate()`, including the `AddPersistentCart` migration. The database must be reachable when Ordering starts.
- The Android app loads the cart after authentication, saves cart changes through `PUT /api/cart`, and clears it after a successful order. The server remains the durable source, so the cart is available after a later login.
- The Android architecture refactor is committed and pushed to its separate repository as 9ac3e38 (`refactor(android): split shop UI into layers`). The last recorded `assembleDebug` succeeded before that commit; no build or tests were run during the commit task.
