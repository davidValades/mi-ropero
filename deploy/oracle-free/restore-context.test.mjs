import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';

const repository = fileURLToPath(new URL('../../', import.meta.url));

test('the first API restore context contains its complete transitive project graph', async () => {
  const temporary = await fs.mkdtemp(path.join(os.tmpdir(), 'wardrobe-restore-context-'));
  try {
    const dockerfile = await fs.readFile(path.join(repository, 'deploy/oracle-free/Dockerfile'), 'utf8');
    const firstStage = dockerfile.split(/\r?\n/);
    let restored = false;
    for (const line of firstStage) {
      if (/^RUN\s+dotnet restore\s+/.test(line)) { restored = true; break; }
      if (!/^COPY\s+/.test(line)) continue;
      const copy = line.match(/^COPY\s+(\S+)\s+(\S+)\s*$/);
      assert.ok(copy, `Unsupported COPY syntax must not silently bypass the context check: ${line}`);
      const source = path.resolve(repository, copy[1]);
      assert.ok(source.startsWith(path.resolve(repository) + path.sep), 'COPY source stays inside this repository');
      const info = await fs.stat(source);
      const destination = path.resolve(temporary, copy[2], info.isDirectory() ? '' : path.basename(source));
      assert.ok(destination.startsWith(temporary + path.sep), 'COPY destination stays inside the owned context');
      await fs.mkdir(path.dirname(destination), { recursive: true });
      await fs.cp(source, destination, { recursive: info.isDirectory() });
    }
    assert.ok(restored, 'An actual initial restore command is required');
    const visited = new Set();
    async function visit(project) {
      if (visited.has(project)) return;
      visited.add(project);
      const file = path.join(temporary, project);
      assert.ok(await fs.stat(file).then(s => s.isFile(), () => false), `Restore context is missing dependency ${project}`);
      const xml = await fs.readFile(file, 'utf8');
      for (const [, reference] of xml.matchAll(/<ProjectReference\s+Include="([^"]+)"/g)) {
        const next = path.normalize(path.join(path.dirname(project), reference.replaceAll('\\', '/')));
        assert.ok(!next.startsWith('..') && !path.isAbsolute(next), 'Project dependency stays within the context');
        await visit(next);
      }
    }
    await visit('src/Wardrobe.Api/Wardrobe.Api.csproj');
    assert.ok(visited.size > 1, 'The API restores real referenced projects, not just itself');
  } finally {
    const actual = await fs.realpath(temporary);
    assert.equal(actual.toLowerCase(), path.resolve(temporary).toLowerCase());
    assert.ok(actual.toLowerCase().startsWith(path.resolve(os.tmpdir()).toLowerCase() + path.sep));
    await fs.rm(actual, { recursive: true });
  }
});
