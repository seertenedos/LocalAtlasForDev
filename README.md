# LocalAtlasForDev

Oversight for a local MongoDB 9 with Search, for development. Compose brings up MongoDB and mongot
(`mongodb/mongodb-atlas-local`) and the LocalAtlas app, which manages search indexes and shows
health, slow queries, index advice, and backup and restore that keeps search index definitions: a small,
local version of what the Atlas UI gives you.

<a href="docs/images/overview.png"><img src="docs/images/overview.png" alt="Overview page: database, search and disk are healthy, and one problem is listed under Why is it slow: a query scans shop.orders without an index"></a>

The Overview says what is wrong and links to the page that fixes it. The screenshots show a made-up shop database.

## Screenshots

Click one to see it full size.

<table>
  <tr>
    <td width="50%" valign="top">
      <a href="docs/images/slow-queries.png"><img src="docs/images/slow-queries.png" alt="Slow queries page: query shapes ranked by documents examined per document returned, with collection scans flagged"></a>
      <br><b>Slow queries</b>: which queries read far more documents than they return.
    </td>
    <td width="50%" valign="top">
      <a href="docs/images/index-advice.png"><img src="docs/images/index-advice.png" alt="Index advice page: a suggested index with its createIndex command and a Create index button"></a>
      <br><b>Index advice</b>: a suggested index for those queries, created with one click.
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <a href="docs/images/search-indexes.png"><img src="docs/images/search-indexes.png" alt="Search indexes page: the list of indexes with their status, and the editor open on one of them"></a>
      <br><b>Search indexes</b>: create, edit and delete them, with live status, size and lag.
    </td>
    <td width="50%" valign="top">
      <a href="docs/images/search-tester.png"><img src="docs/images/search-tester.png" alt="Search tester page: results of a text search with matching words highlighted and a score for each"></a>
      <br><b>Search tester</b>: try a search and see what matches, how it scores and why.
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <a href="docs/images/memory-and-disk.png"><img src="docs/images/memory-and-disk.png" alt="Overview page: table and charts comparing memory and disk used by mongod and mongot"></a>
      <br><b>Memory and disk</b>: what the database and the search engine each use.
    </td>
    <td width="50%" valign="top">
      <a href="docs/images/backups.png"><img src="docs/images/backups.png" alt="Backups page: a finished backup with Download, Restore and Delete buttons"></a>
      <br><b>Backups</b>: back up and restore, including search index definitions.
    </td>
  </tr>
</table>

## Quick start

You need Docker (Compose v2) with about 2 GB of free memory. Nothing else.

```
git clone https://github.com/seertenedos/LocalAtlasForDev.git
cd LocalAtlasForDev
docker compose up -d --build
```

Then open <http://127.0.0.1:5080>. The first start takes a minute or two while MongoDB initialises and
mongot starts; the **Setup** page shows each step turning green. When it says "Everything is set up" you have
a MongoDB 9 replica set with Search, ready for your application.

Connect your application or Compass with:

```
mongodb://admin:devpassword@127.0.0.1:27017/?authSource=admin&directConnection=true
```

Default credentials are `admin` / `devpassword`. To change them, the ports, the pinned version or the
memory caps, copy `.env.example` to `.env` and edit it before the first `up` (the users are created once,
when the data volume is new). Both ports are bound to loopback only. This is a development tool: do not
expose it.

Stop with `docker compose down`; add `-v` to delete the data and start over.

### Skip the build: published image

Once CI passes on `main`, `ghcr.io/seertenedos/localatlasfordev:edge` is published. Release tags (`vX.Y.Z`)
publish `:X.Y.Z` and `:latest` (amd64 and arm64) after the maintainer approves the release. Only this
repository's workflows can publish, and every image carries a signed build provenance attestation you can
check with `gh attestation verify oci://ghcr.io/seertenedos/localatlasfordev:edge --repo seertenedos/LocalAtlasForDev`.
Until the first release tag exists, use `:edge`. To pull
instead of building (needs Compose 2.24 or newer), put this in a `compose.override.yml` next to `compose.yml`:

```yaml
services:
  app:
    image: ghcr.io/seertenedos/localatlasfordev:edge
    pull_policy: always
    build: !reset null
```

New GitHub packages are private until the owner makes them public; if the pull is denied, run `docker login ghcr.io` with a token that can read packages.

## What is in the UI

| Page | What it is for |
| --- | --- |
| Overview | database, search and disk status, a "Why is it slow?" list of current problems with links, and charts of the last 15 minutes to 6 hours (kept in memory) |
| Setup | The setup steps and their status; retried until they pass |
| Search indexes | List, create, edit and delete search and vector indexes with live status. Documents, size and lag per index |
| Search tester | Run a text, autocomplete or vector search against an index and see results, scores and where the time went |
| Slow queries | Profiled queries grouped by shape, ranked by documents examined per document returned |
| Index advice | Suggested indexes for wasteful queries, which you can create with one click, plus unused and redundant indexes, which you can hide to try doing without |
| Backups | Backup and restore, including search index definitions |

Disk space matters more than it looks: mongot will not build search indexes once the disk is about 85% full,
and the Overview and Search indexes pages warn before that.

## Fail your CI build on collection scans

Two HTTP calls around your application's tests fail the build when a query scanned a collection, and suggest the
index it needed. See [docs/query-check.md](docs/query-check.md).

## Compass and mongosh

Compass and mongosh connect with the string above and work for data browsing, queries and standard indexes.
Managing **search** indexes from Compass is documented by MongoDB only for Atlas and Atlas CLI local
deployments, so use the Search indexes page here (or `createSearchIndex` in mongosh, which works). See
[docs/compass.md](docs/compass.md) for what was checked.

## Tests

`dotnet test LocalAtlas.slnx` runs the unit tests. CI also runs adapter integration tests and the Playwright
end-to-end suite in `tests/e2e` against the real compose stack. To run the end-to-end suite yourself:

```
docker compose up -d --build
cd tests/e2e && npm ci && npx playwright install chromium && npx playwright test
```

The suite writes to the running stack: it creates and drops the `e2e_ui`, `e2e_queries` and `shop_demo` databases,
turns on profiling there and clears the Slow queries history. Run it against a throwaway stack, not one you use.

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
