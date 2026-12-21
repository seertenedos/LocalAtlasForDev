# Fail a CI build on collection scans

A collection scan is quick on test data and slow in production. This check watches MongoDB while your
application's tests run, and fails the build if any of their queries scanned a collection.

It is two HTTP calls around your tests:

```
curl -sS --fail-with-body -X POST -H 'X-LocalAtlas: 1' 'http://127.0.0.1:5080/api/query-check/start?database=shop'
dotnet test        # or whatever runs your tests against this MongoDB
curl -sS --fail-with-body -X POST -H 'X-LocalAtlas: 1' 'http://127.0.0.1:5080/api/query-check/finish'
```

The last command prints the report and exits with an error unless the check passed:

```
Query check: FAILED
412 queries checked in shop.

Collection scans:
  shop.orders  find {"customerId":"?"} sort {"total":-1}
    3 runs, reading up to 500 documents to return 20. App: shop-tests.
    Try an index on { customerId: 1, total: -1 }
```

## In GitHub Actions

With this stack added to your repository as in [adopting.md](adopting.md):

```yaml
      - run: docker compose up -d --build
      - name: Wait for the stack
        run: timeout 300 sh -c 'until curl -fsS http://127.0.0.1:5080/healthz/setup; do sleep 3; done'
      - name: Start the query check
        run: curl -sS --fail-with-body -X POST -H 'X-LocalAtlas: 1' 'http://127.0.0.1:5080/api/query-check/start?database=shop'
      - run: dotnet test
      - name: No collection scans
        run: curl -sS --fail-with-body -X POST -H 'X-LocalAtlas: 1' 'http://127.0.0.1:5080/api/query-check/finish'
```

Your tests must create the same indexes your application has in production.

## What fails the build

A query with a filter, a sort or a join that made the server scan, whatever the size of the collection.
That includes updates and deletes, and a view whose own stages filter, sort or join. A scan by a command too
large for the profiler to keep, such as an `$in` with thousands of values, also fails.

Queries with no filter and no sort, such as `find({})` or a `deleteMany({})` between tests, read the whole
collection on purpose. The report lists the ones that scanned, and they do not fail the build.

## Setting up the database

- **Name every database the tests use**, with one `database=` each. It need not exist yet. With no names, the
  check covers the databases that exist when it starts.
- **Do not drop the database during the tests.** MongoDB deletes the profiler's records with it. Empty the
  collections instead, or drop the database before you start the check.
- **Create the indexes before the queries run**, or the first queries will scan.

The check does not pass if it may have missed something: it reports `INCOMPLETE`, says why, and fails the build.
It does the same when it saw no queries at all, which usually means a wrong database name.

## Options for `finish`

| Option | Effect |
| --- | --- |
| `allow=shop.countries` | Scans of this collection do not fail the build. Repeat it for more collections |
| `allowGaps=true` | An incomplete check passes if it saw no scan. It still fails if it saw no queries |
| `format=json` | The report as JSON |

Status codes: 200 passed, 422 failed or incomplete, 409 no check is running, 400 a mistake in the request.
`start` answers 503 when MongoDB cannot be reached.
Call it on `127.0.0.1` or `localhost`; for another host name, set `AllowedHosts` as [backups.md](backups.md) describes.

One check runs at a time, and starting another replaces it. Everything that queries those databases counts,
so run one test job per stack.
