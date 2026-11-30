using GestPro.Data;
using GestPro.Models;
using GestPro.Services;
using GestPro.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GestPro.Controllers
{
    [Authorize]
    public class SearchController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IUserContext _userContext;

        public SearchController(AppDbContext context, IUserContext userContext)
        {
            _context = context;
            _userContext = userContext;
        }

        public async Task<IActionResult> Index(string? search)
        {
            var searchTerm = search?.Trim() ?? string.Empty;
            var results = new GlobalSearchViewModel { SearchTerm = searchTerm };

            if (searchTerm.Length == 0)
            {
                return View(results);
            }

            var normalizedSearch = searchTerm.ToLowerInvariant();
            var documentDigits = new string(searchTerm.Where(char.IsDigit).ToArray());
            var ordersQuery = _context.Orders
                .AsNoTracking()
                .Include(order => order.Customer)
                .Where(order => order.OrderNumber.ToLower().Contains(normalizedSearch)
                    || order.Customer!.Name.ToLower().Contains(normalizedSearch));

            if (_userContext.EhVendedor)
            {
                ordersQuery = ordersQuery.Where(order => order.UserId == _userContext.UserId);
            }

            results.Orders = await ordersQuery
                .OrderByDescending(order => order.OrderDate)
                .Take(10)
                .ToListAsync();

            var customersQuery = _context.Customers
                .AsNoTracking()
                .Where(customer => customer.Name.ToLower().Contains(normalizedSearch)
                    || (customer.CpfCnpj != null && customer.CpfCnpj.Contains(searchTerm))
                    || (documentDigits.Length > 0
                        && customer.CpfCnpjNormalized != null
                        && customer.CpfCnpjNormalized.Contains(documentDigits))
                    || (customer.EmailNormalized != null && customer.EmailNormalized.Contains(normalizedSearch))
                    || (customer.Phone != null && customer.Phone.Contains(searchTerm)));

            results.Customers = await customersQuery
                .OrderBy(customer => customer.Name)
                .Take(10)
                .Select(customer => new Customer { Id = customer.Id, Name = customer.Name })
                .ToListAsync();

            return View(results);
        }
    }
}
