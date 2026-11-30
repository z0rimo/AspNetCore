# Compatibility and security assessment (0.1.0, proposed)

Assessed 2026-11-30. Nothing here was verified against the live Kakao or NAVER services; see
[live verification](live-verification.md).

## Target framework

`net10.0` only. .NET 8 and .NET 9 left Microsoft support in November 2026, and no concrete consumer that requires
them was identified. 0.0.x remains available for .NET 8.

## API compatibility

.NET package validation compared the new sources, built temporarily for `net8.0`, with the published packages
(OAuth 0.0.2, Kakao 0.0.1, Naver 0.0.1): no breaking API differences. The one found along the way
(`KakaoDefaults.UserInfomationEndPoint`) was restored as an obsolete member. Dropping `net8.0` and the
`Microsoft.AspNetCore.Authentication.OpenIdConnect` dependency are deliberate breaks. Behaviour changes are listed
in the [migration guide](migration-0.1.md).

## Provider requirements

Kakao, from the [REST API reference](https://developers.kakao.com/docs/latest/en/kakaologin/rest-api) and the
[discovery document](https://kauth.kakao.com/.well-known/openid-configuration):

- Authorization scopes are comma separated.
- `client_secret` goes in the form body and is enabled by default for new REST API keys.
- `is_email_valid` and `is_email_verified` must be checked before using an email address.
- PKCE: the discovery document lists `S256`, and a
  [developer forum reply (June 2025)](https://devtalk.kakao.com/t/oauth2-pkce/144590) states that the REST API
  supports it. The REST reference itself did not describe PKCE when checked on 2026-11-30.

NAVER, from its [API guide repository](https://github.com/naver/naver-openapi-guide/tree/master/ko/login):

- OAuth 2.0 authorization takes `response_type`, `client_id`, `redirect_uri`, `state`; no scope is needed.
- `state` is required on the token request.
- Profile success is `resultcode` `"00"`; the identifier is `response.id`, unique per application.
- The email is a user-editable contact address; no verification flag is documented.
- PKCE and OpenID Connect are documented for the separate `/oauth2/` endpoints, not for `/oauth2.0/`.

## Security review

| Topic | Result |
|---|---|
| State and CSRF | Framework protected state and correlation cookie, unchanged. Tampered state and missing cookie are tested to stop before any token request. |
| PKCE | Kakao on by default. NAVER off by default; the verifier is sent correctly if enabled. |
| Token transport | Token requests are POST form bodies; the access token is a Bearer header, never in a URL. |
| Token storage | `SaveTokens` stays off by default. |
| Failures and logs | No provider text is copied. A failure holds a fixed message, the status code, and for provider errors a classification from a fixed list (`Exception.Data["error"]`), otherwise `unrecognized_error`. HTTP errors keep only their category. |
| Malformed responses | Fail sign-in; no identifier means no ticket. |
| Cancellation | `RequestAborted` reaches token and profile requests (tested). |
| Account linking | **Consumer responsibility.** Use provider plus identifier. NAVER email is unverified. |

## Known limits

- `error_description` and `error_uri` are not available from failures. They can contain secrets: Kakao documents a
  token error message that includes the authorization code. On the callback they remain in the request query.
- An application's own event handlers see the raw request and profile; what they log is its responsibility.
- ASP.NET Core's request logging records the callback URL, including the short-lived `code` and `state`. That is a
  host logging setting; the handlers do not write either.
- A Kakao application with the client secret turned off cannot be used: ASP.NET Core requires `ClientSecret`.
- No refresh, revocation, unlink callback, ID token validation or OpenID Connect flow.
- Not verified live: a real sign-in with each provider, Kakao accepting PKCE, and NAVER's exact token error format.
  Run [live verification](live-verification.md) before publishing.
