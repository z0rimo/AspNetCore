# Zolab.AspNetCore

Reusable ASP.NET Core authentication packages, targeting **.NET 10**.

| Package | Purpose |
|---|---|
| [Zolab.AspNetCore.Authentication.OAuth](Authentication/OAuth/README.md) | Claim mapping and challenge helpers |
| [Zolab.AspNetCore.Authentication.Kakao](Authentication/Kakao/README.md) | Kakao Login (OAuth 2.0) |
| [Zolab.AspNetCore.Authentication.Naver](Authentication/Naver/README.md) | NAVER Login (OAuth 2.0) |

The shipped libraries depend only on the `Microsoft.AspNetCore.App` shared framework and each other.

## Documentation

- [Upgrading from 0.0.x](docs/migration-0.1.md)
- [Compatibility and security assessment](docs/compatibility-and-security.md)
- [Verifying real sign-ins](docs/live-verification.md)
- [Releasing](docs/release.md)

## Building

```bash
dotnet test Zolab.AspNetCore.sln -c Release
dotnet pack Zolab.AspNetCore.sln -c Release -o artifacts -p:ContinuousIntegrationBuild=true
```

Tests use a fake provider and never call Kakao or NAVER.

## Contributing

Pull requests and issues are welcome.

## License

MIT. See [LICENSE](LICENSE).
