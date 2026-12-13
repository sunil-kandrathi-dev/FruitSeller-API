using FruitSeller.Application.Dtos;
using FruitSeller.Application.Services;
using FruitSeller.Domain.BusinessRules;
using FruitSeller.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FruitSeller.Infrastructure.Services;

public class ReportService : IReportService
{
    private readonly FruitSellerDbContext _db;

    public ReportService(FruitSellerDbContext db)
    {
        _db = db;
    }

    public async Task<ReportDto> GetReportAsync(DateOnly? fromDate, DateOnly? toDate)
    {
        if (fromDate.HasValue && toDate.HasValue && toDate.Value < fromDate.Value)
        {
            throw new InvalidOperationException("The end date must be on or after the start date.");
        }

        var salesQuery = _db.Sales.AsNoTracking().AsQueryable();
        var purchaseQuery = _db.Purchases.AsNoTracking().AsQueryable();
        var expenseQuery = _db.Expenses.AsNoTracking().AsQueryable();
        var paymentQuery = _db.Payments.AsNoTracking().AsQueryable();

        if (fromDate.HasValue)
        {
            salesQuery = salesQuery.Where(x => x.SaleDate >= fromDate.Value);
            purchaseQuery = purchaseQuery.Where(x => x.PurchaseDate >= fromDate.Value);
            expenseQuery = expenseQuery.Where(x => x.ExpenseDate >= fromDate.Value);
            paymentQuery = paymentQuery.Where(x => x.PaymentDate >= fromDate.Value);
        }

        if (toDate.HasValue)
        {
            salesQuery = salesQuery.Where(x => x.SaleDate <= toDate.Value);
            purchaseQuery = purchaseQuery.Where(x => x.PurchaseDate <= toDate.Value);
            expenseQuery = expenseQuery.Where(x => x.ExpenseDate <= toDate.Value);
            paymentQuery = paymentQuery.Where(x => x.PaymentDate <= toDate.Value);
        }

        var salesSummary = await salesQuery
            .GroupBy(_ => 1)
            .Select(x => new
            {
                Total = x.Sum(y => (decimal?)y.TotalAmount ?? 0m),
                Count = x.Count(),
                BoxCount = x.Sum(y => (int?)y.BoxQuantity ?? 0)
            })
            .FirstOrDefaultAsync() ?? new { Total = 0m, Count = 0, BoxCount = 0 };

        var purchaseSummary = await purchaseQuery
            .GroupBy(_ => 1)
            .Select(x => new
            {
                Total = x.Sum(y => (decimal?)y.TotalCost ?? 0m),
                Count = x.Count(),
                BoxCount = x.Sum(y => (int?)y.BoxQuantity ?? 0)
            })
            .FirstOrDefaultAsync() ?? new { Total = 0m, Count = 0, BoxCount = 0 };

        var expenseSummary = await expenseQuery
            .GroupBy(_ => 1)
            .Select(x => new
            {
                Total = x.Sum(y => (decimal?)y.Amount ?? 0m),
                Count = x.Count()
            })
            .FirstOrDefaultAsync() ?? new { Total = 0m, Count = 0 };

        var paymentSummary = await paymentQuery
            .GroupBy(_ => 1)
            .Select(x => new
            {
                Total = x.Sum(y => (decimal?)y.Amount ?? 0m),
                Count = x.Count()
            })
            .FirstOrDefaultAsync() ?? new { Total = 0m, Count = 0 };

        var comparisonValue = BusinessRules.CalculateBusinessResult(salesSummary.Total, purchaseSummary.Total, expenseSummary.Total);

        return new ReportDto
        {
            SalesTotal = salesSummary.Total,
            SalesCount = salesSummary.Count,
            SalesBoxCount = salesSummary.BoxCount,
            PurchaseTotal = purchaseSummary.Total,
            PurchaseCount = purchaseSummary.Count,
            PurchaseBoxCount = purchaseSummary.BoxCount,
            ExpenseTotal = expenseSummary.Total,
            ExpenseCount = expenseSummary.Count,
            PaymentTotal = paymentSummary.Total,
            PaymentCount = paymentSummary.Count,
            SalesMinusPurchaseCostMinusExpenses = comparisonValue,
            ComparisonNote = "Simple comparison only: Sales - Purchase cost - Expenses. This is not accounting profit."
        };
    }

    public async Task<DashboardDto> GetDashboardAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // EF Core does not allow concurrent queries on one DbContext.
        // Keep these database operations sequential and combine the two
        // today's-sales metrics into one aggregate query.
        var todaySalesSummary = await _db.Sales
            .AsNoTracking()
            .Where(x => x.SaleDate == today)
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Total = group.Sum(x => (decimal?)x.TotalAmount) ?? 0m,
                Boxes = group.Sum(x => (int?)x.BoxQuantity) ?? 0
            })
            .FirstOrDefaultAsync();

        var todayPaymentCollections = await _db.Payments
            .AsNoTracking()
            .Where(x => x.PaymentDate == today)
            .SumAsync(x => (decimal?)x.Amount) ?? 0m;

        // Aggregate once per shop in SQL, rather than executing correlated
        // sales/payment subqueries for every shop.
        var salesByShop = await _db.Sales
            .AsNoTracking()
            .GroupBy(x => x.ShopId)
            .Select(group => new
            {
                ShopId = group.Key,
                Total = group.Sum(x => (decimal?)x.TotalAmount) ?? 0m
            })
            .ToDictionaryAsync(x => x.ShopId, x => x.Total);

        var paymentsByShop = await _db.Payments
            .AsNoTracking()
            .GroupBy(x => x.ShopId)
            .Select(group => new
            {
                ShopId = group.Key,
                Total = group.Sum(x => (decimal?)x.Amount) ?? 0m
            })
            .ToDictionaryAsync(x => x.ShopId, x => x.Total);

        var shops = await _db.Shops
            .AsNoTracking()
            .Select(shop => new { shop.ShopId, shop.OpeningBalance })
            .ToListAsync();

        var totalOutstandingBalance = shops.Sum(shop =>
        {
            salesByShop.TryGetValue(shop.ShopId, out var salesTotal);
            paymentsByShop.TryGetValue(shop.ShopId, out var paymentsTotal);

            return BusinessRules.CalculateOutstanding(
                shop.OpeningBalance,
                salesTotal,
                paymentsTotal);
        });

        var stockByFruit = await _db.InventoryMovements
            .AsNoTracking()
            .GroupBy(x => x.FruitId)
            .Select(group => new
            {
                FruitId = group.Key,
                CurrentStock = group.Sum(x => x.QuantityChange)
            })
            .Join(
                _db.Fruits.AsNoTracking(),
                stock => stock.FruitId,
                fruit => fruit.FruitId,
                (stock, fruit) => new FruitStockSummaryDto
                {
                    FruitId = fruit.FruitId,
                    FruitName = fruit.FruitName,
                    CurrentStock = stock.CurrentStock
                })
            .OrderBy(x => x.FruitName)
            .ToListAsync();

        return new DashboardDto
        {
            TodaySalesTotal = todaySalesSummary?.Total ?? 0m,
            TodayBoxesDistributed = todaySalesSummary?.Boxes ?? 0,
            TodayPaymentCollections = todayPaymentCollections,
            TotalOutstandingBalance = totalOutstandingBalance,
            CurrentStockByFruit = stockByFruit
        };
    }
}