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

If search indexes are stuck or you want them rebuilt from scratch, but you want to keep your data:
stop the stack, delete only the `mongot` volume, start again. mongot re-syncs from the collections
and rebuilds every index defined on the database.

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

1. Take a copy first if the data matters: `docker compose exec mongod mongodump -u admin -p <password> --authenticationDatabase admin --archive=/data/db/backup.archive`.
   Note that `mongodump` does **not** include search index definitions; keep them in your code or note them down.
2. Update the checkout: `git pull` (or `git submodule update --remote`).
3. `docker compose up -d --build`. The app image is rebuilt; mongod is recreated only when its image tag changed.

### Changing the MongoDB version

Set `MONGODB_VERSION` to a newer tag in `.env` and `up` again. MongoDB only supports moving up one
major release at a time and will refuse to start if the feature compatibility version is too old.
Downgrading an existing data volume is not supported: reset instead. Atlas environments run
MongoDB 9, so staying on 9.0.x matches them.
