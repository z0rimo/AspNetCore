# Zolab.AspNetCore.Authentication.Kakao

Kakao Login (OAuth 2.0 authorization code flow) for ASP.NET Core on .NET 10.

```csharp
using Zolab.AspNetCore.Authentication.Kakao.Extensions;

builder.Services.AddAuthentication()
    .AddKakao(options =>
    {
        options.ClientId = builder.Configuration["Authentication:Kakao:ClientId"]!;         // REST API key
        options.ClientSecret = builder.Configuration["Authentication:Kakao:ClientSecret"]!;
    });
```

Register `https://<your host>/signin-kakao` as a redirect URI in Kakao Developers, and choose consent items there.
Add `options.Scope` values only to request extra consent; they are sent comma separated.

| Claim | Source | Notes |
|---|---|---|
| `NameIdentifier` | `id` | Required. Sign-in fails without it. |
| `Name` | `kakao_account.profile.nickname` | Only if shared. |
| `Email` | `kakao_account.email` | Only if `is_email_valid` and `is_email_verified` are both true. |

PKCE is on by default (`UsePkce`). Identify external accounts by provider and `NameIdentifier`, not by email.
ID tokens (Kakao's OpenID Connect option) are not read or validated.
