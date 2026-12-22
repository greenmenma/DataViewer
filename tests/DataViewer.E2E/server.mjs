// 一時フォルダーをデータの置き場所にしてアプリを起動し、終わったら消す
import { spawn } from 'node:child_process';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';

const [port, userId] = process.argv.slice(2);
const root = resolve(import.meta.dirname, '../..');
const dataDirectory = mkdtempSync(join(tmpdir(), 'dataviewer-e2e-'));

const server = spawn(
  'dotnet',
  [
    join(root, 'src/DataViewer.Server/bin/Debug/net11.0/DataViewer.Server.dll'),
    `--urls=http://localhost:${port}`,
    `--webroot=${join(root, 'src/DataViewer.Client/dist')}`,
    '--Hosting:PathBase=/DataViewer',
    `--Storage:DataDirectory=${dataDirectory}`,
    '--Authentication:Mode=Development',
    `--Authentication:DevelopmentUserId=${userId}`,
    '--Access:BootstrapAdministrators:0=U1001',
  ],
  {
    cwd: join(root, 'src/DataViewer.Server'),
    env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development' },
    stdio: 'inherit',
  },
);

for (const signal of ['SIGINT', 'SIGTERM']) {
  process.on(signal, () => server.kill());
}
server.on('exit', (code) => {
  rmSync(dataDirectory, { recursive: true, force: true });
  process.exit(code ?? 0);
});
