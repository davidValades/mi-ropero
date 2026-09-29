import { spawnSync } from 'node:child_process';
import { cp, mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

export function createBuildOutputConfig(apiOrigin) {
  let parsed;
  try {
    parsed = new URL(apiOrigin);
  } catch {
    throw new TypeError('WARDROBE_API_ORIGIN must be an HTTPS origin without a path.');
  }

  if (
    parsed.protocol !== 'https:' ||
    parsed.username ||
    parsed.password ||
    parsed.pathname !== '/' ||
    parsed.search ||
    parsed.hash
  ) {
    throw new TypeError('WARDROBE_API_ORIGIN must be an HTTPS origin without a path.');
  }

  const origin = parsed.origin;
  const noStore = { 'cache-control': 'no-store' };
  const disableRewriteCaching = [
    {
      type: 'request.headers',
      op: 'set',
      target: { key: 'x-vercel-enable-rewrite-caching' },
      args: '0',
    },
  ];
  return {
    version: 3,
    routes: [
      {
        src: '^/api/(.*)$',
        dest: `${origin}/api/$1`,
        headers: noStore,
        transforms: disableRewriteCaching,
      },
      {
        src: '^/health$',
        dest: `${origin}/health`,
        headers: noStore,
        transforms: disableRewriteCaching,
      },
      { handle: 'filesystem' },
      { src: '^/(.*)$', dest: '/index.html' },
    ],
  };
}

export async function packageStaticOutput(staticSource, outputRoot, apiOrigin) {
  const indexHtml = await readFile(path.join(staticSource, 'index.html'));
  if (indexHtml.length === 0) throw new Error('Published wwwroot/index.html is empty.');

  const config = createBuildOutputConfig(apiOrigin);
  await rm(outputRoot, { recursive: true, force: true });
  const staticOutput = path.join(outputRoot, 'static');
  await mkdir(staticOutput, { recursive: true });
  await cp(staticSource, staticOutput, { recursive: true });
  await writeFile(path.join(outputRoot, 'config.json'), `${JSON.stringify(config, null, 2)}\n`, 'utf8');
}

async function build() {
  const scriptDirectory = path.dirname(fileURLToPath(import.meta.url));
  const repositoryRoot = path.resolve(scriptDirectory, '../..');
  const outputRoot = path.join(scriptDirectory, '.vercel', 'output');
  const publishDirectory = await mkdtemp(path.join(os.tmpdir(), 'wardrobe-vercel-publish-'));

  try {
    const publish = spawnSync(
      'dotnet',
      [
        'publish',
        'src/Wardrobe.Api/Wardrobe.Api.csproj',
        '--configuration',
        'Release',
        '--output',
        publishDirectory,
      ],
      { cwd: repositoryRoot, stdio: 'inherit' },
    );
    if (publish.error) throw publish.error;
    if (publish.status !== 0) throw new Error(`dotnet publish failed with exit code ${publish.status}.`);

    const staticSource = path.join(publishDirectory, 'wwwroot');
    await packageStaticOutput(staticSource, outputRoot, process.env.WARDROBE_API_ORIGIN ?? '');
    process.stdout.write(`Vercel static output created at ${outputRoot}\n`);
  } finally {
    await rm(publishDirectory, { recursive: true, force: true });
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  build().catch((error) => {
    console.error(error.message);
    process.exitCode = 1;
  });
}
