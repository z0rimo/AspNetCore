# Zolab.AspNetCore.Authentication.Naver

NAVER Login (OAuth 2.0 authorization code flow) for ASP.NET Core on .NET 10.

```csharp
using Zolab.AspNetCore.Authentication.Naver.Extensions;

builder.Services.AddAuthentication()
    .AddNaver(options =>
    {
        options.ClientId = builder.Configuration["Authentication:Naver:ClientId"]!;
        options.ClientSecret = builder.Configuration["Authentication:Naver:ClientSecret"]!;
    });
```

Register `https://<your host>/signin-naver` as the callback URL in NAVER Developers, and choose profile items there.

| Claim | Source | Notes |
|---|---|---|
| `NameIdentifier` | `response.id` | Required. Unique per NAVER application. |
| `Name` | `response.name` | Only if shared. |
| `Email` | `response.email` | A contact address the user can change. **Not verified.** |

**Never sign a user in, or link accounts, because the email matches.** Use provider and `NameIdentifier`.

NAVER documents PKCE for its OpenID Connect endpoints but not for the OAuth 2.0 endpoints used here, so
`UsePkce` is off by default. This package does not implement NAVER's OpenID Connect flow.
