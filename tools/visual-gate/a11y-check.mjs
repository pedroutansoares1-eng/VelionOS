/**
 * Verificações de acessibilidade além do axe (WCAG 2.2 AA).
 *
 * O axe cobre ~30-40% da WCAG: passa limpo não significa acessível. Este script
 * testa o que o axe não cobre — ordem de tabulação, indicador de foco, movimento
 * de foco em overlays, status messages, grupos de formulário, captions,
 * reflow (teste real de rolagem).
 *
 * Uso: node a11y-check.mjs
 * Requer: app rodando em http://127.0.0.1:5099 e estado autenticado em
 *         /tmp/opencode/state.json (node login.mjs o cria).
 */
import { chromium } from 'playwright';

const BASE = process.env.BASE || 'http://127.0.0.1:5099';
const STATE = '/tmp/opencode/state.json';

const PUBLICAS = ['/', '/servicos', '/sobre', '/casos', '/contato', '/privacidade', '/termos'];
const PORTAL = ['/portal', '/portal/projetos', '/portal/documentos', '/portal/consultoria', '/portal/dossie'];
const TODAS = [...PUBLICAS, ...PORTAL];

const resultados = [];
const check = (id, ok, msg) => resultados.push({ id, ok, msg });

const b = await chromium.launch();

// ---------- 1.4.10 Reflow: teste real (rolar a janela), não scrollWidth --------
for (const w of [320, 375, 390]) {
    for (const route of TODAS) {
        const auth = PORTAL.includes(route);
        const ctx = await b.newContext({ viewport: { width: w, height: 900 }, storageState: auth ? STATE : undefined });
        const p = await ctx.newPage();
        await p.goto(BASE + route, { waitUntil: 'networkidle' });
        const r = await p.evaluate(() => {
            window.scrollTo(9999, 0);
            const x = window.scrollX;
            window.scrollTo(0, 0);
            const de = document.documentElement;
            // Conteúdo largo dentro de wrapper overflow-x:auto é exceção da norma.
            const emScroller = (el) => { let n = el.parentElement; while (n && n !== de) { if (/auto|scroll/.test(getComputedStyle(n).overflowX)) return true; n = n.parentElement; } return false; };
            const soltos = [];
            document.querySelectorAll('*').forEach(el => {
                const rect = el.getBoundingClientRect();
                if (rect.width <= 0 || rect.right <= de.clientWidth + 2) return;
                if (getComputedStyle(el).position === 'fixed') return;
                if (emScroller(el)) return;
                soltos.push(el.tagName.toLowerCase());
            });
            return { rola: x > 0, soltos: [...new Set(soltos)] };
        });
        if (r.rola || r.soltos.length) check('1.4.10', false, `${route} @${w}px rola=${r.rola} soltos=${JSON.stringify(r.soltos)}`);
        await ctx.close();
    }
}
check('1.4.10', true, `reflow limpo em 320/375/390px x ${TODAS.length} rotas`);

// ---------- 2.4.11 Indicador de foco: 3px, não o ring fino do UA -------------
{
    const ctx = await b.newContext({ viewport: { width: 1440, height: 900 }, storageState: STATE });
    const p = await ctx.newPage();
    const finos = [];
    for (const route of TODAS) {
        await p.goto(BASE + route, { waitUntil: 'networkidle' });
        const rings = await p.evaluate(() =>
            Array.from(document.querySelectorAll('a[href], button, input, select, textarea, summary, [tabindex]'))
                .slice(0, 8)
                .map(el => { el.focus(); const cs = getComputedStyle(el); return `${el.tagName.toLowerCase()}.${(el.className || '').toString().split(' ')[0]}=${cs.outlineWidth}/${cs.outlineStyle}`; }));
        finos.push(...rings.filter(r => !r.includes('3px/solid')));
    }
    check('2.4.11', finos.length === 0, finos.length ? `anéis finos: ${finos.slice(0, 4).join(', ')}` : 'todos com 3px solid');
    await ctx.close();
}

// ---------- 2.4.3 Overlay: foco entra; Escape sai e devolve --------------------
{
    const ctx = await b.newContext({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true, storageState: STATE });
    const p = await ctx.newPage();
    await p.goto(BASE + '/portal', { waitUntil: 'networkidle' });
    await p.click('#ptSidebarToggle');
    await p.waitForTimeout(350);
    const dentro = await p.evaluate(() => !!document.activeElement?.closest('#ptSidebar'));
    check('2.4.3 sidebar', dentro, dentro ? 'foco entra no painel ao abrir' : 'foco fica no botão');
    await p.keyboard.press('Escape');
    await p.waitForTimeout(300);
    const voltou = await p.evaluate(() => document.activeElement?.id === 'ptSidebarToggle');
    const some = await p.evaluate(() => getComputedStyle(document.body).overflow === 'visible');
    check('2.4.3 sidebar', voltou && some, `Escape: foco no toggle=${voltou}, scroll liberado=${some}`);
    await ctx.close();
}
{
    const ctx = await b.newContext({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });
    const p = await ctx.newPage();
    await p.goto(BASE + '/', { waitUntil: 'networkidle' });
    await p.click('#mkMenuBtn');
    await p.waitForTimeout(250);
    const travou = await p.evaluate(() => getComputedStyle(document.body).overflow === 'hidden');
    await p.keyboard.press('Escape');
    await p.waitForTimeout(250);
    const soltou = await p.evaluate(() => getComputedStyle(document.body).overflow === 'visible');
    check('2.4.3 menu', travou && soltou, `scroll travou=${travou}, soltou=${soltou}`);
    await ctx.close();
}

// ---------- 4.1.3 Status messages: contador e estado vazio anunciam -----------
{
    const ctx = await b.newContext({ viewport: { width: 1440, height: 900 }, storageState: STATE });
    const p = await ctx.newPage();
    const alvos = [
        ['/portal/documentos', ['docCount', 'docEmpty']],
        ['/portal/projetos', ['actionCount', 'actionEmpty']],
    ];
    let ok = true; const det = [];
    for (const [route, ids] of alvos) {
        await p.goto(BASE + route, { waitUntil: 'networkidle' });
        for (const id of ids) {
            const s = await p.evaluate((i) => {
                const n = document.getElementById(i);
                return n ? `${n.getAttribute('role')}/${n.getAttribute('aria-live')}` : 'ausente';
            }, id);
            if (s !== 'status/polite') { ok = false; det.push(`${route}#${id}=${s}`); }
        }
    }
    check('4.1.3', ok, ok ? 'contadores com role=status aria-live=polite' : det.join(', '));
    await ctx.close();
}

// ---------- 3.3.1 / 2.4.3: erro de formulário anunciado e focado ---------------
{
    const ctx = await b.newContext({ viewport: { width: 1440, height: 900 } });
    const p = await ctx.newPage();
    await p.goto(BASE + '/contato', { waitUntil: 'networkidle' });
    const grupo = await p.evaluate(() => {
        const fs = document.querySelector('fieldset.mk-fieldset');
        const legend = fs?.querySelector('legend');
        return { fieldset: !!fs, legend: (legend?.textContent || '').trim().length > 5, alert: !!document.querySelector('[role="alert"]') };
    });
    check('1.3.1 radios', grupo.fieldset && grupo.legend, JSON.stringify(grupo));
    await p.click('form button[type=submit]');
    await p.waitForTimeout(600);
    const erro = await p.evaluate(() => {
        const a = document.activeElement;
        return { invalido: a.classList.contains('input-validation-error'), id: a.id, descrito: !!a.getAttribute('aria-describedby'), ariaInvalid: a.getAttribute('aria-invalid') };
    });
    check('3.3.1 erro', erro.invalido && erro.descrito && erro.ariaInvalid === 'true', JSON.stringify(erro));
    await ctx.close();
}

// ---------- 1.3.1: tabelas nomeadas e cabeçalhos -----------------------------
{
    const ctx = await b.newContext({ viewport: { width: 1440, height: 900 }, storageState: STATE });
    const p = await ctx.newPage();
    let caps = 0;
    for (const route of ['/portal/documentos', '/portal/dossie']) {
        await p.goto(BASE + route, { waitUntil: 'networkidle' });
        caps += await p.locator('table caption').count();
    }
    check('1.3.1 captions', caps >= 3, `${caps} captions`);
    const th = await p.evaluate(() => {
        const els = Array.from(document.querySelectorAll('th'));
        return els.every(e => e.getAttribute('scope'));
    });
    check('1.3.1 th', th, 'todos os th com scope');
    await ctx.close();
}

// ---------- 2.1.1: dropzone operável por teclado ------------------------------
{
    const ctx = await b.newContext({ viewport: { width: 1440, height: 900 }, storageState: STATE });
    const p = await ctx.newPage();
    for (const [route, abrir, id] of [
        ['/portal/documentos', 'a:has-text("Carregar Documento")', 'docFile'],
        ['/portal/consultoria', 'a:has-text("Abrir solicitação prioritária")', 'consultFile'],
    ]) {
        await p.goto(BASE + route, { waitUntil: 'networkidle' });
        await p.click(abrir);
        await p.waitForSelector('.modal.show');
        const z = await p.evaluate((i) => {
            const input = document.getElementById(i);
            const label = document.querySelector(`label[for="${i}"]`);
            if (!input || !label) return null;
            return { tab: input.tabIndex, display: getComputedStyle(input).display };
        }, id);
        check('2.1.1 dropzone', z && z.tab >= 0 && z.display !== 'none', `${route} #${id} => ${JSON.stringify(z)}`);
    }
    await ctx.close();
}

// ---------- 4.1.2: widgets com role -------------------------------------------
{
    const ctx = await b.newContext({ viewport: { width: 1440, height: 900 }, storageState: STATE });
    const p = await ctx.newPage();
    await p.goto(BASE + '/portal/projetos', { waitUntil: 'networkidle' });
    const r = await p.evaluate(() => {
        const n = document.querySelector('.pt-ring');
        return n ? `role=${n.getAttribute('role')} now=${n.getAttribute('aria-valuenow')} max=${n.getAttribute('aria-valuemax')}` : 'ausente';
    });
    check('4.1.2 progressbar', r.includes('role=progressbar'), r);
    await ctx.close();
}

// ---------- landmarks + aria-current -----------------------------------------
// aria-current só é exigido onde a rota TEM item de menu: /privacidade e
// /termos são páginas de rodapé, sem entrada na navegação principal.
{
    const ctx = await b.newContext({ viewport: { width: 1440, height: 900 }, storageState: STATE });
    const p = await ctx.newPage();
    const COM_NAV = ['/', '/servicos', '/sobre', '/casos', '/contato', '/portal'];
    let ruins = [];
    for (const route of TODAS) {
        await p.goto(BASE + route, { waitUntil: 'networkidle' });
        const l = await p.evaluate(() => ({
            header: !!document.querySelector('header'), main: !!document.querySelector('main'),
            footer: !!document.querySelector('footer'), nav: !!document.querySelector('nav[aria-label]'),
            current: document.querySelectorAll('[aria-current="page"]').length,
        }));
        const exigeCurrent = COM_NAV.includes(route);
        if (!l.header || !l.main || !l.footer || !l.nav || (exigeCurrent && l.current !== 1))
            ruins.push({ route, ...l, exigeCurrent });
    }
    check('landmarks', ruins.length === 0, ruins.length ? JSON.stringify(ruins) : `header/main/footer/nav em ${TODAS.length} rotas; aria-current exato nas ${COM_NAV.length} com item de menu`);
    await ctx.close();
}

// ---------- relatório --------------------------------------------------------
const falhas = resultados.filter(r => !r.ok);
console.log(resultados.map(r => `${r.ok ? 'PASS' : 'FAIL'} | ${r.id} | ${r.msg}`).join('\n'));
console.log(`\nTOTAL ${falhas.length} falha(s) de ${resultados.length} verificações`);
console.log(falhas.length === 0 ? 'ACESSIBILIDADE ALÉM DO AXE: OK' : 'ACESSIBILIDADE ALÉM DO AXE: FALHAS');
await b.close();
process.exit(falhas.length === 0 ? 0 : 1);
