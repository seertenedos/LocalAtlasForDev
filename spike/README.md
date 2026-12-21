# Compose spike

Two candidate layouts for the dev stack, both with username and password authentication,
probed by `spike/check.sh` in the `compose-spike` GitHub Actions workflow.

| | `atlas-local/` | `split/` |
| --- | --- | --- |
| Containers | 1 (`mongodb/mongodb-atlas-local:9.0.9`, bundles mongot 1.80.0) | 2 + one-shot init (`mongodb-community-server:9.0.9-ubi9`, `mongodb-community-search:1.80.0`) |
| Replica set, keyfile, users | Done by the image from two env vars | Init container writes keyfile and password file; mongod healthcheck runs `scripts/bootstrap.js` |
| Search and vector search index reach READY, `$search` works | Yes | Yes |
| mongot metrics (9946) and health (8080) | Loopback only; reachable from a container sharing the network namespace | Reachable from any container on the compose network |
| mongod startup flags (profiler, cache size) | Not configurable; set at runtime | Configurable in compose |
| mongosh, mongodump, mongorestore in the image | Yes | Yes (server image) |
| Idle memory, mongot heap capped at 512 MB | about 630 MiB | about 780 MiB |
| Survives `down` / `up` | Yes | Yes |

Findings that apply to both:

- mongot will not build indexes when the filesystem is about 85% full or more. Indexes stay
  `PENDING`, `/ready` returns 503 `NOT_SERVING`, and the log only says "Initial sync is paused".
  Seen at 83% used before image pulls; fine at 57%.
- `/health` returns `SERVING` even when no index can build. Use `/ready`.
- New databases start with profiling off unless mongod is started with `--profile`.
- `$queryStats` works on Community 9.0.9.
- A `$search` aggregate appears in `system.profile` with `queryShapeHash` but no `planSummary`.
- `mongodump` / `mongorestore` do not carry search index definitions; they must be saved and
  recreated separately.
- `JDK_JAVA_OPTIONS` caps the mongot heap in the split layout ("Picked up JDK_JAVA_OPTIONS").
- In the mongot config file, `replicationReader` belongs under `syncSource`, not `syncSource.replicaSet`.

Run locally: `spike/check.sh atlas-local` or `spike/check.sh split` (needs Docker and bash).
