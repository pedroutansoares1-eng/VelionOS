using System.Net;
using GestPro.Data;
using GestPro.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GestPro.Tests.Integration;

[Collection(nameof(IntegrationCollection))]
public class GlobalSearchTests
{
    private readonly GestProWebAppFactory _factory;

    public GlobalSearchTests(GestProWebAppFactory factory) => _factory = factory;

    private Task<HttpClient> AdminAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.AdminUser, GestProWebAppFactory.AdminPassword);

    private Task<HttpClient> VendedorAsync()
        => _factory.GetAuthenticatedClientAsync(GestProWebAppFactory.VendedorUser, GestProWebAppFactory.VendedorPassword);

    private async Task<(int SellerId, int AdminId)> UserIdsAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = await db.Users
            .Where(user => user.Username == GestProWebAppFactory.VendedorUser || user.Username == GestProWebAppFactory.AdminUser)
            .Select(user => new { user.Username, user.Id })
            .ToListAsync();
        return (
            ids.Single(user => user.Username == GestProWebAppFactory.VendedorUser).Id,
            ids.Single(user => user.Username == GestProWebAppFactory.AdminUser).Id);
    }

    private async Task SeedSearchDataAsync(string token, int sellerId, int adminId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var customer = new Customer
        {
            Name = $"Cliente {token}",
            Phone = "41999990000",
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        db.Orders.AddRange(
            new Order
            {
                OrderNumber = $"GLOBAL-{token}-VENDEDOR",
                CustomerId = customer.Id,
                UserId = sellerId,
                Status = "Pendente",
                OrderDate = DateTime.UtcNow
            },
            new Order
            {
                OrderNumber = $"GLOBAL-{token}-ADMIN",
                CustomerId = customer.Id,
                UserId = adminId,
                Status = "Pendente",
                OrderDate = DateTime.UtcNow
            });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Index_ReturnsCustomerAndOrderMatches()
    {
        var token = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var (sellerId, adminId) = await UserIdsAsync();
        await SeedSearchDataAsync(token, sellerId, adminId);
        var client = await AdminAsync();

        var response = await client.GetAsync($"/Search?search={Uri.EscapeDataString(token)}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("GLOBAL-" + token + "-VENDEDOR", html);
        Assert.Contains("GLOBAL-" + token + "-ADMIN", html);
        Assert.Contains($"Cliente {token}", html);
        Assert.Contains("Pedidos", html);
        Assert.Contains("Clientes", html);
    }

    [Fact]
    public async Task Index_RestrictsOrderMatchesToSellerButKeepsCustomerSearchAvailable()
    {
        var token = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var (sellerId, adminId) = await UserIdsAsync();
        await SeedSearchDataAsync(token, sellerId, adminId);
        var client = await VendedorAsync();

        var response = await client.GetAsync($"/Search?search={Uri.EscapeDataString(token)}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("GLOBAL-" + token + "-VENDEDOR", html);
        Assert.DoesNotContain("GLOBAL-" + token + "-ADMIN", html);
        Assert.Contains($"Cliente {token}", html);
    }
}
