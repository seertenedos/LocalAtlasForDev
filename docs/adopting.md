# Adding LocalAtlasForDev to your project

LocalAtlasForDev is a compose file. Your project pulls it in with the compose `include` directive,
so you get MongoDB 9 with Search plus the oversight app without copying any service definitions.
Needs Docker Compose 2.20 or newer.

## 1. Get the files

Check this repository out next to (or inside) your project, for example as a git submodule:

```
git submodule add https://github.com/seertenedos/LocalAtlasForDev.git tools/LocalAtlasForDev
```

## 2. Include it

In your project's `compose.yml`:

```yaml
include:
  - path: ./tools/LocalAtlasForDev/compose.yml
```

See [examples/compose.yml](examples/compose.yml) for a complete file with a dependent service.
The included services are `mongod` (MongoDB with Search, `mongodb/mongodb-atlas-local`), `app`
(the oversight UI) and `net`, an idle container that holds the network the other two share. Ports, networks
and aliases belong on `net` if you override them; `depends_on` still uses `mongod`. Relative paths inside the included file resolve against its own folder.
The `app` image is pulled, not built. Compose also supports including straight from git
(`path: https://github.com/seertenedos/LocalAtlasForDev.git`); we have not tested that form here.

## 3. Start and connect

```
docker compose up -d
```

| What | Where |
| --- | --- |
| Oversight UI | http://127.0.0.1:5080 |
| MongoDB from your host | `mongodb://admin:devpassword@127.0.0.1:27017/?authSource=admin&directConnection=true` |
| MongoDB from a container in your compose project | `mongodb://admin:devpassword@mongod:27017/?authSource=admin&directConnection=true` |

The table shows defaults; the credentials and host port follow the settings below.
Search indexes are managed in the UI (Search indexes page), or with the driver's `createSearchIndex`.

## Settings

Put these in your project's `.env` (compose reads it for included files too). Set the credentials
before the first `up`: the user is created once, on an empty data volume.

| Variable | Default | Purpose |
| --- | --- | --- |
| `LOCALATLAS_ADMIN_USER` | `admin` | Root user |
| `LOCALATLAS_ADMIN_PASSWORD` | `devpassword` | Root password. Dev only: ports are bound to loopback |
| `LOCALATLAS_MONGO_PORT` | `27017` | Host port for MongoDB |
| `LOCALATLAS_UI_PORT` | `5080` | Host port for the UI |
| `LOCALATLAS_VERSION` | `latest` | App image: the newest release, one release such as `0.1.0`, or `edge` for the newest build of `main` (amd64 only) |
| `MONGODB_VERSION` | `9.0.9` | atlas-local image tag |
| `MONGOT_JAVA_OPTIONS` | `-Xms512m -Xmx512m` | Heap for the bundled Search engine |
| `LOCALATLAS_CACHE_SIZE_MB` | `512` | WiredTiger cache the app applies at runtime (0 = mongod default) |
| `LOCALATLAS_PROFILE_SIZE_MB` | `16` | Profiler buffer (`system.profile`) per database |

If you already run something on 27017, set `LOCALATLAS_MONGO_PORT` rather than editing the compose file.

## Catch missing indexes in CI

The same stack can fail your build when your tests cause a collection scan: see [query-check.md](query-check.md).

## Gotchas

- **Disk space.** Search (mongot) stops building indexes when the disk is about 85% full; indexes stay
  `PENDING`. The UI's Setup and Overview pages will say so. Free space and it resumes.
- **Compose project name.** Volumes are prefixed with your project's name, so the data belongs to
  your project, not to a shared `localatlas` project.
- **Dev only.** Plain HTTP, a default password and no TLS. Do not expose the ports beyond loopback.

See [reset-and-upgrade.md](reset-and-upgrade.md) for starting over and moving to a newer version.
