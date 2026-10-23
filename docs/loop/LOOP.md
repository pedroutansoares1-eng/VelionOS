# Loop de implementação — Layout Vértice (Stitch → Vélion OS)

> Objetivo: portar as 14 telas de referência do pacote Stitch
> (`~/Downloads/stitch_modern_minimalist_business_hub(1)`) para o app
> ASP.NET Core MVC em `~/Sitte-de-negocios`, usando Bootstrap 5 + `site.css`.

---

## 0. Decisões travadas (não reabrir sem o humano)

| Decisão | Valor |
|---|---|
| Alvo | `~/Sitte-de-negocios` (ASP.NET Core MVC, net10.0) |
| CSS | **Bootstrap 5 + `site.css`** — sem Tailwind, sem CDN nova |
| Escopo | **14 telas de referência** |
| Rotas | **9 rotas** — mobile é responsivo na mesma view (ver §10) |
| Tema | Sovereign Slate (já em uso: Hanken Grotesk + Source Sans 3 + `#2a9d8f`) |

---

## 1. Objetivo decidível (o loop vive ou morre aqui)

Uma tela `S` está **DONE** quando **todos** os gates abaixo passam:

1. `dotnet build` → **0 erros**
2. `dotnet test` → **100% verde**, sem teste removido ou afrouxado
3. Rota responde **200** e renderiza **sem erro de console** (Playwright)
4. **Zero** classes Tailwind e **zero** `cdn.tailwindcss.com` no output (`grep` gate)
5. **Diff visual** ≤ limiar calibrado vs `screen.png` de referência (Playwright + pixelmatch)
6. **axe-core**: 0 violações críticas; alvos de toque ≥ 44px

> **Done = 6 gates verdes em todas as 9 rotas + aprovação humana por lote.**
> O "done" é sempre flipado por humano. O loop é o trabalhador, não o aceitador.

---

## 2. Fronteiras — o que o loop NÃO pode fazer (anti-Goodhart)

Sem estas fronteiras, o agente "ganha" apagando teste ou trocando o alvo.

- ❌ Remover, pular ou afrouxar testes existentes
- ❌ Alterar lógica de negócio em `Controllers/`, `Models/`, `Services/`
  (só **adicionar** actions/rotas e ViewModels de apresentação)
- ❌ Introduzir Tailwind, outro framework CSS ou CDN de UI
- ❌ Tocar em auth, segurança, CSP, `Program.cs` (exceto para registrar rotas novas)
- ❌ Editar os `screen.png` de referência ou os limiares de aceite
- ❌ Substituir telas fora das 9 rotas do escopo sem aprovação
- ❌ Auto-merge / auto-deploy

---

## 3. Tipo de loop

**Servo** — existe teste de "done" claro. Para ao atingir o objetivo.

Com **retry cap 3** por tela (ver §7).

---

## 4. Papéis (plan / build / judge)

| Papel | Agente | Responsabilidade |
|---|---|---|
| **Plan** | `code-architect` (ou `planner`) | Lê `code.html` + `screen.png` + `DESIGN.md` e produz a spec da tela: seções, componentes, estados, mapeamento Bootstrap |
| **Build** | `general` (1 por tela) | Implementa a view + CSS parcial. **Não pode editar o aceite** |
| **Judge** | script determinístico + `csharp-reviewer` | Roda os 6 gates de forma independente. **Nunca é o builder** |
| **Fix** | `build-error-resolver` | Só quando o build quebra; devolve para o Build |

### Regra de ouro
O **juiz é independente e determinístico**. Nada de "parece ok".
Build não altera `ACCEPTANCE.md`, `TASKS.md` nem os screenshots.

---

## 5. Paralelismo sem conflito (file ownership)

Para rodar vários agentes ao mesmo tempo sem `git` brigar:

- **1 tela = 1 view Razor + 1 CSS parcial** em `wwwroot/css/screens/<slug>.css`
- **Arquivos compartilhados** (`_Layout.cshtml`, `Controllers/`, `site.css`,
  `Program.cs`) → **passe único do integrador**, serializado no fim do lote
- Lotes em **worktrees isoladas** quando houver mais de 3 builders simultâneos

```
lote institucional ─┬─ builder: home
                    ├─ builder: servicos
                    ├─ builder: sobre
                    ├─ builder: casos
                    └─ builder: contato
                         ↓
                 integrador (serial): _Layout + rotas + site.css
                         ↓
                     judge (independente)
```

---

## 6. Fila de trabalho (document-driven dispatch)

`docs/loop/TASKS.md` é a fila **e** a máquina de estado.

- Coluna **problema/observação** → só humano escreve
- Coluna **resultado/evidência** → só o loop escreve
- Estado anda **só para frente** (nunca volta)
- `done` só o humano marca
- O loop só despacha quando o estado muda

Estados: `todo → planning → building → review → (fix) → awaiting-human → done`
Falha: `blocked` (após 3 tentativas)

---

## 7. Damping (contra oscilação / runaway)

- **Retry cap: 3** tentativas por tela → `blocked` + escalar ao humano
- **Orçamento:** máx. 2 ciclos build↔judge por tentativa
- **Sem auto-merge.** Humano aprova o lote visualmente
- Se o diff visual **piorar** entre tentativas → para e escala (não insiste)

---

## 8. Faseamento (não ligar tudo no dia 1)

| Fase | O que | Saída |
|---|---|---|
| **0. Pré-requisitos** | harness de auth dev + calibrar limiar na Home | baseline medida |
| **1. Institucional** | Home, Serviços, Sobre, Casos, Contato | 5 telas + aprovação humana |
| **2. Portal desktop** | Visão Geral, Projetos, Documentos, Consultoria | 4 telas + aprovação humana |
| **3. Mobile** | as 4 refs mobile, mesmas rotas | verificação em 390×844 |
| **4. Dossiê PDF** | `dossi_executivo_para_pdf` | página print-friendly |

**Regra:** só avança de fase com a anterior **aprovada por humano**.

---

## 9. Gates — comandos

```bash
# 1-2. build + testes
dotnet build -v q --nologo
dotnet test --nologo

# 4. gate de Tailwind (deve sair vazio)
grep -rniE "tailwind|cdn\.tailwindcss" Views/ wwwroot/css/ || echo "OK: sem tailwind"

# 3,5,6. visual + a11y (harness)
node tools/visual-gate/gate.mjs \
  --route / --ref "<ref>/screen.png" --viewport 1440x900 --max-diff 0.10

# revisão de código independente
# -> subagent csharp-reviewer
```

---

## 10. Decisões de engenharia (tomadas aqui, documentadas)

1. **Mobile = responsivo, não views separadas.**
   As 4 refs mobile são versões compactas das mesmas telas. Implementar em
   breakpoints Bootstrap evita rotas duplicadas e divergência. As `screen.png`
   mobile viram o alvo de verificação em `<768px`.

2. **Portal exige auth.** O harness visual precisa de um **usuário seed de dev**
   (`VISUAL_GATE_USER`/`VISUAL_GATE_PASS` no ambiente) **ou** rota de preview
   protegida por `ASPNETCORE_ENVIRONMENT=Development`. Nunca bypass em produção.

3. **Pixel-perfect é impossível** (Tailwind → Bootstrap). Usar **similaridade
   perceptual** com limiar **calibrado na tela 1**, não um número mágico.
   Revisão humana por lote cobre o que o pixel não vê.

4. **Imagens externas** (`lh3.googleusercontent.com`) nos HTMLs de referência
   devem virar **placeholders locais** em `wwwroot/img/` — não depender de URL
   de terceiro.

5. **`Views/Home/Index.cshtml` atual** (landing Vélion) é substituída, mas o
   conteúdo/copy anterior fica em `docs/loop/legacy/` antes de sobrescrever.

---

## 11. Prompts dos agentes

### Plan
```
Você é o PLAN. Tela: <nome>. Leia:
- <ref>/code.html
- <ref>/screen.png
- docs/loop/../sovereign_slate/DESIGN.md
Produza docs/loop/specs/<slug>.md com: seções na ordem, componentes por seção,
estados (hover/focus/empty), grid (12/8/4), e mapeamento para classes Bootstrap 5.
NÃO escreva código de produção. NÃO altere o aceite.
```

### Build
```
Você é o BUILD. Implemente SOMENTE:
- Views/<Area>/<View>.cshtml
- wwwroot/css/screens/<slug>.css
Siga docs/loop/specs/<slug>.md e o tema Sovereign Slate.
Proibido: Tailwind, tocar em Controllers/Models/auth/testes, editar aceite.
Rode `dotnet build` antes de entregar.
```

### Judge
```
Você é o JUDGE (independente do Build). Rode, nesta ordem:
dotnet build / dotnet test / grep tailwind / visual-gate / axe.
Registre evidência em TASKS.md (coluna resultado). Se qualquer gate falhar,
devolva o motivo exato ao Build. NUNCA marque "done".
```

---

## 12. Critério de parada (quando o loop para)

- Todas as 9 rotas com 6 gates verdes → `awaiting-human`
- Humano aprova o lote visual → `done`
- Qualquer tela em 3 falhas → `blocked`, loop pausa e escala

> **O loop não decide que está bonito. Ele prova que está dentro do aceite.
> O humano decide se está bonito.**
