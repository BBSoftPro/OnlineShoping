# OnlineShoping

## Inventory authorization

Ordering uses a short-lived service JWT for product stock increases and decreases. Products requires its `inventory.write` scope, so customer JWTs cannot call those endpoints directly. Stock checks still use the customer's JWT.

The services use the existing `Jwt:Key` by default, so local configuration does not need to change. For deployment, set the same `InventoryAuth__SigningKey` in both Ordering and products through environment configuration to give inventory tokens a separate signing key. Keep that key out of source control.

Customer-facing routes use JWT authorization and do not require `X-Secret-Key`. The key is still required for internal stock mutation and `/api/dev` routes. Never include it in a mobile app.

## Tests

Run the Identity login API tests with `dotnet test Identity.Tests/Identity.Tests.csproj`. They use an in-memory Identity database and do not need SQL Server.
