// Runs inside the mongod container (as its healthcheck) with mongosh on localhost.
// First run: uses the localhost exception to initiate the replica set and create users.
// Later runs: authenticates and verifies. Exits 0 only when the node is a writable primary
// and both users exist.
const env = process.env;
const adminUser = env.DB_OVERSIGHT_ADMIN_USER;
const adminPwd = env.DB_OVERSIGHT_ADMIN_PASSWORD;
const mongotPwd = env.DB_OVERSIGHT_MONGOT_PASSWORD;
const admin = db.getSiblingDB("admin");

let authed = false;
try { authed = admin.auth(adminUser, adminPwd).ok === 1; } catch (e) { /* no users yet */ }

let initiated = true;
try { rs.status(); } catch (e) {
  if (e.codeName === "NotYetInitialized") { initiated = false; }
  else if (authed) { throw e; }
  else { initiated = false; }
}
if (!initiated) {
  try {
    rs.initiate({ _id: "rs0", members: [{ _id: 0, host: "mongod:27017" }] });
  } catch (e) {
    if (e.codeName !== "AlreadyInitialized") { print("rs.initiate failed: " + e); quit(1); }
  }
}
let primary = false;
for (let i = 0; i < 40 && !primary; i++) {
  try { primary = db.hello().isWritablePrimary === true; } catch (e) { /* retry */ }
  if (!primary) sleep(500);
}
if (!primary) { print("not primary yet"); quit(1); }

if (!authed) {
  try {
    admin.createUser({ user: adminUser, pwd: adminPwd, roles: ["root"] });
  } catch (e) { print("create admin failed: " + e); quit(1); }
  admin.auth(adminUser, adminPwd);
}
if (admin.getUser("mongot") === null) {
  admin.createUser({ user: "mongot", pwd: mongotPwd, roles: ["searchCoordinator"] });
}
quit(0);
