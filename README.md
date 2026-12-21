# LocalAtlasForDev

Oversight for a local MongoDB 9 with Search, for development. Compose brings up MongoDB and mongot
(`mongodb/mongodb-atlas-local`) and the LocalAtlas app, which will manage search indexes and show
health, slow queries and index advice.

```
docker compose up -d --build      # app at http://127.0.0.1:5080, mongod at 127.0.0.1:27017
```

Default credentials are `admin` / `devpassword`; override with `LOCALATLAS_ADMIN_USER` and
`LOCALATLAS_ADMIN_PASSWORD` (set them before the first `up`, the user is created once).

## Development

.NET 11 SDK. `dotnet test LocalAtlas.slnx` runs all unit tests. Coverage of `LocalAtlas.Core` is gated in CI
(`scripts/check-coverage.sh`).

| Project | Role |
| --- | --- |
| `LocalAtlas.Core` | Pure logic and the port interfaces (`Ports/`) |
| `LocalAtlas.Infrastructure` | Adapters over HTTP and MongoDB.Driver |
| `LocalAtlas.Web` | Blazor Server UI |

Adding this stack to another project: [docs/adopting.md](docs/adopting.md). Starting over and upgrading:
[docs/reset-and-upgrade.md](docs/reset-and-upgrade.md). The compose layout was chosen in `spike/`; see `spike/README.md`.
