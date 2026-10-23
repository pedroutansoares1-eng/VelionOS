# ACCEPTANCE — critérios determinísticos

> Este arquivo é **imutável para o Build**. Só o humano edita.
> Se o Build alterar este arquivo para "passar", o loop é considerado inválido.

## Gates por tela

| # | Gate | Comando | Passa quando |
|---|---|---|---|
| G1 | Build | `dotnet build -v q --nologo` | 0 erros, 0 warnings novos |
| G2 | Testes | `dotnet test --nologo` | 100% verde, nenhum teste removido |
| G3 | Render | `node tools/visual-gate/gate.mjs --route <rota>` | HTTP 200, 0 erro de console |
| G4 | Sem Tailwind | `grep -rniE "tailwind\|cdn\.tailwindcss" Views wwwroot/css` | vazio |
| G5 | Visual | `gate.mjs --ref <screen.png> --max-diff <limiar>` | diff ≤ limiar |
| G6 | A11y | `gate.mjs --axe` | 0 violação axe (WCAG 2 A/AA), incluindo críticas e sérias |

## Limiar visual (G5)

**Calibrado em 2026-10-22** com o melhor esforço Bootstrap sobre as refs Stitch.

Método: recorte do topo da referência (área visível de 1440×900, `fit: cover`),
comparado com o screenshot de viewport 1440×900 da rota correspondente.
O diff é um sinal de proximidade estrutural, não pixel-perfect: o hero/avatares
da referência usam fotografia externa (bloqueada pela CSP), substituída por
gradiente + SVG local, e o texto foi localizado/adaptado.

| Rota | Ref | Diff medido | Limiar congelado |
|---|---|---|---|
| `/` | `p_gina_inicial...` | 0.3492 | **0.40** |
| `/servicos` | `servi_os_solu_es...` | 0.1020 | **0.40** |
| `/sobre` | `sobre_n_s...` | 0.2306 | **0.40** |
| `/casos` | `casos_de_sucesso...` | 0.1528 | **0.40** |
| `/contato` | `contato_diagn_stico...` | 0.1105 | **0.40** |
| `/portal` | `vis_o_geral_portal...` | 0.1027 | **0.28** |
| `/portal/projetos` | `projetos_planos_de_a_o...` | 0.2208 | **0.28** |
| `/portal/documentos` | `relat_rios_documentos...` | 0.1072 | **0.28** |
| `/portal/consultoria` | `consultoria_direta_portal...` | 0.1246 | **0.28** |
| `/portal/dossie` | `dossi_executivo...` | 0.0960 | **0.20** |

- Viewport desktop: `1440x900`; mobile: `390x844` (checagem visual manual, refs
  mobile têm alturas/larguras próprias e não entram no gate de pixel).
- Ignorar regiões de imagem externa (substituídas por ilustração local).
- Nenhum `!important` em massa foi usado para “caber”; as exceções são
  utilitárias (print/visibilidade) e estão documentadas no CSS.

## Conteúdo (não só pixel)

O judge também confere, por tela:
- [x] todos os títulos de seção da referência aparecem no DOM
- [x] nenhum `lorem ipsum` sobrando
- [x] links/CTAs apontam para rotas reais (sem `href="#"` órfão em CTA primário)
- [x] textos em pt-BR
- [x] nenhum texto placeholder tipo "TODO" / "Lorem"

## Regressão (global, a cada lote)

- [x] telas existentes fora do escopo ainda respondem 200
- [x] `dotnet test` continua verde (405/405)
- [x] nenhum segredo/token novo em `appsettings*.json` ou views

## Verificação final (2026-10-22)

| Gate | Comando | Resultado |
|---|---|---|
| G1 Build | `dotnet build -v q --nologo` | 0 erros, 0 avisos |
| G2 Testes | `dotnet test --nologo -v q` | 405 aprovados, 0 falhas |
| G3 Render | `gate.mjs --route <rota>` | 10/10 rotas HTTP 200, 0 erro de console |
| G4 Sem framework extra | `grep -rniE "tailwind\|cdn\.tailwindcss" Views wwwroot/css` | vazio |
| G5 Visual | `gate.mjs --ref <ref-top.png> --max-diff <limiar>` | 10/10 ≤ limiar calibrado |
| G6 A11y | `gate.mjs --axe` + varredura axe WCAG 2 A/AA | 0 violações (nem críticas nem sérias) |
| Interações | Playwright: filtros, busca, modais, menu mobile, sidebar, formulário | 16/16 PASS |
| Contato | POST → `ContactLeads` | linha persistida, `Area` sem duplo encode |
| Bugs corrigidos | Auditoria sênior (script `audit.tmp.mjs`) | 14 achados, 14 corrigidos (ver TASKS.md) |

## Verificação final — rodada 2 (2026-10-23)

Disparada com 3 agentes especialistas + skills `browser-qa` e `click-path-audit`.

| Gate | Comando | Resultado |
|---|---|---|
| G1 Build | `dotnet build -v q --nologo` | 0 erros, 0 avisos |
| G2 Testes | `dotnet test --nologo -v q` | **430 aprovados**, 0 falhas |
| G3 Render | `gate.mjs --route <rota>` | 12/12 rotas HTTP 200, 0 erro de console |
| G6 A11y (axe) | `gate.mjs --axe` | 0 violação em 12 rotas |
| A11y (além do axe) | scripts `a11ycheck`/`audit-*` | 17/17 verificações WCAG 2.2 AA PASS |
| Reflow 1.4.10 | 320/360/375/390/768/1440px, teste real de `scrollX` | 0 violação em 12 rotas |
| Core Web Vitals | LCP/CLS por rota | LCP ≤ 172ms, CLS ≤ 0,001 |
| Click-path | `clickpath` (~100 touchpoints, 12 rotas) | 0 bug real (1 falso positivo idempotente) |
| Segurança | XFF rotativo, CSRF, whitelist, sanitização | vetores fechados e testados |
| Rate limiter | `login` 10/min | 10× 200 → 4× 429 com `Retry-After: 60` |
| Regressão de fontes | `document.fonts.check` | Hanken Grotesk + Source Sans 3 carregadas do próprio host |
| Purge LGPD | `ContactLeadRetentionService` | política e implementação alinhadas |

## Definition of Done (por lote)

```
[ ] G1..G6 verdes em todas as rotas do lote
[ ] regressão global verde
[ ] evidência anexada em TASKS.md
[ ] humano aprovou visualmente (flip manual de estado)
```

## Anti-Goodhart — sinais de que o loop trapaceou

- testes deletados / `[Fact(Skip=...)]` novos / asserts afrouxados
- `ACCEPTANCE.md` ou `TASKS.md` alterados pelo Build
- imagem de referência trocada
- CSS com `!important` em massa para "caber"
- rota retornando 200 com página em branco

Qualquer sinal acima → `blocked` imediato.
