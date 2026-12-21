# Backups

The **Backups** page takes and restores backups of the local database, including search index definitions.

## What a backup holds

- Every user database, written by `mongodump` (one run per database, gzipped). `admin`, `config`, `local`,
  databases whose names start with `__` (mongot's `__mdb_internal_search`) and the setup check's
  `localatlas_setup` are skipped, so users and passwords are never in a backup.
- The definition of every search index on those databases. `mongodump` does not carry search indexes, so the
  app saves them in `backup.json` beside the dump.

Each backup is a folder: `<id>/backup.json` and `<id>/dump/<database>/*.gz`. The dump is in mongodump's
own layout, so you can also restore it by hand with `mongorestore --gzip --dir <id>/dump`.

## What a restore does

1. Optionally (ticked by default) takes a backup of the current data first, named "Before restoring <id>".
2. Drops each database that is in the backup, with its search indexes.
3. Runs `mongorestore --drop` on the dump.
4. Recreates the saved search indexes. They then rebuild, which the Search indexes page shows.

Databases that are **not** in the backup are left alone. Changes made since the backup in the databases that
are in it are lost, which is why the backup-first box is ticked by default.

Only one backup, restore or delete runs at a time. An operation keeps running if you close the page.

## Where backups live

By default in the `backups` named volume, mounted at `/backups` in the app container.
`docker compose down -v` **deletes that volume** along with the data. To keep backups outside Docker, set
`LOCALATLAS_BACKUP_PATH` in `.env` to a host folder, for example `LOCALATLAS_BACKUP_PATH=./backups`. A
relative path is relative to the compose file that declares the service (with `include`, the
LocalAtlasForDev folder). On Linux the folder must be writable by uid 1654, the app's user:
`mkdir -p backups && sudo chown 1654 backups`.

**Download** gives a backup as a zip. Unzip it into the backups folder and it appears in the list again.

Backups use the same disk as the database. mongot stops building search indexes at about 85% disk use, and the
page warns from 80%.

## HTTP API

For scripts and CI. Requests that change something need the header `X-LocalAtlas: 1`; a browser will not
send it from another site, so a web page cannot trigger a restore.

| Request | Does |
| --- | --- |
| `GET /api/backups` | Lists backups, newest first |
| `POST /api/backups` with optional JSON `{"note": "..."}` | Takes a backup and waits for it |
| `POST /api/backups/{id}/restore?backupFirst=false` | Restores (backupFirst defaults to true) |
| `DELETE /api/backups/{id}` | Deletes a backup |
| `GET /api/backups/{id}/download` | The backup as a zip |

Success is 200 with the outcome as JSON. A failure is 500 with the outcome, 409 if another operation is
running, 404 for an unknown backup and 400 for a malformed id or a missing header.

```
curl -X POST -H 'X-LocalAtlas: 1' -H 'Content-Type: application/json' -d '{"note":"before test run"}' http://localhost:5080/api/backups
```

## How the tools get there

The app image carries `mongodump` and `mongorestore` from the MongoDB Database Tools (version pinned in the
Dockerfile, `MONGODB_TOOLS_VERSION`). They connect with the app's own credentials through a temporary config
file, so the password never appears in a process list.
