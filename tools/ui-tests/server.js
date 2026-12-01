// Build and serve the UI-test site without sending an executable path through a shell.
const { spawn } = require('child_process');
const path = require('path');

const root = path.resolve(__dirname, '..', '..');
const site = path.join(root, '.ui-site');
const python = process.env.PYTHON || (process.platform === 'win32' ? 'python' : 'python3');

const run = (args) => new Promise((resolve, reject) => {
  const child = spawn(python, args, { stdio: 'inherit' });
  child.once('error', reject);
  child.once('exit', (code, signal) => {
    if (code === 0) resolve();
    else reject(new Error(`Python ${signal ? `received ${signal}` : `exited with ${code}`}`));
  });
});

async function main() {
  await run([path.join(root, 'tools', 'pages', 'build.py'), site]);
  const server = spawn(python, [path.join(__dirname, 'serve.py'), site, '8781'], { stdio: 'inherit' });
  server.once('error', (error) => {
    console.error(error.message);
    process.exit(1);
  });
  ['SIGINT', 'SIGTERM'].forEach((signal) => process.on(signal, () => server.kill(signal)));
  server.once('exit', (code, signal) => process.exit(signal ? 1 : (code ?? 1)));
}

main().catch((error) => {
  console.error(error.message);
  process.exit(1);
});
