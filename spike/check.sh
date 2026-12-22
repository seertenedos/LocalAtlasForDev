#!/usr/bin/env bash
# Spike probe: brings up one layout and prints evidence for every open assumption.
# Usage: spike/check.sh <atlas-local|split>
# Exits non-zero only if the core path (auth + search index READY + $search) fails.
set -u
variant="$1"
cd "$(dirname "$0")/$variant"
U="${DB_OVERSIGHT_ADMIN_USER:-admin}"; P="${DB_OVERSIGHT_ADMIN_PASSWORD:-devpassword}"
section() { echo; echo "=================== $* ==================="; }
msh() { docker compose exec -T mongod mongosh --quiet --norc -u "$U" -p "$P" --authenticationDatabase admin "$@"; }
if [ "$variant" = split ]; then MONGOT_SVC=mongot; else MONGOT_SVC=mongod; fi

section "image defaults"
if [ "$variant" = split ]; then
  docker run --rm --entrypoint cat "mongodb/mongodb-community-search:${MONGOT_VERSION:-1.80.0}" /mongot-on-prem/config.default.yml
  docker run --rm --entrypoint sh "mongodb/mongodb-community-search:${MONGOT_VERSION:-1.80.0}" -c 'id; ls -la /mongot-on-prem | head -30'
fi

section "disk before"
df -h / | tail -1

section "compose up"
docker compose pull -q
start=$(date +%s)
docker compose up -d --wait --wait-timeout 240; up_rc=$?
echo "up rc=$up_rc after $(( $(date +%s) - start ))s"
docker compose ps -a

section "auth: unauthenticated command must fail, authenticated must work"
docker compose exec -T mongod mongosh --quiet --norc --eval 'try { printjson(db.adminCommand({listDatabases:1}).ok) } catch (e) { print("UNAUTH REJECTED: " + e.codeName) }'
msh --eval 'printjson({version: db.version(), hello: db.hello().isWritablePrimary, set: db.hello().setName, me: db.hello().me, users: db.getSiblingDB("admin").getUsers().users.map(u => u.user + ":" + u.roles.map(r => r.role).join(","))})'
msh --eval 'printjson(db.adminCommand({getParameter:1, mongotHost:1, searchIndexManagementHostAndPort:1}))'
msh --eval 'printjson(db.adminCommand({getCmdLineOpts:1}).parsed)'

section "processes and listening ports in the mongot container"
docker compose exec -T "$MONGOT_SVC" sh -c 'for p in /proc/[0-9]*; do tr "\0" " " < $p/cmdline 2>/dev/null | cut -c1-600; echo; done | grep -v "^$"' 
docker compose exec -T "$MONGOT_SVC" sh -c 'cat /proc/net/tcp 2>/dev/null | awk "NR>1 && \$4==\"0A\" {print \$2}"; (ss -ltn 2>/dev/null || netstat -ltn 2>/dev/null || true)'
docker compose exec -T "$MONGOT_SVC" sh -c 'find / -xdev \( -name "*.yml" -o -name "*.yaml" \) 2>/dev/null | grep -i -E "mongot|search" | head; which mongodump mongorestore mongosh curl 2>&1'

section "wait for mongot, then core path: create search index, wait READY, run \$search"
msh --eval '
const d = db.getSiblingDB("spike");
d.setProfilingLevel(2);
d.items.drop();
d.items.insertMany(Array.from({length: 500}, (_, i) => ({_id: i, name: "widget " + i, tag: i % 7, body: i % 2 ? "quick brown fox" : "lazy dog"})));
let created = false, err = null;
for (let i = 0; i < 60 && !created; i++) {
  try { d.items.createSearchIndex("default", {mappings: {dynamic: true}}); created = true; }
  catch (e) { err = e; sleep(2000); }
}
if (!created) { print("CREATE FAILED: " + err); quit(2); }
let idx = null;
for (let i = 0; i < 90; i++) {
  idx = d.items.getSearchIndexes()[0];
  if (idx && idx.status === "READY" && idx.queryable) break;
  sleep(2000);
}
print("LISTING:"); printjson(idx);
const hits = d.items.aggregate([{$search: {index: "default", text: {query: "fox", path: "body"}}}, {$limit: 3}, {$project: {name: 1, score: {$meta: "searchScore"}}}]).toArray();
print("SEARCH HITS: " + hits.length); printjson(hits[0]);
d.items.find({tag: 3}).sort({name: 1}).toArray();
quit(idx && idx.status === "READY" && hits.length > 0 ? 0 : 3);
'; core_rc=$?
echo "core rc=$core_rc"

section "vector search index"
msh --eval '
const d = db.getSiblingDB("spike");
d.vecs.drop();
d.vecs.insertMany(Array.from({length: 50}, (_, i) => ({_id: i, v: [Math.sin(i), Math.cos(i), i / 50]})));
try {
  d.vecs.createSearchIndex("vec", "vectorSearch", {fields: [{type: "vector", path: "v", numDimensions: 3, similarity: "cosine"}]});
  let idx; for (let i = 0; i < 60; i++) { idx = d.vecs.getSearchIndexes()[0]; if (idx && idx.queryable) break; sleep(2000); }
  printjson(idx);
  printjson(d.vecs.aggregate([{$vectorSearch: {index: "vec", path: "v", queryVector: [0, 1, 0], numCandidates: 20, limit: 2}}]).toArray());
} catch (e) { print("VECTOR FAILED: " + e); }
'

section "mongot metrics and health, from a sibling container on the compose network"
net=$(docker inspect "$(docker compose ps -q mongod)" --format '{{range $k, $v := .NetworkSettings.Networks}}{{$k}}{{end}}')
for url in "http://$MONGOT_SVC:9946/metrics" "http://$MONGOT_SVC:8080/health" "http://$MONGOT_SVC:8080/ready"; do
  echo "--- $url"; docker run --rm --network "$net" curlimages/curl:latest -s -m 10 -w '\n[http %{http_code}]\n' "$url" | grep -v '^#' | grep -E 'http |status|SERVING|index_stats|jvm_memory_used|replicationLag|searchCommand' | cut -c1-220 | head -40
done
echo "--- same ports from inside the container network namespace (localhost)"
cid=$(docker compose ps -q "$MONGOT_SVC")
for url in "http://127.0.0.1:9946/metrics" "http://127.0.0.1:8080/health" "http://127.0.0.1:8080/ready"; do
  echo "--- $url"; docker run --rm --network "container:$cid" curlimages/curl:latest -s -m 10 -w '\n[http %{http_code}]\n' "$url" | grep -v '^#' | cut -c1-160 | head -8
done
echo "--- heap, disk and index metrics"
docker run --rm --network "container:$cid" curlimages/curl:latest -s -m 10 "http://127.0.0.1:9946/metrics" | grep -v '^#' | grep -i -E 'jvm_memory_max_bytes.*heap|disk|indexSizeBytes|numLuceneDocs|replicationLagMs|initialSync|paus' | cut -c1-240 | head -40 || true
echo "--- metric names (distinct)"
docker run --rm --network "container:$cid" curlimages/curl:latest -s -m 10 "http://127.0.0.1:9946/metrics" | grep -v '^#' | sed -E 's/[{ ].*//' | sort -u | wc -l

section "profiler: what level 2 captures, how \$search appears, how fast it fills"
msh --eval '
const d = db.getSiblingDB("spike");
printjson(d.getProfilingStatus());
printjson(d.system.profile.stats ? {size: d.system.profile.stats().size, maxSize: d.system.profile.stats().maxSize, count: d.system.profile.countDocuments({})} : null);
const s = d.system.profile.find({"command.pipeline.0.$search": {$exists: true}}).sort({ts: -1}).limit(1).toArray()[0];
print("SEARCH PROFILE ENTRY keys: " + (s ? Object.keys(s).join(",") : "none")); if (s) printjson({planSummary: s.planSummary, millis: s.millis, docsExamined: s.docsExamined, keysExamined: s.keysExamined, nreturned: s.nreturned, appName: s.appName, queryShapeHash: s.queryShapeHash, planCacheShapeHash: s.planCacheShapeHash});
const f = d.system.profile.find({op: "query", "command.find": "items"}).sort({ts: -1}).limit(1).toArray()[0];
print("FIND PROFILE ENTRY:"); if (f) printjson({planSummary: f.planSummary, millis: f.millis, docsExamined: f.docsExamined, keysExamined: f.keysExamined, nreturned: f.nreturned, hasSortStage: f.hasSortStage, appName: f.appName, queryShapeHash: f.queryShapeHash, planCacheShapeHash: f.planCacheShapeHash, queryHash: f.queryHash});
const d2 = db.getSiblingDB("spike_new_db"); d2.c.insertOne({a: 1}); print("NEW DB default profiling:"); printjson(d2.getProfilingStatus());
'

section "\$queryStats, dbStats, indexStats, roles"
msh --eval '
try { const r = db.getSiblingDB("admin").aggregate([{$queryStats: {}}, {$limit: 2}]).toArray(); print("QUERYSTATS OK entries=" + r.length); if (r[0]) printjson(Object.keys(r[0])); } catch (e) { print("QUERYSTATS FAILED: " + e.codeName + " " + e.message); }
const s = db.getSiblingDB("spike").stats(); printjson({fsUsedSize: s.fsUsedSize, fsTotalSize: s.fsTotalSize, dataSize: s.dataSize, indexSize: s.indexSize});
printjson(db.getSiblingDB("spike").items.aggregate([{$indexStats: {}}]).toArray());
const ss = db.serverStatus(); printjson({mem: ss.mem, conn: ss.connections, cacheMax: ss.wiredTiger.cache["maximum bytes configured"]});
'

section "backup tools"
docker compose exec -T mongod sh -c 'which mongodump mongorestore; mongodump --version 2>&1 | head -2'
docker compose exec -T mongod sh -c "mongodump --quiet -u '$U' -p '$P' --authenticationDatabase admin --db spike --archive=/tmp/spike.archive --gzip && ls -la /tmp/spike.archive && mongorestore --quiet -u '$U' -p '$P' --authenticationDatabase admin --archive=/tmp/spike.archive --gzip --nsFrom 'spike.*' --nsTo 'spike_restored.*' ; echo restore rc=\$?" 
msh --eval 'const r = db.getSiblingDB("spike_restored"); print("restored docs=" + r.items.countDocuments({})); try { print("restored search indexes:"); printjson(r.items.getSearchIndexes()); } catch (e) { print(e) }'

section "memory at idle"
sleep 20
docker stats --no-stream --format 'table {{.Name}}\t{{.MemUsage}}\t{{.CPUPerc}}'

section "mongot logs before restart (first 45 lines, then anything about disk/pause)"
docker compose logs --no-color "$MONGOT_SVC" 2>&1 | grep -i -E 'mongot|search' | grep -v -E '"c":"(NETWORK|ACCESS|-)"' | head -45 | cut -c1-420
docker compose logs --no-color "$MONGOT_SVC" 2>&1 | grep -i -E 'disk|paus|utiliz|threshold' | grep -v 'Retrying in' | head -15 | cut -c1-600

section "restart survives (down without -v, up again)"
docker compose down >/dev/null 2>&1
docker compose up -d --wait --wait-timeout 240; echo "second up rc=$?"
msh --eval 'const d = db.getSiblingDB("spike"); let idx; for (let i = 0; i < 60; i++) { try { idx = d.items.getSearchIndexes()[0]; if (idx && idx.queryable) break; } catch (e) {} sleep(2000); } print("after restart: " + (idx ? idx.status : "none") + " docs=" + d.items.countDocuments({}));'

section "logs (tail)"
docker compose logs --no-color --tail 400 2>&1 | grep -v -E '"c":"(NETWORK|ACCESS|-)"' | tail -25 | cut -c1-400

echo; echo "RESULT variant=$variant up_rc=$up_rc core_rc=$core_rc"
[ "$core_rc" = 0 ]
