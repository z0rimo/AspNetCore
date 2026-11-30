# Zolab.AspNetCore.Authentication.OAuth

Small helpers for ASP.NET Core OAuth authentication on .NET 10.

- `ClaimActions.MapJsonThirdKey(claimType, first, second, third)`: map `user[first][second][third]` to a claim.
- `QueryStringHelper`: move per-challenge parameters into the authorization query string.

```csharp
using Zolab.AspNetCore.Authentication.OAuth.Extensions;

options.ClaimActions.MapJsonThirdKey("nickname", "kakao_account", "profile", "nickname");
```

Upgrading from 0.0.x: see the [migration guide](https://github.com/z0rimo/AspNetCore/blob/main/docs/migration-0.1.md).
