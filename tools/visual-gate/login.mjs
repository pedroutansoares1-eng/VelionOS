// Cria storageState autenticado em /tmp/opencode/state.json
// Uso: node login.mjs
import { chromium } from 'playwright';
import fs from 'node:fs';

const BASE = 'http://127.0.0.1:5099';
const OUT = '/tmp/opencode/state.json';
const USER = process.env.AUDIT_USER || 'admin';
const PASS = process.env.AUDIT_PASS || 'Dev@Passw0rd!2026';

const browser = await chromium.launch();
try {
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const page = await ctx.newPage();

  await page.goto(`${BASE}/Account/Login`, { waitUntil: 'networkidle' });
  await page.fill('#Username', USER);
  await page.fill('#Password', PASS);
  await page.click('button[type=submit]');

  await page.waitForLoadState('networkidle');
  const url = page.url();
  console.log('URL após login:', url);

  fs.mkdirSync('/tmp/opencode', { recursive: true });
  await ctx.storageState({ path: OUT });
  console.log('storageState salvo em', OUT);

  // Verifica acesso ao portal
  await page.goto(`${BASE}/portal`, { waitUntil: 'networkidle' });
  console.log('/portal status final URL:', page.url());
  const h1 = await page.evaluate(() => document.querySelector('h1')?.textContent?.trim() || null);
  console.log('h1 em /portal:', h1);
} catch (e) {
  console.error('login erro:', e.message);
  process.exitCode = 1;
} finally {
  await browser.close();
}
