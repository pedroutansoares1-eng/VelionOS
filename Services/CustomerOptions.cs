using GestPro.Data;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace GestPro.Services;

/// <summary>
/// Combo de clientes usado nos formulários de pedido e de lançamento financeiro.
/// </summary>
/// <remarks>
/// As telas montavam o <c>SelectList</c> com
/// <c>Customers.OrderBy(c =&gt; c.Name).ToListAsync()</c>: isso materializa a
/// entidade inteira (endereço, observações, datas, CPF) só para preencher um
/// &lt;select&gt; que usa dois campos. Aqui a projeção traz apenas Id e Nome.
/// </remarks>
public static class CustomerOptions
{
    public static async Task<SelectList> BuildAsync(AppDbContext context, object? selectedValue = null)
    {
        var options = await context.Customers
            .AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name })
            .ToListAsync();

        return new SelectList(options, "Id", "Name", selectedValue);
    }
}
