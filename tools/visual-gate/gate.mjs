#!/usr/bin/env node
/**
 * Visual gate — G3 (render), G5 (diff visual) e G6 (axe) do loop.
 *
 * Pré-requisito: o app rodando (ex.: `dotnet run`) e deps instaladas:
 *   cd tools/visual-gate && npm install
 *
 * Uso:
 *   node gate.mjs --route / --ref ../../refs/home/screen.png --viewport 1440x900
 *   node gate.mjs --route /portal --axe --storage-state ../../.auth/state.json
 *
 * Saída: exit 0 = passou, 1 = falhou, 2 = erro de execução.
 */
import { chromium } from 'playwright';
import pixelmatch from 'pixelmatch';
import { PNG } from 'pngjs';
import fs from 'node:fs';
import path from 'node:path';

function arg(name, def = undefined) {
  const i = process.argv.indexOf(`--${name}`);
  if (i === -1) return def;
  const next = process.argv[i + 1];
  return next && !next.startsWith('--') ? next : true;
}
const has = (n) => process.argv.includes(`--${n}`);

const base = arg('base', 'http://localhost:5000');
const route = arg('route');
const vp = String(arg('viewport', '1440x900')).split('x').map(Number);
const ref = arg('ref');
const maxDiff = Number(arg('max-diff', '0.10'));
const out = arg('out', null);
const storageState = arg('storage-state', null);
const fullPage = has('full-page');
const axe = has('axe');
const json = has('json');

if (!route) {
  console.error('gate: --route é obrigatório');
  process.exit(2);
}
if (!Number.isFinite(vp[0]) || !Number.isFinite(vp[1])) {
  console.error('gate: --viewport inválido (use 1440x900)');
  process.exit(2);
}

const result = {
  route, viewport: `${vp[0]}x${vp[1]}`,
  status: null, consoleErrors: [], diff: null, axeCritical: null, pass: false,
};

const browser = await chromium.launch();
try {
  const ctx = await browser.newContext({
    viewport: { width: vp[0], height: vp[1] },
    // O app usa CSP estrita (script-src com nonce). O axe-core é injetado como
    // script inline pelo harness; sem bypass o navegador de auditoria recusaria
    // a injeção. Isso vale só para este contexto de teste, não para o app.
    bypassCSP: true,
    ...(storageState ? { storageState } : {}),
  });
  const page = await ctx.newPage();

  page.on('console', (m) => {
    if (m.type() === 'error') result.consoleErrors.push(m.text());
  });
  page.on('pageerror', (e) => result.consoleErrors.push(String(e)));

  const url = new URL(route, base).toString();
  const resp = await page.goto(url, { waitUntil: 'networkidle', timeout: 30000 });
  result.status = resp ? resp.status() : null;
  await page.waitForTimeout(400);

  const shotPath = out || path.join('tools/visual-gate/out', `${route.replace(/\W+/g, '_') || 'root'}_${vp[0]}x${vp[1]}.png`);
  fs.mkdirSync(path.dirname(shotPath), { recursive: true });
  const buf = await page.screenshot({ fullPage });
  fs.writeFileSync(shotPath, buf);
  result.screenshot = shotPath;

  // G5 — diff visual
  if (ref) {
    const refPath = Array.isArray(ref) ? ref[0] : ref;
    if (!fs.existsSync(refPath)) throw new Error(`referência não encontrada: ${refPath}`);
    const a = PNG.sync.read(fs.readFileSync(refPath));
    const b = PNG.sync.read(buf);
    let A = a, B = b;
    if (a.width !== b.width || a.height !== b.height) {
      const sharp = (await import('sharp')).default;
      const r = await sharp(refPath).resize(b.width, b.height, { fit: 'fill' }).png().toBuffer();
      A = PNG.sync.read(r);
    }
    const { width, height } = B;
    const diffPng = new PNG({ width, height });
    const mismatched = pixelmatch(A.data, B.data, diffPng.data, width, height, { threshold: 0.1 });
    result.diff = Number((mismatched / (width * height)).toFixed(4));
    const diffOut = shotPath.replace(/\.png$/, '_diff.png');
    fs.writeFileSync(diffOut, PNG.sync.write(diffPng));
    result.diffImage = diffOut;
  }

  // G6 — a11y
  if (axe) {
    const axePath = path.join(process.cwd(), 'node_modules', 'axe-core', 'axe.min.js');
    if (!fs.existsSync(axePath)) throw new Error('axe-core não instalado (npm install)');
    await page.addScriptTag({ content: fs.readFileSync(axePath, 'utf8') });
    const res = await page.evaluate(async () => await window.axe.run(document, {
      runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21aa'] },
    }));
    const critical = res.violations.filter((v) => v.impact === 'critical');
    result.axeCritical = critical.length;
    result.axeViolations = res.violations.map((v) => ({ id: v.id, impact: v.impact, nodes: v.nodes.length }));
  }

  // veredito
  const gates = {
    http200: result.status === 200,
    noConsoleErrors: result.consoleErrors.length === 0,
    visual: ref ? result.diff !== null && result.diff <= maxDiff : true,
    a11y: axe ? result.axeCritical === 0 : true,
  };
  result.gates = gates;
  result.pass = Object.values(gates).every(Boolean);

  if (json) console.log(JSON.stringify(result, null, 2));
  else {
    console.log(`route ${route} @ ${result.viewport}`);
    console.log(`  HTTP          ${result.status}`);
    console.log(`  console errs  ${result.consoleErrors.length}`);
    if (ref) console.log(`  diff          ${result.diff} (max ${maxDiff})`);
    if (axe) console.log(`  axe critical  ${result.axeCritical}`);
    console.log(`  => ${result.pass ? 'PASS' : 'FAIL'}`);
    if (result.consoleErrors.length) result.consoleErrors.slice(0, 5).forEach((e) => console.log(`     ! ${e.slice(0, 160)}`));
  }
} catch (e) {
  console.error('gate: erro —', e.message);
  result.error = e.message;
  if (json) console.log(JSON.stringify(result, null, 2));
  process.exitCode = 2;
} finally {
  await browser.close();
}
process.exit(process.exitCode ?? (result.pass ? 0 : 1));
