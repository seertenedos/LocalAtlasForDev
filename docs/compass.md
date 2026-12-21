# Compass and search indexes

Status: server-side checks recorded below; the Compass desktop UI itself has not been exercised.

MongoDB documents search index management in Compass only for Atlas clusters and Atlas CLI local deployments
([docs](https://www.mongodb.com/docs/compass/indexes/create-search-index/)). The `mongodb-atlas-local` image used here is
that kind of deployment, but self-managed servers are not covered.

What the compose stack's server answers (MongoDB 9.0.9, atlas-local, CI run):

- `{ atlasVersion: 1 }` fails with `no such command`.
- `buildInfo.versionArray` is `[9, 0, 9, 0]`.
- `$listSearchIndexes` aggregation works and returns `[]` for a collection with no search index.

Use the **Search indexes** page of this app for search index work. Compass is fine for browsing data, running
queries and managing ordinary indexes against `mongodb://admin:devpassword@127.0.0.1:27017/?authSource=admin&directConnection=true`.
