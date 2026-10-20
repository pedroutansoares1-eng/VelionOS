namespace GestPro.Models;

/// <summary>
/// Catálogo dos status que um pedido pode ter, fonte única da regra.
/// </summary>
/// <remarks>
/// A lista existia em cinco lugares que não concordavam entre si: o comentário do
/// modelo (5 status), o &lt;select&gt; de criar/editar (5), o filtro da lista e o
/// endpoint de troca de status (6, com "Concluído") e o gráfico do painel (5).
/// Três defeitos saíam daí. O gráfico nunca contava pedido concluído — e os
/// próprios testes movem pedidos para "Concluído", então o painel perdia pedidos
/// de vista. Editar um pedido concluído o devolvia para "Pendente", porque o
/// formulário não tinha a opção para mostrar de volta. E como nada validava o
/// campo, um POST com "cancelado" (minúsculo) era gravado e passava pela regra de
/// faturamento, que compara com "Cancelado" de forma ordinal: um pedido cancelado
/// entrava na receita. Agora a tela publica exatamente o que o servidor aceita, e
/// os dois saem daqui.
/// </remarks>
public static class OrderStatus
{
    public const string Pendente = "Pendente";
    public const string EmProducao = "Em produção";
    public const string Pronto = "Pronto";
    public const string Concluido = "Concluído";
    public const string Entregue = "Entregue";
    public const string Cancelado = "Cancelado";

    /// <summary>Status inicial de um pedido novo.</summary>
    public const string Inicial = Pendente;

    /// <summary>
    /// Todos os status aceitos, na ordem em que aparecem na tela e no gráfico.
    /// </summary>
    /// <remarks>
    /// É a mesma lista que valida a entrada, preenche os &lt;select&gt; e alimenta
    /// o gráfico do painel: uma inclusão futura não pode mais ficar só num desses
    /// lugares.
    /// </remarks>
    public static readonly IReadOnlyList<string> Todos = new[]
    {
        Pendente, EmProducao, Pronto, Concluido, Entregue, Cancelado
    };

    /// <summary>Verdadeiro se o texto é um dos status do catálogo (comparação ordinal).</summary>
    public static bool EhValido(string? status) => status is not null && Todos.Contains(status);
}
