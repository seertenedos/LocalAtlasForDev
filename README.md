# DB Oversight

**For MongoDB and Search.** Monitor and manage a local MongoDB® with Search.

An independent, unofficial tool for developing against MongoDB with Search on your own machine, before you deploy to
MongoDB Atlas or another environment. Compose brings up MongoDB and mongot, using MongoDB's own
`mongodb/mongodb-atlas-local` image, and the DB Oversight app, which manages search indexes and shows health, slow
queries, index advice, and backup and restore that keeps search index definitions.

> [!IMPORTANT]
> **This project is not a MongoDB product.** It is independent work, not affiliated with, endorsed by or sponsored by
> MongoDB, Inc., and it is not part of MongoDB Atlas. See [Trademarks](#trademarks).

This project was called LocalAtlasForDev up to version 0.1.0. If you used it under that name, see
[Upgrading from LocalAtlasForDev](docs/reset-and-upgrade.md#upgrading-from-localatlasfordev).

<a href="docs/images/overview.png"><img src="docs/images/overview.png" alt="Overview page: database, search and disk are healthy, and one problem is listed under Why is it slow: a query scans shop.orders without an index"></a>

The Overview says what is wrong and links to where to look. The screenshots show a made-up shop database.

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

You need Docker (Compose v2) with about 2 GB of free memory. There is nothing to clone or build: download the
compose file into an empty folder and start it, which pulls the prebuilt images.

```
curl -fsSLO https://raw.githubusercontent.com/seertenedos/db-oversight/main/compose.yml
docker compose up -d
```

In Windows PowerShell, type `curl.exe` instead of `curl`.

Then open <http://127.0.0.1:5080>. The first start takes a minute or two while MongoDB initialises and
mongot starts; the **Setup** page shows each step turning green. When it says "Everything is set up" you have
a MongoDB 9 replica set with Search, ready for your application.

Connect your application or Compass with:

```
mongodb://admin:devpassword@127.0.0.1:27017/?authSource=admin&directConnection=true
```

Default credentials are `admin` / `devpassword`. To change them, the ports, the versions or the memory caps, put
the settings you want from [.env.example](.env.example) in a file named `.env` next to `compose.yml` before the
first `up` (the users are created once, when the data volume is new). Both ports are bound to loopback only. This is a development tool: do not
expose it.

Stop with `docker compose down`; add `-v` to delete the data and start over.

### Versions

The app runs from the newest release, on both Intel/AMD and ARM machines. Docker keeps using the copy it has until
you run `docker compose pull` and `docker compose up -d` to update it. To stay on one
[release](https://github.com/seertenedos/db-oversight/releases), set `DB_OVERSIGHT_VERSION` in `.env` to its
number without the `v`, such as `0.2.0`. Set it to `edge` for the newest build of `main` (Intel/AMD only).

Only this repository's workflows can publish the image, and each one carries a signed build provenance
attestation: `gh attestation verify oci://ghcr.io/seertenedos/db-oversight:latest --repo seertenedos/db-oversight`.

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

`dotnet test DbOversight.slnx` runs the unit tests. CI also runs adapter integration tests and the Playwright
end-to-end suite in `tests/DbOversight.E2E.Tests` against the real compose stack. To run the end-to-end suite yourself:

```
docker compose -f compose.yml -f compose.build.yml up -d --build
dotnet test tests/DbOversight.E2E.Tests -e DB_OVERSIGHT_E2E=1
```

The first run downloads the browser it needs. A failed test leaves a screenshot in the project's `test-results` folder;
add `-e DB_OVERSIGHT_TRACE=1` to also record a trace you can step through.

The suite writes to the running stack: it creates and drops the `e2e_ui`, `e2e_queries`, `e2e_tester` and `shop_demo` databases,
turns on profiling there and clears the Slow queries history. Run it against a throwaway stack, not one you use.

## Setup checks

On every start the app runs the setup steps and shows them at `/setup`: connect to mongod, replica set
initiated, users created, cache size applied, profiling turned on, mongot ready, and a search index round
trip (create, query and drop a test index). The atlas-local image takes no mongod startup flags, so the app
applies the WiredTiger cache size and profiler level 2 (with a 16 MB profile buffer) at runtime, and turns
profiling on for new databases within 30 seconds. Failed steps show the server's own error and are retried
every 10 seconds. `GET /healthz/setup` returns 200 once everything has passed.

## Development

To run the app from your checkout instead of the published image, clone the repository and run
`docker compose -f compose.yml -f compose.build.yml up -d --build`.

.NET 11 SDK. `dotnet test DbOversight.slnx` runs all unit tests. Adapter integration tests start the
atlas-local image with Testcontainers and run only with Docker and `DB_OVERSIGHT_INTEGRATION=1`. Coverage of `DbOversight.Core` is gated in CI
(`scripts/check-coverage.sh`).

| Project | Role |
| --- | --- |
| `DbOversight.Core` | Pure logic and the port interfaces (`Ports/`) |
| `DbOversight.Infrastructure` | Adapters over HTTP and MongoDB.Driver |
| `DbOversight.Web` | Blazor Server UI |

Adding this stack to another project: [docs/adopting.md](docs/adopting.md). Starting over and upgrading:
[docs/reset-and-upgrade.md](docs/reset-and-upgrade.md). Backups: [docs/backups.md](docs/backups.md). The compose layout was chosen in `spike/`; see `spike/README.md`.

## Trademarks

MongoDB, MongoDB Atlas, Atlas Search and MongoDB Compass are trademarks or registered trademarks of MongoDB, Inc. This
project uses those names to say which software it works with. It has no connection with MongoDB, Inc., which does
not provide, review or support it. The MongoDB server and search engine it runs come from MongoDB's own image and are
covered by MongoDB's licence terms, not by this project. The app image also contains MongoDB's Database Tools
(`mongodump` and `mongorestore`) under the Apache License 2.0.

Please report problems with this project [here](https://github.com/seertenedos/db-oversight/issues), not to MongoDB.
