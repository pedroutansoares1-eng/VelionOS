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
