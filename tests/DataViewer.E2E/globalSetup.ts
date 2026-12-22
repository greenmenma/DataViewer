import { startDatabase, stopDatabase } from './externalDatabase.mjs';

/** DOCKER_HOST があるときだけ、検索のテストに使う DB を用意する。ポートは環境変数でテストに渡す。 */
export default function globalSetup() {
  if (!process.env.DOCKER_HOST) return;
  process.env.E2E_POSTGRES_PORT = String(startDatabase());
  return () => stopDatabase();
}
