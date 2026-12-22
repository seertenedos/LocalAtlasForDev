# Backups

The **Backups** page takes and restores backups of the local database, including search index definitions.

## What a backup holds

- Every user database, written by `mongodump` (one run per database, gzipped). `admin`, `config`, `local`,
  databases whose names start with `__` (mongot's `__mdb_internal_search`) and the setup check's
  `db_oversight_setup` are skipped, so users and passwords are never in a backup.
- The definition of every search index on those databases. `mongodump` does not carry search indexes, so the
  app saves them in `backup.json` beside the dump.

Each backup is a folder: `<id>/backup.json` and `<id>/dump/<database>/*.gz`. The dump is in mongodump's
own layout, so you can also restore it by hand with `mongorestore --gzip --dir <id>/dump`.

## What a restore does

1. Optionally (ticked by default) takes a backup of the current data first, named "Before restoring <id>".
2. Drops each database that is in the backup, with its search indexes.
3. Runs `mongorestore --drop` on the dump.
4. Recreates the saved search indexes. They then rebuild, which the Search indexes page shows.

Before anything is dropped, the app checks that the backup has a dump for every database it lists and runs
`mongorestore --dryRun`, so a broken backup or a tool that cannot start changes nothing. Databases that are
**not** in the backup are left alone. Changes made since the backup in the databases that
are in it are lost, which is why the backup-first box is ticked by default.

Only one backup, restore or delete runs at a time. An operation keeps running if you close the page.
Profiling is turned back on for restored databases by the app's regular 30-second setup sweep.

Each database is dumped separately, so a backup is not a single point-in-time snapshot across databases. For a
dev database that is quiet while you back it up, this does not matter.

## Where backups live

By default in the `backups` named volume, mounted at `/backups` in the app container.
`docker compose down -v` **deletes that volume** along with the data. To keep backups outside Docker, set
`DB_OVERSIGHT_BACKUP_PATH` in `.env` to a host folder, for example `DB_OVERSIGHT_BACKUP_PATH=./backups`. A
relative path is relative to the compose file that declares the service (with `include`, the
DB Oversight folder). On Linux the folder must be writable by uid 1654, the app's user:
`mkdir -p backups && sudo chown 1654 backups`.

**Download** gives a backup as a zip. **Upload…** adds such a zip back to the list (from this machine or a
colleague's), after which **Restore** loads it. Uploads are checked before anything is written: only
`backup.json` and `dump/<database>/<file>.gz` entries are accepted, any path that could leave the backup folder
is refused, and the zip may be at most `DbOversight__Backups__MaxUploadMb` (default 4096 MB) and unpack to at
most twice that. An upload keeps its backup id unless that id is taken. Unzipping a download into the backups
folder by hand works too. The browser upload streams through the page's live connection, which is slow for
zips of several GB, and no backup or restore can start meanwhile: for those, use
`curl -H 'X-DbOversight: 1' -H 'Content-Type: application/zip' --data-binary @backup.zip http://localhost:5080/api/backups/upload`.

Backups use the same disk as the database. mongot stops building search indexes at about 85% disk use, so the
page warns from 80% and refuses to take a backup from 85%.

## HTTP API

For scripts and CI. Requests that change something need the header `X-DbOversight: 1`; a browser will not
send it from another site, so a web page cannot trigger a restore. The app also answers only requests
addressed to `localhost`, `127.0.0.1` or `[::1]` (ASP.NET Core `AllowedHosts`), which stops DNS rebinding. If
you reach the app under another name, set the `AllowedHosts` environment variable on the app service, for
example `AllowedHosts: "localhost;127.0.0.1;myhost"`.

| Request | Does |
| --- | --- |
| `GET /api/backups` | Lists backups, newest first |
| `POST /api/backups` with optional JSON `{"note": "..."}` | Takes a backup and waits for it |
| `POST /api/backups/{id}/restore?backupFirst=false` | Restores (backupFirst defaults to true) |
| `DELETE /api/backups/{id}` | Deletes a backup |
| `GET /api/backups/{id}/download` | The backup as a zip |
| `POST /api/backups/upload` with the zip as the body | Adds an uploaded backup; 400 says why one is refused |

Success is 200 with the outcome as JSON. A failure is 500 with the outcome, 409 if another operation is
running, 404 for an unknown backup and 400 for a malformed id or a missing header.

```
curl -X POST -H 'X-DbOversight: 1' -H 'Content-Type: application/json' -d '{"note":"before test run"}' http://localhost:5080/api/backups
```

## How the tools get there

The app image carries `mongodump` and `mongorestore` from the MongoDB Database Tools (version pinned in the
Dockerfile, `MONGODB_TOOLS_VERSION`). They connect with the app's own credentials through a temporary config
file, so the password never appears in a process list.
