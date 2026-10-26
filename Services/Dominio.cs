namespace GestPro.Services;

/// <summary>Perfis de acesso usados em [Authorize] e regras de controllers.</summary>
public static class Roles
{
    public const string Admin = "Admin";
    public const string Vendedor = "Vendedor";
}

/// <summary>
/// Valores fixos gravados no banco (tipo de lançamento e status de nota fiscal).
/// Status de PEDIDO NÃO está aqui: é o catálogo <see cref="Models.OrderStatus"/>.
/// </summary>
public static class Statuses
{
    public const string Entrada = "Entrada";
    public const string Saída = "Saída";
    public const string Emitida = "Emitida";
    public const string Cancelada = "Cancelada";
}
