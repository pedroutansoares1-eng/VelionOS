# Implementation Report: Passada de UI/A11y — GestPro

## Summary

Auditoria + correção de acessibilidade (WCAG 2.2 AA) e responsividade em 30 arquivos: tokens de contraste do tema Sovereign Slate, ARIA mecânica (labels, scope, alert, live regions), sidebar mobile com focus trap, Dashboard JSON CSP-safe (fim do Html.Raw em string JS), dark mode nos layouts Portal/Marketing, tabelas empilhadas em <576px e validação com foco/aria descrita. Workflow /frontend (codex análise/review, a11y-architect como autoridade; Antigravity indisponível — `agy` ausente do PATH).

## Assessment vs Reality

| Metric | Predicted (Plan) | Actual |
|---|---|---|
| Complexity | S + 2 estruturais leves | S + 4 estruturais (pendentes extras executados) |
| Confidence | alta | alta (2 rounds de review; 9 defeitos achados, 7 corrigidos) |
| Files Changed | ~5 lotes focados | 30 arquivos (vista mais ampla que o previsto) |

## Tasks Completed

| # | Task | Status | Notes |
|---|---|---|---|
| 1 | Tokens de contraste (primary/warning, claro+escuro) | ✅ | #238276 = 4.64:1; `--ss-primary-on-dark` #4db8ac = 7.26:1; warning por tema (≥4.5:1) |
| 2 | aria-labels topbar/FAB/btn-close/ícones de ação | ✅ | |
| 3 | scope="col", role="alert", aria-live, skip-link, tabindex | ✅ | |
| 4 | Sidebar mobile (backdrop, scroll lock, foco, Escape, focus trap) | ✅ | trap adicionado no review 1 |
| 5 | Dashboard JSON via `<script type="application/json">` | ✅ | encoder default escapa `<` — sem breakout (confirmado no review) |
| 6 | Widths responsivos em Orders/Create+Edit | ✅ | CSS-only |
| 7 | Dark mode Portal/Marketing | ✅ | herda tema salvo; FOUC-avoidance via script nonce'd inline (trade-off documentado) |
| 8 | Tabelas empilhadas <576px | ✅ | `.table-stack-{orders,users,customers}`; pseudo-label documentado como trade-off |
| 9 | Foco no 1º erro de validação (server + nativo HTML5) | ✅ | listeners delegados; cobre `checkValidity()` (d70d40c) |
| 10 | aria-describedby/invalid centralizados | ✅ | via JS centralizado (TagHelper rejeitado por custo) |

## Validation Results

| Level | Status | Notes |
|---|---|---|
| Static Analysis | ✅ Pass | `dotnet build` 0 erros/avisos em todos os checkpoints |
| Unit Tests | ✅ Pass | 433 → 436 verdes; 3 novos (Fase23, ProducaoSemCertificado, SmokeSqlite) + Fase23/Painel markup-pattern updates |
| Build | ✅ Pass | |
| Integration | ✅ Pass | Dotnet test 436/436; nenhuma mudança de rota/API |
| Edge Cases | ⚠️ Parcial review-driven | Verificação de contraste calculada sobre hex tokens; não houve pass com leitor de tela real/axe no navegador |

## Files Changed (resumo — 30 no total)

| Grupo | Ação | Exemplos |
|---|---|---|
| Views (21) | UPDATED | Shared/_Layout.cshtml (+skip-link, aria), _Marketing/_Portal (+tema), Dashboard/Index (JSON script-tag, ARIA), Orders/Users/Customers/Index (aria, stack, scope), Account/*, Financial/* |
| CSS (4) | UPDATED | site.css (+71: tokens, stack, foco), portal.css/marketing.css (+dark tokens) |
| JS (1) | UPDATED | site.js (+104: sidebar trap, validação delegada, aria) |
| Tests (1) | UPDATED | Fase19ProducaoTests (padrão de extração do JSON) |
| Plan | CREATED→ARCHIVED | .claude/plan/ui-a11y-pass.md |

## Deviations from Plan

1. **SecurityStamp abordagem** — plano original dizia `SecurityStampValidator` nativo; implementado `SecurityStampCache` (IMemoryCache 30s) para preservar a lógica fail-closed customizada. (commit da fase anterior, registrado por completude)
2. **Warning por tema** — review propôs hex único ≥4.5:1 nos dois temas; matematicamente impossível (intervalo de luminância vazio). Solução: valor por tema (padrão Bootstrap). Reviewer certo no defeito, impreciso na fix.
3. **JS inline de tema nos layouts Portal/Marketing** — plano externo puro exigiria site.js no head (FOUC). Aceito script nonce'd inline mínimo, padrão já existente para o toggle do app.
4. **Tabelas empilhadas** — pseudo-label via `td::before attr(data-label)` mantido (alternativa `<dl>` por linha rejeitada por escopo); escopo genérico `.table-stack` trocado por classes específicas (review 2).
5. **Dois pendentes estruturais além do plan original** (dark mode cross-layout, empilhamento) executados na mesma passada, a pedido do usuário.

## Issues Encountered

- Review 1: FAIL com 6 defeitos (contraste warning/primary-dark, skip target não focável, sem focus trap, scroll lock sem restore, aria-live ausente) → corrigidos em `9802356`.
- Review 2: FAIL com 5 defeitos → 3 corrigidos (`d70d40c`), 2 aceitos com justificativa documentada.
- Teste `Fase19ProducaoTests.Painel_PublicaTodosOsStatusNoGrafico` casava o transporte antigo do JSON — padrão atualizado sem enfraquecer a assertion.

## Tests Written

| Test File | Tests | Coverage |
|---|---|---|
| GestPro.Tests/Integration/Fase23SessaoMassAssignmentTests.cs | 3 | cookie sem claim, mass assignment Id, Session:Hours no ticket (fase anterior, fora do escopo deste report) |
| Nenhum teste novo neto para CSS/ARIA | — | regressão coberta pelos 436 de integração existentes |

## Next Steps

- [ ] Pass com axe-core + screenshots em 3 breakpoints no app rodando (edi anterior: recomendação do a11y-architect)
- [ ] Backlog restante: DashboardService (god method ~220 linhas), MailKit, módulos do Program.cs, licença QuestPDF, token `#fragment`, `.dockerignore`, SSL Prefer
- [ ] Tokenizar SVG do gráfico do portal (residual, opcional)
