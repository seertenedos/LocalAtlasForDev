# LocalAtlasForDev

Oversight for a local MongoDB 9 with Search, for development. Compose brings up MongoDB and mongot
(`mongodb/mongodb-atlas-local`) and the LocalAtlas app, which will manage search indexes and show
health, slow queries, index advice, and backup and restore that keeps search index definitions.

```
docker compose up -d --build      # app at http://127.0.0.1:5080, mongod at 127.0.0.1:27017
```

Default credentials are `admin` / `devpassword`. To change them, the ports, the pinned version or the
memory caps, copy `.env.example` to `.env` and edit it before the first `up` (the users are created once,
when the data volume is new).

## Setup checks

On every start the app runs the setup steps and shows them at `/setup`: connect to mongod, replica set
initiated, users created, cache size applied, profiling turned on, mongot ready, and a search index round
trip (create, query and drop a test index). The atlas-local image takes no mongod startup flags, so the app
applies the WiredTiger cache size and profiler level 2 (with a 16 MB profile buffer) at runtime, and turns
profiling on for new databases within 30 seconds. Failed steps show the server's own error and are retried
every 10 seconds. `GET /healthz/setup` returns 200 once everything has passed.

## Development

.NET 11 SDK. `dotnet test LocalAtlas.slnx` runs all unit tests. Adapter integration tests start the
atlas-local image with Testcontainers and run only with Docker and `LOCALATLAS_INTEGRATION=1`. Coverage of `LocalAtlas.Core` is gated in CI
(`scripts/check-coverage.sh`).

| Project | Role |
| --- | --- |
| `LocalAtlas.Core` | Pure logic and the port interfaces (`Ports/`) |
| `LocalAtlas.Infrastructure` | Adapters over HTTP and MongoDB.Driver |
| `LocalAtlas.Web` | Blazor Server UI |

Adding this stack to another project: [docs/adopting.md](docs/adopting.md). Starting over and upgrading:
[docs/reset-and-upgrade.md](docs/reset-and-upgrade.md). Backups: [docs/backups.md](docs/backups.md). The compose layout was chosen in `spike/`; see `spike/README.md`.
