namespace GestPro.Models;

/// <summary>
/// Texto da página única de erro sem exceção (404, 400, 403).
/// </summary>
/// <remarks>
/// O código chega pela rota (<c>/Home/StatusCode?code=404</c>), reescrita por
/// <c>UseStatusCodePagesWithReExecute</c>. Só a faixa 400-599 é aceita: um código
/// fora dela, vindo de uma URL digitada à mão, viraria <c>Response.StatusCode</c>
/// inválido e derrubaria a requisição — nesse caso a página responde 404.
/// </remarks>
public sealed class StatusCodeViewModel
{
    public StatusCodeViewModel(int? codigo)
    {
        Codigo = codigo is >= 400 and <= 599 ? codigo.Value : 404;

        (Titulo, Mensagem, Dica) = Codigo switch
        {
            400 => ("Não foi possível concluir a ação",
                    "O formulário pode ter ficado aberto por muito tempo ou a sessão expirou.",
                    "Entre novamente e repita a operação."),
            401 => ("É preciso entrar",
                    "Sua sessão terminou.",
                    "Entre novamente para continuar de onde parou."),
            403 => ("Acesso negado",
                    "Sua conta não tem permissão para esta área.",
                    "Se você precisa deste acesso, fale com o administrador do sistema."),
            404 => ("Página não encontrada",
                    "O endereço não existe ou o registro que você procurava foi removido.",
                    "Confira o link ou volte pelo menu."),
            405 => ("Ação não permitida",
                    "Esta página não aceita esse tipo de requisição.",
                    "Volte pelo menu e tente novamente."),
            429 => ("Muitas tentativas em pouco tempo",
                    "Para proteger o sistema, este endereço excedeu o limite de requisições.",
                    "Aguarde alguns minutos e tente novamente."),
            _ => ("Não foi possível atender o pedido",
                  "O sistema encontrou um problema ao processar esta requisição.",
                  "Tente novamente em instantes.")
        };
    }

    /// <summary>Código HTTP que a página está representando.</summary>
    public int Codigo { get; }

    /// <summary>Título curto, exibido como cabeçalho da página.</summary>
    public string Titulo { get; }

    /// <summary>Explicação do que aconteceu, sem detalhe técnico.</summary>
    public string Mensagem { get; }

    /// <summary>O que a pessoa pode fazer agora.</summary>
    public string Dica { get; }
}
