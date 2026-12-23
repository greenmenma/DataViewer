// 通しのテスト用に、PostgreSQL のコンテナーへ架空の受注 10 万行を作る。
// docker コマンドを使うため、DOCKER_HOST が必要（README を参照）。
import { execFileSync } from 'node:child_process';

export const CONTAINER = 'dataviewer-e2e-postgres';
export const DATABASE = 'sales';
export const READER = { userName: 'reader', password: 'Read-Only-Passw0rd' };
/** 更新用のアカウント。編集の通しのテストが使う表だけを変えられる。 */
export const WRITER = { userName: 'writer', password: 'Write-Passw0rd-7' };

/** 編集の通しのテストが使う表の行数。E0001〜E0020。奇数の行の担当は U4001。 */
export const EDIT_COUNT = 20;

/** ガントの通しのテストが使う工程の行数。T0001〜T1000。開始は 12 月 1 日から 20 日、終了は開始の 2 日後の 17:30。 */
export const PLAN_COUNT = 1_000;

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
CREATE TABLE edit_orders (
  order_no varchar(10) PRIMARY KEY,
  customer varchar(60) NOT NULL,
  amount   numeric(12, 0) CHECK (amount >= 0),
  owner    varchar(10),
  note     text
);
INSERT INTO edit_orders
SELECT 'E' || lpad(i::text, 4, '0'), '得意先' || i, i * 100, CASE WHEN i % 2 = 1 THEN 'U4001' ELSE 'U2001' END, NULL
FROM generate_series(1, ${EDIT_COUNT}) AS i;
GRANT SELECT ON edit_orders TO ${READER.userName};
CREATE ROLE ${WRITER.userName} LOGIN PASSWORD '${WRITER.password}';
GRANT CONNECT ON DATABASE ${DATABASE} TO ${WRITER.userName};
GRANT USAGE ON SCHEMA public TO ${WRITER.userName};
GRANT SELECT, INSERT, UPDATE, DELETE ON edit_orders TO ${WRITER.userName};
CREATE TABLE plan_tasks (
  task_no  varchar(10) PRIMARY KEY,
  task     varchar(20) NOT NULL,
  starts   date,
  ends     timestamp(0),
  due      date,
  progress numeric(3, 0),
  owner    varchar(10)
);
INSERT INTO plan_tasks
SELECT 'T' || lpad(i::text, 4, '0'),
       (ARRAY['設計', '部材手配', '加工', '組立', '検査'])[1 + i % 5],
       date '2026-12-01' + (i % 20),
       date '2026-12-01' + (i % 20) + 2 + time '17:30',
       CASE WHEN i % 5 = 0 THEN date '2026-12-01' + (i % 20) + 5 END,
       i % 101,
       CASE WHEN i % 2 = 1 THEN 'U4001' ELSE 'U2001' END
FROM generate_series(1, ${PLAN_COUNT}) AS i;
GRANT SELECT ON plan_tasks TO ${READER.userName};
GRANT SELECT, INSERT, UPDATE, DELETE ON plan_tasks TO ${WRITER.userName};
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

/** 外部 DB に SQL を実行し、結果を「|」区切りの行で返す。テストで DB の中身を確かめるときに使う。 */
export function query(sql) {
  return execFileSync('docker', ['exec', '-i', CONTAINER, 'psql', '-h', '127.0.0.1', '-U', 'postgres', '-d', DATABASE, '-At', '-v', 'ON_ERROR_STOP=1'], {
    input: sql,
    encoding: 'utf8',
    stdio: ['pipe', 'pipe', 'pipe'],
  }).trim();
}

export function stopDatabase() {
  try {
    docker('rm', '-f', CONTAINER);
  } catch {
    // ないときは何もしない
  }
}
