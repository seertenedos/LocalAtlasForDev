import { MongoClient } from 'mongodb';

const user = encodeURIComponent(process.env.DB_OVERSIGHT_ADMIN_USER ?? 'admin');
const password = encodeURIComponent(process.env.DB_OVERSIGHT_ADMIN_PASSWORD ?? 'devpassword');
const port = process.env.DB_OVERSIGHT_MONGO_PORT ?? '27017';

/** Connects to the compose stack's mongod as the admin user and runs `fn`. */
export async function withMongo<T>(fn: (client: MongoClient) => Promise<T>, appName = 'db-oversight-e2e'): Promise<T> {
  const client = new MongoClient(
    process.env.DB_OVERSIGHT_IT_MONGO ??
      `mongodb://${user}:${password}@127.0.0.1:${port}/?authSource=admin&directConnection=true`,
    { appName },
  );
  try {
    return await fn(client);
  } finally {
    await client.close();
  }
}
