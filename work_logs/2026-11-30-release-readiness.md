# Release readiness for 0.1.0 (2026-11-30)

**Objective:** CI, a final security check, package validation, live verification and release preparation.
**Authorized scope:** implement, commit, push, open a PR, apply review corrections. No merge, tag or publication.
**Baseline:** `main` @ `31b16a3b699f51a7ea870c7c141510b016c7a922` (merge of PR #1; tree identical to the reviewed head
`fa5cdc2`; 112 tests passed). **Branch:** `chore/nuget-release-readiness`, new worktree.

## Decisions (owner)

`net10.0` only; same three package IDs; Kakao PKCE stays on; no publication yet.

## Security finding and change

New tests run against the baseline: 39 of 147 failed. Redaction missed transformed echoes (partial, base64, hex,
reversed, spaced, double encoded); callback `error_description`/`error_uri`, an unusable charset header and the HTTP
stack's parse errors also carried provider text. Failures now contain only fixed text, an allowlisted
classification and the status code. This removes `error_description` and `error_uri` from `Exception.Data`.

## Added

GitHub Actions CI; `scripts/validate_packages.py`; `scripts/check_consumer.sh`; `samples/LiveCheck`; release and
live verification documents.

## Verification

- `samples/LiveCheck` was driven against a throwaway fake provider that enforces PKCE (not part of the repository):
  normal succeeded, wrong and omitted verifiers were rejected. This checks the tool, not Kakao.
- NuGet: 0.1.0 unused for all three IDs on 2026-11-30.
- Test counts, CI and review results are recorded on the pull request.
- Not run: live Kakao or NAVER sign-in; publication.

## Independent review

A fresh agent session reviewed `31b16a3..125d5a7`: no high findings and no leak found.

| Finding | Resolution |
|---|---|
| PKCE negative test could pass on an unrelated failure | Pass, fail and inconclusive criteria tightened |
| Release commands continued after a failure | Chained; OAuth, wait and providers separated |
| Consumer check could talk to another server | Free port read from the process log |
| LiveCheck loopback guard bypassable | Literal hosts only, no endpoint overrides, bound addresses checked |
| LiveCheck could show an earlier attempt's result | Probe reset, sign-out on login, per-run marker |
| CI could cancel a `main` run | Only pull request runs are cancelled |

Mistake: a `pkill -f` pattern matched the shell running it and cut a verification command short; it was re-run.
