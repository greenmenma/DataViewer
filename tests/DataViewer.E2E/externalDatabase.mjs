// 通しのテスト用に、PostgreSQL のコンテナーへ架空の受注 10 万行を作る。
// docker コマンドを使うため、DOCKER_HOST が必要（README を参照）。
import { execFileSync } from 'node:child_process';

export const CONTAINER = 'dataviewer-e2e-postgres';
export const DATABASE = 'sales';
export const READER = { userName: 'reader', password: 'Read-Only-Passw0rd' };

/** 受注の行数。地域が「東京」の行は 24,743 行（4 行に 1 行、97 行に 1 行は地域が空）。 */
export const ORDER_COUNT = 100_000;
export const TOKYO_COUNT = 24_743;

const docker = (...args) => execFileSync('docker', args, { encoding: 'utf8', stdio: ['pipe', 'pipe', 'pipe'] }).trim();

const psql = (database, sql) =>
  execFileSync('docker', ['exec', '-i', CONTAINER, 'psql', '-h', '127.0.0.1', '-U', 'postgres', '-d', database, '-v', 'ON_ERROR_STOP=1', '-q'], {
    input: sql,
    encoding: 'utf8',
    stdio: ['pipe', 'pipe', 'pipe'],
  });

const SETUP = `
CREATE TABLE orders (
  order_no   varchar(10) PRIMARY KEY,
  order_date date        NOT NULL,
  customer   varchar(60) NOT NULL,
  area       varchar(10),
  amount     numeric(12, 2),
  note       text
);
INSERT INTO orders
SELECT 'N' || lpad(i::text, 6, '0'),
       date '2024-01-01' + (i * 7919 % 730),
       (ARRAY['ひばり印刷', '髙橋商店', '山田製作所', 'Acme', 'acme'])[1 + i % 5],
       CASE WHEN i % 97 = 0 THEN NULL ELSE (ARRAY['東京', '大阪', '福岡', '札幌'])[1 + i % 4] END,
       CASE WHEN i % 50 = 0 THEN NULL ELSE (i * 37 % 1000) * 10 END,
       CASE WHEN i % 3 = 0 THEN '備考' || i END
FROM generate_series(1, ${ORDER_COUNT}) AS i;
ANALYZE orders;
CREATE ROLE ${READER.userName} LOGIN PASSWORD '${READER.password}';
GRANT CONNECT ON DATABASE ${DATABASE} TO ${READER.userName};
GRANT USAGE ON SCHEMA public TO ${READER.userName};
GRANT SELECT ON orders TO ${READER.userName};
`;

/** コンテナーを作り直してデータを入れ、接続に使うポートを返す。 */
export function startDatabase() {
  stopDatabase();
  docker('run', '-d', '--rm', '--name', CONTAINER, '-e', 'POSTGRES_PASSWORD=postgres', '-p', '127.0.0.1::5432', 'postgres:17-alpine');
  for (let i = 0; ; i++) {
    try {
      // 初期化中の仮のサーバーは TCP で待ち受けないため、TCP で接続できれば初期化は終わっている
      psql('postgres', 'SELECT 1');
      break;
    } catch (error) {
      if (i > 120) throw error;
      execFileSync('sleep', ['0.5']);
    }
  }
  psql('postgres', `CREATE DATABASE ${DATABASE};`);
  psql(DATABASE, SETUP);
  return Number(docker('port', CONTAINER, '5432/tcp').split(':').at(-1));
}

export function stopDatabase() {
  try {
    docker('rm', '-f', CONTAINER);
  } catch {
    // ないときは何もしない
  }
}
