# Verifying real sign-ins

`samples/LiveCheck` is a local tool for checking Kakao and NAVER sign-in with your own **test** applications.
It shows facts about the result (which claims exist, identifier length, a per-run fingerprint) and never shows
names, email addresses, identifiers, codes or tokens.

**Status: not yet run against the live services.** Until it has been, nothing here counts as live verification.

Never paste a client ID or secret into a chat, issue, pull request or file in this repository.

## 1. Register test applications

### Kakao ([Kakao Developers](https://developers.kakao.com/console/app))

1. Create an application used only for testing.
2. 카카오 로그인 > 사용 설정: turn **ON** (otherwise error `KOE004`).
3. 앱 > 플랫폼 키 > REST API 키: add the redirect URI `http://localhost:5080/signin-kakao` (otherwise `KOE006`).
4. On the same page, keep the **client secret** enabled (the default for new keys). The ClientId is the REST API key.
5. 카카오 로그인 > 동의항목: enable 닉네임 (`profile_nickname`).
6. Email (`account_email`) is optional here. Kakao's consent item table allows it only for a business app or a
   test app of one. Skip it if you have neither.

Kakao's documentation does not mention `localhost`. If the console refuses it, use an HTTPS address that reaches
your machine only locally (the tool listens on loopback addresses only; a development certificate with
`--urls https://localhost:7080` is enough), and register the matching redirect URI.

### NAVER ([NAVER Developers](https://developers.naver.com/apps))

1. Register an application using the API **네이버 로그인**, environment PC web.
2. Service URL `http://localhost:5080`, callback URL `http://localhost:5080/signin-naver`.
3. Choose profile items: name and contact email are useful; none is required for sign-in.
4. Before NAVER's review (검수) approves an application, only a limited set of NAVER IDs can sign in. Use the
   owner account or an ID registered for the application.

Scopes: configure **no** `Scope` for either provider unless you are testing extra Kakao consent. Consent comes
from the console settings.

## 2. Store credentials locally

Needs the .NET 10 SDK. Run from the repository root in bash. The values are typed at a hidden prompt and stored
by `dotnet user-secrets` under your user profile, outside the repository, **unencrypted**.

```bash
provider=Kakao   # then repeat with: provider=Naver
read -rsp "$provider client ID: " id; echo
read -rsp "$provider client secret: " secret; echo
printf '{"Authentication:%s:ClientId":"%s","Authentication:%s:ClientSecret":"%s"}' \
  "$provider" "$id" "$provider" "$secret" | dotnet user-secrets set --project samples/LiveCheck
unset id secret
```

When finished: `dotnet user-secrets clear --project samples/LiveCheck`.

## 3. Run

```bash
dotnet run --project samples/LiveCheck
```

Open <http://localhost:5080> in Chrome, Edge or Firefox. The correlation cookie is `Secure`, which these accept on
`http://localhost`; other browsers may report `Correlation failed`. Use a private window to start clean.

This builds against the sources. `scripts/check_consumer.sh` separately checks that the built packages install
and compile in a project like this one.

## 4. Successful sign-in

For each provider, sign in, then clear the local session and sign in again.

| Row | Expected for Kakao | Expected for NAVER |
|---|---|---|
| Token exchange | `code_verifier sent unchanged; token endpoint status 200` | `code_verifier not sent by the handler; ... 200` |
| NameIdentifier present | True | True |
| NameIdentifier all digits | True | False for applications created after 2021-05-01 (up to 64 characters) |
| Fingerprint | Same on both sign-ins | Same on both sign-ins |
| Name claim present | True if the nickname was shared | True if the name was shared |
| Email claim count | 1 only if both flags below are True, else 0 | 1 if shared, else 0 |
| is_email_valid / is_email_verified | Shown when Kakao returns them | Not provided by NAVER |

Also cancel once at the consent screen (revoke the connection in your account settings to see the screen again).
Expected: `... authorization failure: access_denied.` Record what you actually see.

## 5. Kakao PKCE

The successful run above is the control. Then, restarting the tool each time:

```bash
dotnet run --project samples/LiveCheck -- --LiveCheck:Pkce=wrong
dotnet run --project samples/LiveCheck -- --LiveCheck:Pkce=omit
```

**Pass**, all of:

- `normal` succeeds;
- `wrong` shows *Sign-in failed*, `code_verifier replaced with a wrong value; token endpoint status 400`, and
  `invalid_grant`;
- `omit` shows the same with `code_verifier removed`;
- `normal` still succeeds when run again afterwards.

**Fail:** either negative mode signs in. Kakao is then not enforcing the verifier; do not publish on the
assumption that it does.

**Inconclusive:** anything else, such as status 401, 429 or 5xx, another classification, or no token exchange
row. Kakao may never have judged the verifier. RFC 7636 calls for `invalid_grant` on a mismatch; if Kakao answers
with another 400 classification, record it and have the owner decide whether it is a verifier rejection.

NAVER is not part of this check: PKCE stays off because NAVER documents it only for its OpenID Connect endpoints.

## 6. NAVER email

`response.email` is a contact address the user can change, with no verification flag. A successful sign-in does
not show that the user controls it. Never sign in or link an account because of a matching email.

## 7. What to record

Date, commit SHA, provider, PKCE mode, the table rows, and any failure line. These contain no personal data. Do not
record screenshots of the provider's consent screen, application keys, callback URLs with parameters, or logs.
