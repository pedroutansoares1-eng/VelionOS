namespace GestPro.ViewModels
{
    /// <summary>
    /// Linha da listagem de usuários. A contagem de pedidos vem do banco: antes a
    /// tela fazia <c>Include(u =&gt; u.Orders)</c> e materializava todos os pedidos
    /// de cada usuário só para mostrar esse número.
    /// </summary>
    public class UserListItemViewModel
    {
        public int Id { get; set; }

        public string Username { get; set; } = string.Empty;

        public string FullName { get; set; } = string.Empty;

        public string Email { get; set; } = string.Empty;

        public string Role { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; }

        public int OrdersCount { get; set; }

        /// <summary>
        /// Indica se o acesso está liberado. Contas criadas pelo cadastro público
        /// ficam pendentes até a confirmação por e-mail ou a aprovação do admin.
        /// </summary>
        public bool EmailConfirmado { get; set; }
    }

    /// <summary>
    /// Linha da listagem de clientes, com os totais já agregados no banco: antes a
    /// tela carregava os pedidos de cada cliente exibido e somava em memória.
    /// </summary>
    public class CustomerListItemViewModel
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public string? CpfCnpj { get; set; }

        public string? Email { get; set; }

        public string? Phone { get; set; }

        public string? Address { get; set; }

        public int OrdersCount { get; set; }

        public decimal TotalSpent { get; set; }

        public decimal TotalPaid { get; set; }

        public decimal BalanceDue => TotalSpent - TotalPaid;
    }
}
