using GestPro.Models;

namespace GestPro.ViewModels
{
    public class GlobalSearchViewModel
    {
        public string SearchTerm { get; set; } = string.Empty;
        public List<Order> Orders { get; set; } = new();
        public List<Customer> Customers { get; set; } = new();
    }
}
