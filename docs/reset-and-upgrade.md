# Reset and upgrade

All state lives in named volumes: `db` (data), `configdb` (replica set config), `mongot`
(search index data) and `backups` (the Backups page, unless `DB_OVERSIGHT_BACKUP_PATH` points elsewhere). With the include approach their names are prefixed with your compose project
name (`<project>_db`, and so on); `docker volume ls` shows them.

## Restart (keeps data)

```
docker compose restart mongod
```

The app stays up and shows the database and search engine coming back. The small `net` container holds the
network that `mongod` and `app` share. If you restart it with plain `docker restart`, restart the other two
after it: `docker compose restart mongod app`.

## Reset search only

If search indexes are stuck and you want to rebuild them, you can delete only the `mongot` volume
and keep your data. We have **not tested** whether index definitions survive this (they may live on
that volume), so note your definitions first (the Search indexes page shows them) and be ready to
recreate them.

```
docker compose down
docker volume rm <project>_mongot
docker compose up -d
```

## Full reset (deletes all data)

```
docker compose down -v
```

This removes every volume of the project, including your own services' volumes if they have any, and the
`backups` volume. Download any backup you want to keep first, or keep backups in a host folder
(see [backups.md](backups.md)).
To wipe only this stack's volumes, remove `<project>_db`, `<project>_configdb` and `<project>_mongot`
by name instead. Change credentials only with a full reset: the root user is created once.

## Upgrade

If you first installed this as LocalAtlasForDev (0.1.0 or older), read
[Upgrading from LocalAtlasForDev](#upgrading-from-localatlasfordev) before step 2.

1. Take a backup first if the data matters: **Back up now** on the Backups page saves the data and the search
   index definitions. See [backups.md](backups.md).
2. Get the new `compose.yml`: download it again as in the README's quick start. With a checkout, run `git pull`
   inside the DB Oversight folder, or `git submodule update --remote` and commit the new pointer.
3. `docker compose pull`, then `docker compose up -d`. If your `.env` sets `DB_OVERSIGHT_VERSION` to one release,
   change it first. mongod is recreated only when its image or configuration changed.

### Upgrading from LocalAtlasForDev

DB Oversight is the new name of LocalAtlasForDev. **Before you start the new `compose.yml`**, add this line to the
`.env` next to it:

```
COMPOSE_PROJECT_NAME=localatlas
```

Docker names volumes after the Compose project, and the project's name changed. Without the line, Compose reports
that the ports are in use or starts with an empty database. Your data is not lost. Stop the new
project with `docker compose -p db-oversight down`, add the line, then run `docker compose up -d` again. Skip it if your own project pulls this stack in with `include`, because the volumes
then carry your project's name.

If `.env` sets `LOCALATLAS_VERSION` to 0.1.0 or an alpha, change it to `latest` or a version from 0.2.0 on: older
ones exist only at the old image address, `ghcr.io/seertenedos/localatlasfordev`.

The old names of settings still work:

| Old name | New name |
| --- | --- |
| `LOCALATLAS_*` in `.env` | `DB_OVERSIGHT_*`, which need the new `compose.yml`. If both are set, the new name wins |
| `LocalAtlas__*` environment variables on the app | `DbOversight__*`. If both are set, the old name wins, and the app logs a warning |
| `X-LocalAtlas` request header | `X-DbOversight` |

### Changing the MongoDB version

Set `MONGODB_VERSION` to a newer tag in `.env` and `up` again. MongoDB only supports moving up one
major release at a time and will refuse to start if the feature compatibility version is too old.
Downgrading an existing data volume is not supported: reset instead. Match `MONGODB_VERSION` to the
major version of your Atlas cluster.
