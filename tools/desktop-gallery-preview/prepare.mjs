import { DatabaseSync } from 'node:sqlite';
import { createRequire } from 'node:module';
import { mkdir, readFile, writeFile, stat } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const [dataRoot, outputRoot, packageRoot] = process.argv.slice(2);
if (!dataRoot || !outputRoot || !packageRoot) throw new Error('Uso: prepare.mjs <dataRoot> <outputRoot> <nodeModules>');
const require = createRequire(import.meta.url);
const sharp = require(require.resolve('sharp', { paths: [packageRoot] }));
const sourceRoot = path.dirname(fileURLToPath(import.meta.url));
const photosRoot = path.resolve(dataRoot, 'photos');
const db = new DatabaseSync(path.join(dataRoot, 'wardrobe.db'), { readOnly: true });
const rows = db.prepare(`SELECT i.id, i.category, i.brand, i.size, i.colors, i.price,
  i.materials, i.season, i.condition, i.availability, p.relative_path
  FROM clothing_items i JOIN clothing_photos p ON p.item_id=i.id
  WHERE i.deleted_at IS NULL AND i.availability <> 3 AND p.role=0 ORDER BY i.id, p.relative_path`).all();
const seen = new Set();
const items = [];
await mkdir(path.join(outputRoot, 'photos'), { recursive: true });
for (const row of rows) {
  if (seen.has(row.id)) continue;
  const original = path.resolve(photosRoot, row.relative_path);
  if (!original.startsWith(photosRoot + path.sep)) continue;
  const studio = path.join(path.dirname(original), 'studio', path.basename(original));
  try { await stat(studio); } catch { continue; }
  const destination = path.join(outputRoot, 'photos', `${row.id}.webp`);
  await sharp(studio).rotate().resize({ width: 480, height: 600, fit: 'inside', withoutEnlargement: true }).webp({ quality: 83 }).toFile(destination);
  seen.add(row.id);
  const { relative_path, ...metadata } = row;
  items.push({ ...metadata, image: `photos/${row.id}.webp` });
}
db.close();
for (const file of ['index.html', 'preview.css', 'preview.js']) {
  await writeFile(path.join(outputRoot, file), await readFile(path.join(sourceRoot, file)));
}
await writeFile(path.join(outputRoot, 'catalog.json'), JSON.stringify(items));
await writeFile(path.join(outputRoot, 'catalog.js'), 'window.previewCatalog=' + JSON.stringify(items) + ';');
console.log(JSON.stringify({ items: items.length, output: path.resolve(outputRoot), source: 'existing studio fronts; read-only database' }));
