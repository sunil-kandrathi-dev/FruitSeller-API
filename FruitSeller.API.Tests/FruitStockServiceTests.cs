using FruitSeller.Domain.Entities;
using FruitSeller.Infrastructure.Persistence;
using FruitSeller.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace FruitSeller.API.Tests;

public class FruitStockServiceTests
{
    private static FruitSellerDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<FruitSellerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new FruitSellerDbContext(options);
    }

    [Fact]
    public async Task GetFruitsAsync_ReturnsStockAsSumOfInventoryMovements()
    {
        await using var db = CreateDbContext();

        var mango = new Fruit
        {
            FruitName = "Mango",
            Variety = "Alphonso",
            CreatedAt = DateTime.UtcNow
        };

        var apple = new Fruit
        {
            FruitName = "Apple",
            Variety = "Kashmir",
            CreatedAt = DateTime.UtcNow
        };

        db.Fruits.AddRange(mango, apple);
        await db.SaveChangesAsync();

        // Opening stock and purchases add boxes; sales subtract boxes.
        db.InventoryMovements.AddRange(
            new InventoryMovement { FruitId = mango.FruitId, MovementType = "Opening", QuantityChange = 20, MovementDate = DateOnly.FromDateTime(DateTime.UtcNow), CreatedAt = DateTime.UtcNow },
            new InventoryMovement { FruitId = mango.FruitId, MovementType = "Purchase", QuantityChange = 5, MovementDate = DateOnly.FromDateTime(DateTime.UtcNow), CreatedAt = DateTime.UtcNow },
            new InventoryMovement { FruitId = mango.FruitId, MovementType = "Sale", QuantityChange = -10, MovementDate = DateOnly.FromDateTime(DateTime.UtcNow), CreatedAt = DateTime.UtcNow }
        );
        await db.SaveChangesAsync();

        var service = new FruitService(db);
        var result = (await service.GetFruitsAsync()).ToList();

        Assert.Equal(2, result.Count);
        Assert.Equal(15, result.Single(x => x.FruitName == "Mango").CurrentStock);
        Assert.Equal(0, result.Single(x => x.FruitName == "Apple").CurrentStock);
    }
}
