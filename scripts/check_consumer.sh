#!/usr/bin/env bash
# Installs the built packages into a project outside the repository, compiles it and issues both challenges.
# Usage: scripts/check_consumer.sh <package directory> [version]
set -euo pipefail

feed=$(cd "${1:?package directory required}" && pwd)
version=${2:-0.1.0}
repo=$(cd "$(dirname "$0")/.." && pwd)
work=$(mktemp -d)
app_pid=
cleanup() {
    if [ -n "$app_pid" ]; then kill "$app_pid" 2>/dev/null || true; wait "$app_pid" 2>/dev/null || true; fi
    rm -rf -- "${work:?}"
}
trap cleanup EXIT

cp "$repo"/samples/LiveCheck/*.cs "$repo"/samples/LiveCheck/LiveCheck.csproj "$work"/
cp "$repo"/global.json "$work"/
# Zolab packages may come only from the local feed, even once the same version is on nuget.org.
cat > "$work/nuget.config" <<XML
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="Zolab.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
XML

cd "$work"
export NUGET_PACKAGES="$work/packages-cache"
dotnet build LiveCheck.csproj -c Release -p:UsePackages=true -p:PackageUnderTest="$version" \
    -p:TreatWarningsAsErrors=true -o "$work/out"

for id in oauth kakao naver; do
    test -d "$NUGET_PACKAGES/zolab.aspnetcore.authentication.$id/$version"
done

fail() { echo "$1"; cat "$work/app.log"; exit 1; }

# Port 0: the system picks a free port, and only this process's log says which, so no other server can answer.
DOTNET_ENVIRONMENT=Production \
Authentication__Kakao__ClientId=dummy-id Authentication__Kakao__ClientSecret=dummy-secret \
Authentication__Naver__ClientId=dummy-id Authentication__Naver__ClientSecret=dummy-secret \
    dotnet "$work/out/LiveCheck.dll" --urls http://127.0.0.1:0 > "$work/app.log" 2>&1 &
app_pid=$!

url=
for _ in $(seq 60); do
    kill -0 "$app_pid" 2>/dev/null || fail "The consumer application stopped."
    url=$(sed -n 's/.*Now listening on: \(http:\/\/127\.0\.0\.1:[0-9]*\).*/\1/p' "$work/app.log" | head -n1)
    [ -n "$url" ] && break
    sleep 0.5
done
[ -n "$url" ] || fail "The consumer application did not start listening."

location() { curl -s -D - -o /dev/null "$url/login/$1" | tr -d '\r' | sed -n 's/^Location: //Ip'; }
kakao=$(location Kakao) || fail "The Kakao challenge failed."
naver=$(location Naver) || fail "The NAVER challenge failed."
[[ $kakao == https://kauth.kakao.com/oauth/authorize\?* && $kakao == *code_challenge_method=S256* ]] ||
    fail "Unexpected Kakao challenge."
[[ $naver == https://nid.naver.com/oauth2.0/authorize\?* && $naver != *code_challenge* ]] ||
    fail "Unexpected NAVER challenge."
echo "Consumer check passed for $version."
