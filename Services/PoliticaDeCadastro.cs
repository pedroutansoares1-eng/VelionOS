namespace GestPro.Services;

/// <summary>
/// Como o cadastro público libera o acesso de quem se registra.
/// </summary>
public enum ModoDeCadastro
{
    /// <summary>
    /// Padrão: a conta nasce pendente e só entra depois do link enviado por e-mail.
    /// </summary>
    ConfirmacaoEmail,

    /// <summary>
    /// Sem e-mail: a conta nasce pendente e um administrador libera em /Users.
    /// </summary>
    AprovacaoAdmin,

    /// <summary>
    /// Sem e-mail e sem aprovação: o acesso vale no ato do cadastro.
    /// </summary>
    Aberto
}

/// <summary>
/// Lê o modo de cadastro da configuração (<c>Cadastro:Modo</c>, variável de
/// ambiente <c>Cadastro__Modo</c>).
/// </summary>
/// <remarks>
/// Existe porque a confirmação por e-mail depende de SMTP de saída — bloqueado
/// em planos gratuitos de hospedagem (Render Free bloqueia 25/465/587). Sem uma
/// alternativa, todo cadastro feito na tela ficava preso em "confirme seu email"
/// para sempre, sem que ninguém pudesse confirmar nada.
///
/// O padrão continua sendo a confirmação por e-mail: mudar de modo é uma decisão
/// explícita do operador, e um valor inválido na configuração não abre o acesso —
/// cai no modo mais restritivo.
/// </remarks>
public static class PoliticaDeCadastro
{
    /// <summary>Chave de configuração (variável de ambiente: <c>Cadastro__Modo</c>).</summary>
    public const string ChaveDeConfiguracao = "Cadastro:Modo";

    /// <summary>Nome da variável de ambiente equivalente.</summary>
    public const string VariavelDeAmbiente = "Cadastro__Modo";

    /// <summary>Interpreta o valor configurado; vazio, ausente ou inválido usa confirmação por e-mail.</summary>
    public static ModoDeCadastro Ler(IConfiguration configuration)
    {
        var texto = configuration[ChaveDeConfiguracao];
        return texto?.Trim().ToLowerInvariant() switch
        {
            "aberto" or "open" => ModoDeCadastro.Aberto,
            "aprovacaoadmin" or "aprovacao-admin" or "aprovacao" => ModoDeCadastro.AprovacaoAdmin,
            "confirmacaoemail" or "confirmacao-email" or "email" => ModoDeCadastro.ConfirmacaoEmail,
            // Ausente é o padrão documentado; inválido também cai aqui de propósito:
            // um typo na configuração não pode liberar acesso sem verificação.
            _ => ModoDeCadastro.ConfirmacaoEmail
        };
    }

    /// <summary>
    /// Mensagem exibida no login quando usuário e senha conferem mas o acesso
    /// ainda não foi liberado.
    /// </summary>
    public static string MensagemDePendencia(ModoDeCadastro modo) => modo switch
    {
        ModoDeCadastro.AprovacaoAdmin => "Cadastro aguardando aprovação de um administrador.",
        ModoDeCadastro.Aberto => "Seu acesso ainda não foi liberado. Fale com um administrador.",
        _ => "Confirme seu email antes de entrar. Reenvie o link se necessário."
    };
}