import { MongoClient } from 'mongodb';

const user = encodeURIComponent(process.env.LOCALATLAS_ADMIN_USER ?? 'admin');
const password = encodeURIComponent(process.env.LOCALATLAS_ADMIN_PASSWORD ?? 'devpassword');
const port = process.env.LOCALATLAS_MONGO_PORT ?? '27017';

/** Connects to the compose stack's mongod as the admin user and runs `fn`. */
export async function withMongo<T>(fn: (client: MongoClient) => Promise<T>, appName = 'localatlas-e2e'): Promise<T> {
  const client = new MongoClient(
    process.env.LOCALATLAS_IT_MONGO ??
      `mongodb://${user}:${password}@127.0.0.1:${port}/?authSource=admin&directConnection=true`,
    { appName },
  );
  try {
    return await fn(client);
  } finally {
    await client.close();
  }
}
