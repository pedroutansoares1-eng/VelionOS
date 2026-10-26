# Plano — Passada de UI/a11y GestPro (2026-10-26)

Fonte: análise codex (sessão 01a17982-9353-79e3-9ec4-67ec1f526a31) + a11y-architect. Antigravity indisponível (binário `agy` ausente) — a11y-architect assumiu a autoridade técnica.

## Escopo aprovado (S + estruturais leves)

1. Contraste: escurecer `--ss-primary` para ≥4.5:1 sobre branco; `--bs-warning: var(--ss-warning)`; trocar pares `bg-info text-white`.
2. A11y: aria-label (topbar ×4, FAB, btn-close, ícones de ação), role="alert" nos validation summaries, aria-live no feedback JS, scope="col", canvas role="img", progressbar aria-valuenow, spinner sr-only, skip-link no _Layout, tabindex=0 no container do dropdown de notificações, aria-labelledby nos modais.
3. Sidebar mobile do app: backdrop + scroll lock + foco inicial + Escape + aria-expanded (igual _PortalLayout).
4. Dashboard: JSON via `<script type="application/json">` + textContent (sem Html.Raw em string JS).
5. Orders/{Create,Edit}: larguras fixas dos inputs de item → responsivas (CSS-only).

## Fora do escopo

ViewModel tipado no Dashboard, tabelas→cards por linha, reteste completo com leitor de tela, unificação marketing/portal no dark mode.

## Gates

dotnet build 0 erros; dotnet test 436/436; commit por lote origin/main. Atualizar Plano de Ação no Obsidian ao final.
