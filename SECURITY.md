# Segurança de Dependências

## Como reportar um problema de segurança

Não abra issue pública para vulnerabilidades. Envie a descrição, o passo a passo
de reprodução e o impacto esperado para **VelionOS@protonmail.com**. A triagem e
a resposta são feitas por esse canal.

## Auditoria de Dependências

Execute mensalmente, e também antes de releases, os comandos abaixo:

```powershell
dotnet list package --vulnerable
dotnet list package --vulnerable --include-transitive
dotnet list package --outdated
dotnet build
dotnet test
```

Para preservar o relatório da auditoria em arquivo local:

```powershell
dotnet list package --vulnerable --include-transitive > vulnerabilidades.txt
```

O arquivo é um artefato de execução e fica fora do repositório (está no
`.gitignore`): ele descreve o ambiente de quem rodou o comando, não o estado do
código, e dentro do repositório envelhece sem que ninguém perceba.

Dependências vulneráveis devem ser atualizadas para a versão patch segura indicada pelo advisory do NuGet ou GitHub. Dependências transitivas vulneráveis podem ser fixadas diretamente no arquivo `.csproj` após verificar compatibilidade e executar build e testes.

## CI recomendado

Se o projeto passar a usar GitHub Actions, adicione uma etapa para verificar pacotes vulneráveis e falhar o build quando o comando retornar vulnerabilidades críticas ou altas:

```yaml
- name: Vulnerable packages check
  run: |
    dotnet list package --vulnerable --include-transitive
```

A saída deve ser revisada porque o comando do NuGet pode informar a existência de vulnerabilidades sem, por si só, classificar automaticamente a política de severidade do pipeline.
