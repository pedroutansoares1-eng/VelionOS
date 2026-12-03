## Descrição

Descreva de forma clara o que foi alterado e o motivo da mudança.

## Tipo de mudança

- [ ] Correção de bug (`fix`)
- [ ] Nova funcionalidade (`feat`)
- [ ] Refatoração / melhoria interna (`refactor`)
- [ ] Documentação (`docs`)
- [ ] Segurança / infraestrutura / build (`chore`/`ci`)

## Issue relacionada

Fixes #

## Checklist

- [ ] O código segue as regras de formatação do `.editorconfig`
- [ ] Executei `npm run build` (caso tenha alterado views `.cshtml` ou CSS)
- [ ] Executei `dotnet build` sem erros
- [ ] Executei `dotnet test GestPro.Tests/GestPro.Tests.csproj --no-restore --verbosity normal --collect:"XPlat Code Coverage" --settings coverlet.runsettings` e `python3 scripts/coverage_gate.py`
- [ ] Verifiquei migrations pendentes (`dotnet ef migrations has-pending-model-changes --project .`), se houve mudança no `DbContext`
- [ ] Não incluí segredos, `.env`, arquivos `*.db` ou artefatos gerados
