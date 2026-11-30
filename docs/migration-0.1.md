# Upgrading from 0.0.x to 0.1.0

0.1.0 is **proposed** and not yet published to NuGet.org.

## Required

1. **Target .NET 10.** .NET 8 and .NET 9 builds are no longer produced. Applications that must stay on .NET 8 can keep 0.0.x.
2. **Check your own OpenID Connect reference.** The packages no longer depend on
   `Microsoft.AspNetCore.Authentication.OpenIdConnect`. If your application uses it and received it only through
   these packages, reference it directly.

Namespaces, `AddKakao` / `AddNaver`, scheme names (`Kakao`, `Naver`), callback paths and the identifier mapped to
`ClaimTypes.NameIdentifier` are unchanged. Configure `ClientId` and `ClientSecret` as before.

## Behaviour changes

| Area | 0.0.x | 0.1.0 |
|---|---|---|
| `MapJsonThirdKey(type, a, b, c)` | Read `a.c.b` (keys swapped) | Reads `a.b.c`. **If you swapped your arguments to compensate, swap them back.** |
| Kakao email | Default mapping never matched a Kakao response | Mapped from `kakao_account.email`, only when valid **and** verified |
| Kakao name | Not mapped | `kakao_account.profile.nickname` |
| Kakao scopes | `options.Scope` and challenge scopes were ignored | Sent, comma separated. **Remove scopes your Kakao application has not enabled.** |
| Kakao PKCE | Not available (`UsePkce` ignored) | On by default; `UsePkce = false` turns it off |
| NAVER token request | No `state` | Sends `state`, which NAVER documents as required |
| Both authorization requests | `scope=` could be sent empty (NAVER) | Omitted when empty |
| Unusable profile response | Could sign in without an identifier | Sign-in fails through `OnRemoteFailure` |

Kakao now maps `Name` and `Email` itself. If your application already maps either, call
`options.ClaimActions.Remove(ClaimTypes.Name)` (or `ClaimTypes.Email`) before adding yours. Otherwise the claim
appears twice and `Identity.Name` takes the package's value.

Kakao now honours `AdditionalAuthorizationParameters`, which 0.0.x ignored. Remove a `scope` entry there (the
framework rejects the duplicate on every challenge; use `Scope`), and do not set `prompt` both there and on the
challenge, or it is sent twice.

### Failure details

`OnRemoteFailure` receives a fixed message and, for errors the provider reports, `Exception.Data["error"]` only.
The value comes from a fixed list of OAuth error codes; anything else is `unrecognized_error`.
`Data["error_description"]` and `Data["error_uri"]` are no longer set, for both token and callback errors. Code that
parses those, or the old message text, must change. HTTP failures throw `HttpRequestException` with the error
category and without the original inner exception. An unhandled cancel (`access_denied`) now reads
`Kakao authorization failure: access_denied.` (or `NAVER ...`) instead of the framework's sentence.

## Obsolete

- `NaverChallengeProperties.Scope`: it never had any effect.
- `KakaoDefaults.UserInfomationEndPoint`: the misspelling published in 0.0.1. Use `UserInformationEndPoint`.
