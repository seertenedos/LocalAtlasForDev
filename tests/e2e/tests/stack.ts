import { execFileSync } from 'node:child_process';
import path from 'node:path';

const user = process.env.LOCALATLAS_ADMIN_USER ?? 'admin';
const password = process.env.LOCALATLAS_ADMIN_PASSWORD ?? 'devpassword';

/** Runs a mongosh script inside the mongod container and returns its output. */
export function mongosh(script: string): string {
  return execFileSync(
    'docker',
    ['compose', 'exec', '-T', 'mongod', 'mongosh', '--quiet', '-u', user, '-p', password,
      '--authenticationDatabase', 'admin', '--eval', script],
    { encoding: 'utf8', cwd: path.resolve(__dirname, '../../..') },
  ).trim();
}
