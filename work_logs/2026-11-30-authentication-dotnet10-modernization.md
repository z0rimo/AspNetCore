# Authentication packages: .NET 10 modernization (2026-11-30)

**Objective:** modernize the OAuth, Kakao and Naver packages for .NET 10 as reusable libraries.
**Authorized scope:** implement, commit, push, open a PR, apply review corrections. No merge, no package publish.
**Baseline:** `main` @ `9820a5eb68b10b485d437b813ef4244dbc61331b`. **Branch:** `feat/authentication-dotnet10-modernization`, isolated worktree.

## Baseline findings

- `main` did not restore on SDK 10.0.403 (NU1015, central versions declared in `Directory.Build.props`).
  With only the build files patched in a scratch copy, the 2 existing tests passed on `net8.0`.
- Published on NuGet.org, owner `zorimo`: OAuth 0.0.1/0.0.2, Kakao 0.0.1, Naver 0.0.1. The commit recorded in
  Naver 0.0.1 (`4f6698e...`) is not in this repository.
- Defects: swapped keys in `MapJsonThirdKey`; Kakao ignored scopes and PKCE and mapped email from a
  non-existent path; NAVER token request lacked `state`; a ticket could be issued without an identifier.

## Decisions

- `net10.0` only; version 0.1.0 (behaviour and dependency changes in a 0.x line).
- `FrameworkReference` replaces the OpenIdConnect package.
- Kakao PKCE on by default (listed in discovery metadata, absent from the REST reference); NAVER off.
- One internal token exchange (`Authentication/Shared`) so response bodies never reach logs.
- NAVER OIDC, refresh, revocation and unlink callbacks are out of scope.

## Verification

- The first 82 tests, run against the old sources: 29 failed, 53 passed.
- Final tree: 112 passed, 0 failed (`dotnet test Zolab.AspNetCore.sln -c Release`, SDK 10.0.403).
- Deliberately copying the token response body into the failure message made 5 tests fail.
- Package validation against the published packages (new sources built for `net8.0`): no API breaks.
- Packaging and consumer checks are reported on the PR.
- Not run: any sign-in against the live Kakao or NAVER services.

## Independent review

A fresh agent session that did not write the code reviewed `9820a5e..e0b8b96`. No critical or high findings.

| Finding | Resolution |
|---|---|
| NAVER token errors lost `Exception.Data` | Fixed, tested |
| Kakao name mapping can duplicate an application's own | Documented |
| Token failure tests could not detect a leak | Fixed, mutation checked |
| Kakao token errors could log the raw body | Fixed, tested |
| `AdditionalAuthorizationParameters` now effective for Kakao | Documented |
| NAVER treated `"error": null` as failure | Fixed, tested |

The corrections were written after that review; they are covered by the Codex PR review.

## Mistakes and corrections

The first version relied on the base handler's Kakao token errors and listed the body exposure as a known
limit, although the requirement is that tokens and credentials never reach logs.

## Remaining risks

Live provider behaviour is unverified. See `docs/compatibility-and-security.md`.

## Codex review cycles, commits, PR

PR #1. Cycle 1, head `da3d13e`: one P1, confirmed. A token endpoint echoing a secret in a standard error field
reached the failure message and logs. 16 added cases failed before the fix; error fields are now redacted.
Later cycles are recorded on the pull request.
