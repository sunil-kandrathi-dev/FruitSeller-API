using FruitSeller.Application.Dtos;
using FruitSeller.Application.Services;
using FruitSeller.Application.Validation;
using FruitSeller.Domain.Entities;
using FruitSeller.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FruitSeller.Infrastructure.Services;

public class ShopService : IShopService
{
    private readonly FruitSellerDbContext _db;

    public ShopService(FruitSellerDbContext db)
    {
        _db = db;
    }

    public async Task<IEnumerable<ShopDto>> GetShopsAsync()
    {
        // Load each shop once. Aggregate sales and payments in SQL instead of
        // issuing two additional queries for every shop (N+1 query pattern).
        var shops = await _db.Shops
            .AsNoTracking()
            .OrderBy(x => x.ShopName)
            .ToListAsync();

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

        return shops.Select(shop =>
        {
            salesByShop.TryGetValue(shop.ShopId, out var salesTotal);
            paymentsByShop.TryGetValue(shop.ShopId, out var paymentsTotal);

            return new ShopDto
            {
                ShopId = shop.ShopId,
                ShopName = shop.ShopName,
                OwnerName = shop.OwnerName,
                PhoneNumber = shop.PhoneNumber,
                OpeningBalance = shop.OpeningBalance,
                CurrentOutstandingBalance = shop.OpeningBalance + salesTotal - paymentsTotal,
                CreatedAt = shop.CreatedAt,
                UpdatedAt = shop.UpdatedAt
            };
        }).ToList();
    }

    public async Task<ShopDto> CreateShopAsync(CreateShopRequest request)
    {
        var shopName = ValidationHelpers.NormalizeText(request.ShopName);
        var ownerName = ValidationHelpers.NormalizeText(request.OwnerName);
        var phoneNumber = ValidationHelpers.NormalizeText(request.PhoneNumber);

        if (string.IsNullOrWhiteSpace(shopName) || shopName.Length > 100)
        {
            throw new InvalidOperationException("Shop name is required and must be 100 characters or less.");
        }

        if (string.IsNullOrWhiteSpace(ownerName) || ownerName.Length > 100)
        {
            throw new InvalidOperationException("Owner name is required and must be 100 characters or less.");
        }

        if (!ValidationHelpers.IsValidIndianMobile(phoneNumber))
        {
            throw new InvalidOperationException("Phone number must be 10 digits and the first digit must be 6 to 9.");
        }

        if (await _db.Shops.AnyAsync(x => x.ShopName.ToLower() == shopName.ToLower()))
        {
            throw new InvalidOperationException("A shop with this name already exists.");
        }

        var openingBalance = request.OpeningBalance ?? 0m;
        if (openingBalance < 0)
        {
            throw new InvalidOperationException("Opening balance must be zero or greater.");
        }

        var shop = new Shop
        {
            ShopName = shopName,
            OwnerName = ownerName,
            PhoneNumber = phoneNumber,
            OpeningBalance = openingBalance,
            CreatedAt = DateTime.UtcNow
        };

        _db.Shops.Add(shop);
        await _db.SaveChangesAsync();

        return new ShopDto
        {
            ShopId = shop.ShopId,
            ShopName = shop.ShopName,
            OwnerName = shop.OwnerName,
            PhoneNumber = shop.PhoneNumber,
            OpeningBalance = shop.OpeningBalance,
            CurrentOutstandingBalance = shop.OpeningBalance,
            CreatedAt = shop.CreatedAt,
            UpdatedAt = shop.UpdatedAt
        };
    }
}