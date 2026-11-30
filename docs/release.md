# Releasing 0.1.0

Publication is manual and done by the package owner. CI never publishes and holds no credentials.
Nothing in this document has been executed beyond building and checking packages.

## Packages and order

| Order | Package | Depends on |
|---|---|---|
| 1 | `Zolab.AspNetCore.Authentication.OAuth` | none |
| 2 | `Zolab.AspNetCore.Authentication.Kakao` | OAuth 0.1.0 |
| 2 | `Zolab.AspNetCore.Authentication.Naver` | OAuth 0.1.0 |

Dependencies are minimum versions (`>= 0.1.0`). nuget.org does not require the order, but a consumer cannot
restore Kakao or Naver until OAuth 0.1.0 is available.

## Before publishing

- [ ] The release commit is on `main` and its CI run passed.
- [ ] [Live verification](live-verification.md) was run for both providers and the result recorded.
- [ ] 0.1.0 is unused for all three IDs. Checked unused on 2026-11-30. Each of these must print `404`:

  ```bash
  for p in oauth kakao naver; do
    curl -s -o /dev/null -w "$p %{http_code}\n" \
      https://api.nuget.org/v3-flatcontainer/zolab.aspnetcore.authentication.$p/0.1.0/zolab.aspnetcore.authentication.$p.0.1.0.nupkg
  done
  ```
- [ ] You are signed in to nuget.org as the owner of the three IDs (listed owner: `zorimo`).

## 1. Build from the exact commit

The block stops at the first failure. Continue only if its last line is `Consumer check passed`.

```bash
git clone https://github.com/z0rimo/AspNetCore.git zolab-release && cd zolab-release &&
git checkout <release commit SHA> &&
dotnet test Zolab.AspNetCore.sln -c Release &&
CI=true dotnet pack Zolab.AspNetCore.sln -c Release -o artifacts &&
python3 scripts/validate_packages.py artifacts "$(git rev-parse HEAD)" &&
scripts/check_consumer.sh artifacts
```

The validator writes `artifacts/SHA256SUMS`. Package files differ between builds only in their zip containers, so
push the files from this build and keep its checksums. CI does not retain its packages.

## 2. Create a limited API key

On nuget.org > API Keys: scope **Push new package versions**, glob `Zolab.AspNetCore.Authentication.*`, the
shortest expiry offered. Enter it at a hidden prompt; do not save it in a file.

```bash
read -rsp "NuGet API key: " NUGET_API_KEY; echo
```

## 3. Publish

`dotnet nuget push` also sends the `.snupkg` next to each package. The key is visible to other processes of your
machine while the command runs.

Run the three blocks one at a time and read each result before the next.

**3a. OAuth.** It pushes only if the checksums match.

```bash
push() {
  dotnet nuget push "artifacts/Zolab.AspNetCore.Authentication.$1.0.1.0.nupkg" \
    --source https://api.nuget.org/v3/index.json --api-key "$NUGET_API_KEY"
}

(cd artifacts && sha256sum -c SHA256SUMS) && push OAuth
```

**3b. Wait** until OAuth 0.1.0 is listed (usually a few minutes). Repeat until this prints `listed`:

```bash
curl -s https://api.nuget.org/v3-flatcontainer/zolab.aspnetcore.authentication.oauth/index.json \
  | grep -q '"0.1.0"' && echo listed || echo "not yet"
```

**3c. Providers.** Only after 3a succeeded and 3b printed `listed`.

```bash
push Kakao && push Naver
unset NUGET_API_KEY
```

## 4. Afterwards

- Check each package page shows 0.1.0, the README and the repository link, and that symbol validation succeeded.
- Restore a fresh project from nuget.org only.
- Delete the API key.
- Tagging the commit (`v0.1.0`) and writing release notes are separate owner decisions.

## If something goes wrong

A published version cannot be replaced. If one push fails, fix the cause and push that file again; do not rebuild
the packages already published. For a defect, unlist 0.1.0 and publish 0.1.1.
