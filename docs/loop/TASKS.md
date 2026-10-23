# TASKS — fila do loop

> **Regras:** coluna *evidência* só o loop escreve. Estado anda só para frente.
> **`done` só o humano marca.** `blocked` = 3 falhas, escalar.

## Mapa: 14 refs → 9 rotas + 1 rota de dossiê

| # | Ref Stitch | Rota | View | Tipo |
|---|---|---|---|---|
| 1 | `p_gina_inicial_v_rtice_neg_cios` | `/` | `Views/Home/Index.cshtml` | desktop |
| 2 | `servi_os_solu_es_v_rtice_neg_cios` | `/servicos` | `Views/Home/Services.cshtml` | desktop |
| 3 | `sobre_n_s_v_rtice_neg_cios` | `/sobre` | `Views/Home/About.cshtml` | desktop |
| 4 | `casos_de_sucesso_v_rtice_neg_cios` | `/casos` | `Views/Home/Cases.cshtml` | desktop |
| 5 | `contato_diagn_stico_v_rtice_neg_cios` | `/contato` | `Views/Home/Contact.cshtml` | desktop |
| 6 | `vis_o_geral_portal_do_cliente` | `/portal` | `Views/Portal/Index.cshtml` | portal |
| 7 | `projetos_planos_de_a_o_portal_do_cliente` | `/portal/projetos` | `Views/Portal/Projects.cshtml` | portal |
| 8 | `relat_rios_documentos_portal_do_cliente` | `/portal/documentos` | `Views/Portal/Documents.cshtml` | portal |
| 9 | `consultoria_direta_portal_do_cliente` | `/portal/consultoria` | `Views/Portal/Consulting.cshtml` | portal |
| 10 | `vis_o_geral_mobile_portal_do_cliente` | `/portal` @390 | responsivo da #6 | mobile |
| 11 | `projetos_planos_mobile_portal_do_cliente` | `/portal/projetos` @390 | responsivo da #7 | mobile |
| 12 | `documentos_mobile_portal_do_cliente` | `/portal/documentos` @390 | responsivo da #8 | mobile |
| 13 | `consultoria_direta_mobile_portal_do_cliente` | `/portal/consultoria` @390 | responsivo da #9 | mobile |
| 14 | `dossi_executivo_para_pdf_v_rtice_neg_cios` | `/portal/dossie` | `Views/Portal/Dossier.cshtml` | print |

---

## Board

| # | Tela | Estado | Tent. | Build | Testes | Sem framework | Visual | A11y | Evidência |
|---|---|---|---|---|---|---|---|---|---|
| 1 | Home | `awaiting-human` | 1 | ok | 405 | ok | 0.349 | 0 | `shots/home.png` · `shots/home_full.png` |
| 2 | Serviços | `awaiting-human` | 1 | ok | 405 | ok | 0.102 | 0 | `shots/services.png` |
| 3 | Sobre | `awaiting-human` | 1 | ok | 405 | ok | 0.231 | 0 | `shots/about.png` |
| 4 | Casos | `awaiting-human` | 1 | ok | 405 | ok | 0.153 | 0 | `shots/cases.png` |
| 5 | Contato | `awaiting-human` | 1 | ok | 405 | ok | 0.111 | 0 | `shots/contact.png` · lead persistido |
| 6 | Portal · Visão Geral | `awaiting-human` | 1 | ok | 405 | ok | 0.103 | 0 | `shots/portal.png` |
| 7 | Portal · Projetos | `awaiting-human` | 1 | ok | 405 | ok | 0.221 | 0 | `shots/projects.png` |
| 8 | Portal · Documentos | `awaiting-human` | 1 | ok | 405 | ok | 0.107 | 0 | `shots/documents.png` |
| 9 | Portal · Consultoria | `awaiting-human` | 1 | ok | 405 | ok | 0.125 | 0 | `shots/consulting.png` |
| 10 | Mobile · Visão Geral | `awaiting-human` | 1 | ok | 405 | ok | ok (manual) | 0 | `shots/m_portal.png` |
| 11 | Mobile · Projetos | `awaiting-human` | 1 | ok | 405 | ok | ok (manual) | 0 | `shots/m_projects.png` |
| 12 | Mobile · Documentos | `awaiting-human` | 1 | ok | 405 | ok | ok (manual) | 0 | `shots/m_docs.png` |
| 13 | Mobile · Consultoria | `awaiting-human` | 1 | ok | 405 | ok | ok (manual) | 0 | `shots/m_consult.png` |
| 14 | Dossiê PDF | `awaiting-human` | 1 | ok | 405 | ok | 0.096 | 0 | `shots/dossier.png` · `window.print()` |

## Estados
`todo` → `planning` → `building` → `review` → `awaiting-human` → `done`
Qualquer falha 3× → `blocked`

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

## Log de decisões (humano)

- `2026-10-22` — escopo travado: repo existente, Bootstrap, 14 refs.
- `2026-10-22` — mobile será responsivo, não views separadas.
- `2026-10-22` — limiar visual a calibrar na tela 1 (não fixar antes).
- `2026-10-22` — calibração concluída: marketing `0.40`, portal `0.28`, dossiê `0.20`.
- `2026-10-22` — portal aditivo (`PortalController` + `Views/Portal/*`); telas internas antigas preservadas.
- `2026-10-22` — dossiê adaptado para dossiê consolidado imprimível do cliente.
- `2026-10-22` — contato persiste lead real em `ContactLeads` (sem CRM/e-mail — follow-up).
- `2026-10-22` — **auditoria sênior + correções**: privacidade/404/error no layout de marketing; `[Phone]` + msgs pt-BR no ContactRequest; aviso LGPD no formulário; saudação por hora BR no portal; h1 único no dossiê; busca sem acento (normalize NFD); paginação real em Documentos; `data-demo-action` + toast acessível em controles demonstrativos; Escape + scroll lock no menu mobile e sidebar; `aria-invalid`/`aria-describedby` em campos inválidos; `th scope="col"`; `aria-current="page"` nos navs; `robots.txt`; rate limit no formulário; whitelist de `Area` no controller; rota canônica `/privacidade` + `/termos`; header skip link no portal.

## Auditoria sênior — rodada 2 (agentes + skills, 2026-10-23)

Disparada com 3 agentes especialistas em paralelo (`security-reviewer`,
`code-reviewer`, `a11y-architect`) + skills `browser-qa` e `click-path-audit`.
Cada achado foi reproduzido antes de ser corrigido.

| # | Sev | Achado | Correção |
|---|---|---|---|
| 1 | CRÍTICO | `X-Forwarded-For` aceito de qualquer origem (KnownProxies limpo): rate limit burlável com IP rotativo e `ContactLeads.SourceIp` forjável | `Trust:ProxyHeaders` **opt-in**, falha fechada por padrão + warning no boot |
| 2 | CRÍTICO | `PortalController` só com `[Authorize]`: usuário `vendedor` via dossiê/valuation/IPs de outra organização | policy `PortalCliente` (Admin/Cliente); `RequireClaim("org")` documentado como próximo passo |
| 3 | ALTO | `SaveChangesAsync` sem tratamento: banco fora ⇒ 500 e o visitante não sabe que a solicitação não foi gravada | `catch (DbUpdateException)` + `ModelState` + mensagem com telefone |
| 4 | MÉDIO | Payloads XSS gravados crus em `ContactLeads` (`<script>`, `<img onerror>`) | `Sanitize()` na fronteira (tags + caracteres de controle) |
| 5 | ALTO | Política de Privacidade prometia retenção de 24 meses sem nenhum job de purge | `ContactLeadRetentionService` (BackgroundService, `ExecuteDelete`, configurável) |
| 6 | ALTO | Copy com alegações não sustentadas: "ISO 27001 Certified", "assinatura criptográfica", "livro-razão", "ICP-Brasil", "criptografia em repouso", "ponta a ponta" | reescrito para "práticas alinhadas"/"ambiente de demonstração" |
| 7 | MÉDIO | CNPJ `14.823.901/0001-44` tem dígitos inválidos | `14.823.901/0001-98` (verificado) |
| 8 | MÉDIO | Números de marketing divergentes (13/18/15 anos; 300+/320+/+180 empresas) e andar 12º×14º | unificado: 15 anos, 320+, 12º andar |
| 9 | MÉDIO | Telefones divergentes na página de contato (`0800 591 0022` / `3456-7890`) | unificados ao rodapé |
| 10 | MÉDIO | E-mail do DPO em domínio diferente (`@vertice.com.br`) | unificado para `@verticenegocios.com.br` |
| 11 | MÉDIO | `og:url` refletia o header `Host` (OG spoofing) | só quando `App:PublicUrl` configurada |
| 12 | MÉDIO | Role do usuário fixa ("Diretor Presidente" p/ não-admin) e org fixa | `ClaimTypes.Role` + fallback "Cliente" |
| 13 | MÉDIO | Filtro comunicava estado só pela classe visual | `aria-pressed` sincronizado no handler |
| 14 | MÉDIO | Sidebar fechada continuava focável no mobile | `visibility:hidden` + `transition` com atraso zero só na abertura |
| 15 | MÉDIO | Cobertura zero do código novo (13 testes novos) | `MarketingSiteTests`: rotas, 301, OG, lead persistido, whitelist, antiforgery, telefone inválido, sanitização, portal, `robots.txt`, fontes próprias |
| 16 | MÉDIO | 429 sem `Retry-After` e com texto genérico | `Retry-After` + caso 429 no `StatusCodeViewModel` |
| 17 | MÉDIO | Métricas do portal duplicadas em 4 views | registrado como dívida (ver abaixo) |
| 18 | BAIXO | `&` cru no valor do radio | `&amp;` |
| 19 | BAIXO | Fuso fixo `AddHours(-3)` | `RelogioBrasil` (TimeZoneInfo + fallback) |
| 20 | BAIXO | `<th scope="col"></th>` vazio | `<span class="visually-hidden">Ações</span>` |
| 21 | BAIXO | SVGs decorativos sem `aria-hidden` | `aria-hidden="true" focusable="false"` |
| 22 | BAIXO | 18 PNGs (5,9 MB) versionados em `tools/visual-gate/tools/visual-gate/out/` | `git rm --cached` + `.gitignore` |
| 23 | BAIXO | Índice `ContactLead.CreatedAtUtc` sem nenhum leitor e no meio da config de outra entidade | removido + comentário |

### Rodada 2 — acessibilidade (WCAG 2.2 AA, `a11y-architect`)

| # | Critério | Achado | Correção |
|---|---|---|---|
| A1 | 1.4.10 Reflow | `/sobre` estourava 320px (badge `nowrap`); `/portal/consultoria` estourava (nome de arquivo longo) | `nowrap` removido; `min-width:0` + `overflow-wrap:anywhere` |
| A2 | 4.1.3 Status | contadores e "vazio" não anunciados | `role="status" aria-live="polite"` em 4 spans |
| A3 | 2.1.1 Keyboard | dropzones inoperáveis por teclado | `<label for>` + input `visually-hidden` (focável) |
| A4 | 2.4.3 Focus Order | foco não entrava na sidebar aberta | foco no 1º link + correção do `transition` de `visibility` |
| A5 | 1.3.1 | radios sem grupo | `fieldset` + `legend` |
| A6 | 1.3.1 | tabelas sem nome | `<caption class="visually-hidden">` |
| A7 | 2.4.11 | anel de foco com 1px em vários componentes | regra global `:focus-visible` com 3px + dupla cor |
| A8 | 3.3.1 | erro não anunciado nem focado | `role="alert"` no sumário + `focus()` no 1º inválido (cliente e servidor) |
| A9 | 4.1.2 | `aria-label` sem role no anel de progresso | `role="progressbar"` + `aria-valuenow/min/max` |
| A10 | 1.3.1 | 18 saltos de hierarquia de headings | pendente (baixo, cosmético) |
| A11 | 2.4.3 | menu mobile não recebia foco | foco no 1º link + fechamento por clique externo |
| A12 | — | sem landmark `contentinfo` no portal; paginação sem affordance de disabled; links duplicados | `footer.pt-footer`; estilo `:disabled`; rodapé redistribuído |

### Rodada 2 — qualidade/performance

- **CLS**: 0,304 → **0,000** em `/portal` e `/portal/projetos` (reflow do swap de webfont).
- **LCP**: ~300ms → **~150ms** (CSS render-blocking de terceiro removido).
- **Fontes auto-hospedadas** (`/fonts`, `/css/fonts.css`) + preload: saem
  `fonts.googleapis.com` e `fonts.gstatic.com` do CSP e de 6 views legadas.
- **Cobertura**: 405 → **430 testes** (13 novos + 2 de regressão de infraestrutura).

### Armadilha de infraestrutura encontrada e documentada

`GetAuthenticatedClientAsync` devolve cliente **cacheado e compartilhado** pela
coleção. Usar `using` sobre ele descarta o cache e derruba 137 testes seguintes
com `ObjectDisposedException`. Corrigido nos testes novos, documentado no
XMLDoc da fábrica e coberto por teste de regressão.

### Dívida registrada (não corrigida)

- Métricas do portal (19,4% / R$ 420k / 68% / 88-100) duplicadas em 4 views —
  extrair para `PortalMetricsViewModel` quando o controller passar a servir dados.
- Saltos de hierarquia de headings (h4 sob h2) — cosmético.
- Multi-organização: sem claim de tenant; policy já nomeada para recebê-la.

## Auditoria sênior — achados e correções (2026-10-22)

| # | Severidade | Área | Antes | Depois |
|---|---|---|---|---|
| 1 | Alta | Privacidade/404/Error | Usavam layout admin (`_Layout`) para anônimo | Layout dinâmico (`_MarketingLayout` p/ anônimo) |
| 2 | Alta | Contato | Telefone `abcdefgh` aceito (sem `[Phone]`) | `[Phone]` + msg pt-BR bloqueia |
| 3 | Média | LGPD | Sem aviso de consentimento no form | Aviso com link para `/privacidade` |
| 4 | Média | Portal | "Bom dia" fixo às 21h | Saudação por `DateTime.UtcNow.AddHours(-3)` |
| 5 | Baixa | Dossiê | 2 `<h1>` na mesma página | 1 `<h1>` + `<h2>` estilizado |
| 6 | Alta | Busca | "logistica"=0, "logística"=1 | NFD normalize em Projects/Documents |
| 7 | Média | Documentos | Paginação decorativa (8→8) | Paginação real (pageSize=4) |
| 8 | Média | Controles | Botões `href="#"` sem handler | `data-demo-action` + toast `role="status"` |
| 9 | Média | Mobile | Menu/sidebar não fechavam com `Escape` | `Escape` fecha + `body.overflow` lock |
| 10 | Baixa | A11y | 0 `aria-invalid` em campos inválidos | JS sincroniza `aria-invalid` + `aria-describedby` |
| 11 | Baixa | A11y | Sem `aria-current` em navs ativos | `aria-current="page"` via helper |
| 12 | Baixa | SEO | Sem `robots.txt` | `robots.txt` permite `/`, bloqueia `/portal` |
| 13 | Baixa | Segurança | Sem rate limit no formulário | `EnableRateLimiting("contact")` 10 req/10 min |
| 14 | Baixa | Integridade | `Area` aceitava valor arbitrário | Whitelist `AllowedAreas` no controller |
