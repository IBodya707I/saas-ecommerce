using System;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Orders.Api.Data;

public static class OrdersDemoSeeder
{
    private static readonly Guid StoreId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Customer1Id = Guid.Parse("c1111111-1111-1111-1111-111111111111");
    private static readonly Guid Customer2Id = Guid.Parse("c1111111-1111-1111-1111-222222222222");
    private static readonly Guid Product1Id = Guid.Parse("d1111111-1111-1111-1111-111111111111");
    private static readonly Guid Product2Id = Guid.Parse("d1111111-1111-1111-1111-222222222222");
    private static readonly Guid Product3Id = Guid.Parse("d1111111-1111-1111-1111-333333333333");

    private static readonly string[] Statuses = ["Submitted", "Paid", "Shipped", "Cancelled"];
    private static readonly string[] PaymentMethods = ["Prepaid", "CashOnDelivery"];
    private static readonly string[] Cities = ["Чернівці", "Львів", "Київ", "Івано-Франківськ", "Тернопіль"];

    public static async Task SeedAsync(string connectionString, ILogger logger, CancellationToken ct = default)
    {
        try
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);

            var ordersTableExists = await conn.ExecuteScalarAsync<bool>(
                "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_name = 'orders');");
            if (!ordersTableExists)
            {
                return;
            }

            await using var tx = await conn.BeginTransactionAsync(ct);

            const string ensureBaseSql = @"
                INSERT INTO customers (id, store_id, phone, email, full_name, password_hash, is_registered, version, created_by)
                VALUES
                    (@Customer1Id, @StoreId, '+380501112233', 'olena.koval@example.com', 'Олена Коваль', '$2a$11$e8.Z/yY5tW9uGqL1vH5jEOzR9q4bVxY4oJ7d8v7f7x9m9q9w9e9r9', true, 1, 'seed'),
                    (@Customer2Id, @StoreId, '+380671112233', 'ivan.shevchenko@example.com', 'Іван Шевченко', NULL, false, 1, 'seed')
                ON CONFLICT DO NOTHING;

                INSERT INTO products_local (id, store_id, name, price, stock, is_active, source_updated_at, created_by)
                VALUES
                    (@Product1Id, @StoreId, 'Maison Francis Kurkdjian Baccarat Rouge 540 70ml', 8500.00, 15, true, CURRENT_TIMESTAMP, 'seed'),
                    (@Product2Id, @StoreId, 'Dior Sauvage Eau de Parfum 100ml', 4200.00, 25, true, CURRENT_TIMESTAMP, 'seed'),
                    (@Product3Id, @StoreId, 'Tom Ford Tobacco Vanille 50ml', 7300.00, 8, true, CURRENT_TIMESTAMP, 'seed')
                ON CONFLICT DO NOTHING;";

            await conn.ExecuteAsync(new CommandDefinition(
                ensureBaseSql,
                new { StoreId, Customer1Id, Customer2Id, Product1Id, Product2Id, Product3Id },
                tx,
                cancellationToken: ct));

            var products = new[]
            {
                (Id: Product1Id, Name: "Maison Francis Kurkdjian Baccarat Rouge 540 70ml", Price: 8500.00m),
                (Id: Product2Id, Name: "Dior Sauvage Eau de Parfum 100ml", Price: 4200.00m),
                (Id: Product3Id, Name: "Tom Ford Tobacco Vanille 50ml", Price: 7300.00m)
            };

            const string insertOrderSql = @"
                INSERT INTO orders (id, customer_id, store_id, status, payment_method, total_amount, version, created_at, created_by)
                VALUES (@OrderId, @CustomerId, @StoreId, @Status, @PaymentMethod, @TotalAmount, 1, @CreatedAt, 'demo-seed')
                ON CONFLICT (id) DO NOTHING;

                INSERT INTO order_details (order_id, delivery_provider, city, warehouse_address, recipient_phone, notes, created_at, created_by)
                VALUES (@OrderId, @DeliveryProvider, @City, @WarehouseAddress, @RecipientPhone, @Notes, @CreatedAt, 'demo-seed')
                ON CONFLICT (order_id) DO NOTHING;

                INSERT INTO order_items (order_id, store_id, product_id, product_name, unit_price, quantity, created_at, created_by)
                VALUES (@OrderId, @StoreId, @ProductId, @ProductName, @UnitPrice, @Quantity, @CreatedAt, 'demo-seed')
                ON CONFLICT (order_id, product_id) DO NOTHING;";

            for (int i = 1; i <= 18; i++)
            {
                var orderId = Guid.Parse($"019273c8-{10 + i:D4}-7000-8000-0000000000{10 + i:D2}");
                var customerId = i % 2 == 0 ? Customer1Id : Customer2Id;
                var product = products[i % products.Length];
                var quantity = (i % 3) + 1;
                var status = Statuses[i % Statuses.Length];
                var paymentMethod = PaymentMethods[i % PaymentMethods.Length];
                var provider = i % 3 == 0 ? "UkrPoshta" : "NovaPoshta";
                var city = Cities[i % Cities.Length];
                var createdAt = DateTime.UtcNow.AddHours(-(i * 6));

                await conn.ExecuteAsync(new CommandDefinition(
                    insertOrderSql,
                    new
                    {
                        OrderId = orderId,
                        CustomerId = customerId,
                        StoreId,
                        Status = status,
                        PaymentMethod = paymentMethod,
                        TotalAmount = product.Price * quantity,
                        CreatedAt = createdAt,
                        DeliveryProvider = provider,
                        City = city,
                        WarehouseAddress = $"Відділення №{i}",
                        RecipientPhone = i % 2 == 0 ? "+380501112233" : "+380671112233",
                        Notes = $"Демо-замовлення #{i} для перевірки пагінації",
                        ProductId = product.Id,
                        ProductName = product.Name,
                        UnitPrice = product.Price,
                        Quantity = quantity
                    },
                    tx,
                    cancellationToken: ct));
            }

            await tx.CommitAsync(ct);

            logger.LogInformation("Demo orders seed check completed for store {StoreId}", StoreId);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Skipped demo orders seeding because database is not ready");
        }
    }
}
