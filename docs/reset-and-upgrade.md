# Reset and upgrade

All state lives in three named volumes: `db` (data), `configdb` (replica set config) and `mongot`
(search index data). With the include approach their names are prefixed with your compose project
name (`<project>_db`, and so on); `docker volume ls` shows them.

## Restart (keeps data)

```
docker compose restart mongod app
```

Restart `app` together with `mongod`: the app shares mongod's network namespace, so it must restart
whenever mongod is recreated. Compose does this for you on `up` (`restart: true` on the dependency).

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

This removes every volume of the project, including your own services' volumes if they have any.
To wipe only this stack's volumes, remove `<project>_db`, `<project>_configdb` and `<project>_mongot`
by name instead. Change credentials only with a full reset: the root user is created once.

## Upgrade

1. Take a copy first if the data matters: `docker compose exec -T mongod mongodump -u admin -p <password> --authenticationDatabase admin --archive > backup.archive`
   (use `exec -T`; this streams the backup to your host, outside the volumes).
   Note that `mongodump` does **not** include search index definitions; keep them in your code or note them down.
2. Update the checkout: run `git pull` inside the LocalAtlasForDev folder, or `git submodule update --remote` and commit the new pointer.
3. `docker compose up -d --build`. The app image is rebuilt; mongod is recreated only when its image or configuration changed (which restarts `app` too).

### Changing the MongoDB version

Set `MONGODB_VERSION` to a newer tag in `.env` and `up` again. MongoDB only supports moving up one
major release at a time and will refuse to start if the feature compatibility version is too old.
Downgrading an existing data volume is not supported: reset instead. Match `MONGODB_VERSION` to the
major version of your Atlas cluster.
