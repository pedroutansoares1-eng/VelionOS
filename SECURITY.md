# Política de Segurança

A segurança do **VélionOS** e das pessoas que o utilizam é levada a sério. Agradecemos o reporte responsável de vulnerabilidades para que possamos corrigi-las antes de qualquer divulgação pública.

## Como reportar uma vulnerabilidade

**Não abra uma issue pública para vulnerabilidades de segurança.**

1. **Canal preferencial — GitHub Security Advisories:**
   Acesse a aba **Security** -> **Advisories** -> **Report a vulnerability** neste repositório para enviar o relato de forma privada aos mantenedores.
2. **Canal alternativo — Contato direto com os mantenedores:**
   Caso não consiga utilizar o GitHub Security Advisories, envie os detalhes para **VelionOS@protonmail.com**.

Inclua no relato, sempre que possível:

- Descrição clara da vulnerabilidade e do componente afetado;
- Passo a passo para reprodução (ou prova de conceito);
- Impacto esperado e cenário de exploração;
- Versão, branch ou commit em que o problema foi observado.

Os mantenedores farão a triagem privada, validarão a correção e coordenarão a divulgação de um advisory após a publicação do patch.

## Auditoria de Dependências

Recomenda-se executar periodicamente, e antes de releases, a verificação de pacotes NuGet vulneráveis:

```bash
dotnet list package --vulnerable --include-transitive
dotnet list package --outdated
dotnet build
dotnet test
```

Para salvar um relatório local temporário fora do controle de versão:

```bash
dotnet list package --vulnerable --include-transitive > vulnerabilidades.txt
```

> `vulnerabilidades.txt` é ignorado pelo `.gitignore` para evitar que relatórios específicos de um instante envelheçam no repositório.

Dependências vulneráveis devem ser atualizadas para a versão corrigida indicada pelo advisory do NuGet ou GitHub. Dependências transitivas vulneráveis podem ser fixadas diretamente no arquivo `.csproj` após validar compatibilidade com build e suíte de testes.

## Integração no CI

O workflow de CI (`.github/workflows/ci.yml`) executa a checagem de pacotes vulneráveis:

```yaml
- name: Vulnerable packages check
  run: dotnet list package --vulnerable --include-transitive
```

A saída deve ser revisada pelos mantenedores porque o comando do NuGet lista vulnerabilidades conhecidas sem classificar automaticamente a política de severidade do pipeline.
