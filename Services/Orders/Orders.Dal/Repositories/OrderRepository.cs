using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Npgsql;
using Orders.Dal.Common;
using Orders.Dal.Interfaces;
using Orders.Domain.Entities;

namespace Orders.Dal.Repositories;

/// <summary>
/// Order repository implemented using Dapper.
/// Supports multi-mapping (Order + OrderDetails + OrderItems in a single query)
/// and stored procedure executions (usp_create_order and usp_change_order_status).
/// </summary>
public sealed class OrderRepository : BaseDapperRepository<Order>, IOrderRepository
{
    public OrderRepository(NpgsqlConnection connection, Func<NpgsqlTransaction?> currentTransaction)
        : base(connection, currentTransaction, "orders")
    {
    }

    public override async Task<Guid> AddAsync(Order entity, CancellationToken ct = default)
    {
        return await PostgresExceptionMapper.ExecuteWithMappingAsync(async () =>
        {
            if (entity.Id == Guid.Empty)
            {
                entity.Id = Guid.NewGuid();
            }

            await EnsureOpenAsync(ct);
            const string sql = @"
                INSERT INTO orders (id, customer_id, store_id, status, payment_method, total_amount, version, created_by)
                VALUES (@Id, @CustomerId, @StoreId, @Status, @PaymentMethod, @TotalAmount, @Version, @CreatedBy);";

            var cmd = new CommandDefinition(sql, entity, Transaction, cancellationToken: ct);
            await Connection.ExecuteAsync(cmd);
            return entity.Id;
        });
    }

    public async Task<Order?> GetWithItemsAsync(Guid orderId, Guid storeId, CancellationToken ct = default)
    {
        return await PostgresExceptionMapper.ExecuteWithMappingAsync(async () =>
        {
            await EnsureOpenAsync(ct);
            const string sql = @"
                SELECT 
                    o.id, o.customer_id, o.store_id, o.status, o.payment_method, o.total_amount, 
                    o.version, o.created_at, o.created_by, o.updated_at, o.updated_by, o.is_deleted,
                    d.order_id, d.delivery_provider, d.city, d.warehouse_address, d.recipient_phone, 
                    d.notes, d.created_at, d.created_by, d.updated_at, d.updated_by, d.is_deleted,
                    i.order_id, i.store_id, i.product_id, i.product_name, i.unit_price, 
                    i.quantity, i.created_at, i.created_by, i.updated_at, i.updated_by, i.is_deleted
                FROM orders o
                LEFT JOIN order_details d ON d.order_id = o.id AND d.is_deleted = false
                LEFT JOIN order_items i ON i.order_id = o.id AND i.is_deleted = false
                WHERE o.id = @OrderId AND o.store_id = @StoreId AND o.is_deleted = false;";

            Order? root = null;
            var cmd = new CommandDefinition(
                sql,
                new { OrderId = orderId, StoreId = storeId },
                Transaction,
                cancellationToken: ct);

            await Connection.QueryAsync<Order, OrderDetails?, OrderItem?, Order>(
                cmd,
                (order, details, item) =>
                {
                    if (root is null)
                    {
                        root = order;
                        root.Details = details;
                    }

                    if (item is not null && !root.Items.Any(x => x.ProductId == item.ProductId))
                    {
                        root.Items.Add(item);
                    }

                    return root;
                },
                splitOn: "order_id,order_id");

            return root;
        });
    }

    public async Task<IReadOnlyList<Order>> GetByCustomerAsync(Guid customerId, CancellationToken ct = default)
    {
        return await PostgresExceptionMapper.ExecuteWithMappingAsync(async () =>
        {
            await EnsureOpenAsync(ct);
            const string sql = @"
                SELECT id, customer_id, store_id, status, payment_method, total_amount, 
                       version, created_at, created_by, updated_at, updated_by, is_deleted
                FROM orders
                WHERE customer_id = @CustomerId AND is_deleted = false
                ORDER BY created_at DESC;";

            var cmd = new CommandDefinition(sql, new { CustomerId = customerId }, Transaction, cancellationToken: ct);
            var result = await Connection.QueryAsync<Order>(cmd);
            return result.AsList();
        });
    }

    public async Task<IReadOnlyList<Order>> GetByStoreAndStatusAsync(Guid storeId, string status, CancellationToken ct = default)
    {
        return await PostgresExceptionMapper.ExecuteWithMappingAsync(async () =>
        {
            await EnsureOpenAsync(ct);
            const string sql = @"
                SELECT id, customer_id, store_id, status, payment_method, total_amount, 
                       version, created_at, created_by, updated_at, updated_by, is_deleted
                FROM orders
                WHERE store_id = @StoreId AND status = @Status AND is_deleted = false
                ORDER BY created_at DESC;";

            var cmd = new CommandDefinition(sql, new { StoreId = storeId, Status = status }, Transaction, cancellationToken: ct);
            var result = await Connection.QueryAsync<Order>(cmd);
            return result.AsList();
        });
    }

    public async Task<(IReadOnlyList<Order> Items, int TotalCount)> GetPagedAsync(
        Guid storeId,
        int page,
        int pageSize,
        string? search = null,
        string? status = null,
        CancellationToken ct = default)
    {
        return await PostgresExceptionMapper.ExecuteWithMappingAsync(async () =>
        {
            await EnsureOpenAsync(ct);

            var normalizedPage = page < 1 ? 1 : page;
            var normalizedPageSize = pageSize is < 1 or > 100 ? 10 : pageSize;
            var offset = (normalizedPage - 1) * normalizedPageSize;
            var searchPattern = string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%";
            var statusFilter = string.IsNullOrWhiteSpace(status) ? null : status.Trim();

            const string sql = @"
                SELECT COUNT(*)
                FROM orders o
                LEFT JOIN customers c ON c.id = o.customer_id
                WHERE o.store_id = @StoreId
                  AND o.is_deleted = false
                  AND (@Status IS NULL OR o.status = @Status)
                  AND (@Search IS NULL
                       OR CAST(o.id AS TEXT) ILIKE @Search
                       OR o.status ILIKE @Search
                       OR o.payment_method ILIKE @Search
                       OR COALESCE(c.full_name, '') ILIKE @Search
                       OR COALESCE(c.phone, '') ILIKE @Search);

                SELECT o.id, o.customer_id, o.store_id, o.status, o.payment_method, o.total_amount,
                       o.version, o.created_at, o.created_by, o.updated_at, o.updated_by, o.is_deleted
                FROM orders o
                LEFT JOIN customers c ON c.id = o.customer_id
                WHERE o.store_id = @StoreId
                  AND o.is_deleted = false
                  AND (@Status IS NULL OR o.status = @Status)
                  AND (@Search IS NULL
                       OR CAST(o.id AS TEXT) ILIKE @Search
                       OR o.status ILIKE @Search
                       OR o.payment_method ILIKE @Search
                       OR COALESCE(c.full_name, '') ILIKE @Search
                       OR COALESCE(c.phone, '') ILIKE @Search)
                ORDER BY o.created_at DESC
                LIMIT @Limit OFFSET @Offset;";

            var cmd = new CommandDefinition(
                sql,
                new
                {
                    StoreId = storeId,
                    Status = statusFilter,
                    Search = searchPattern,
                    Limit = normalizedPageSize,
                    Offset = offset
                },
                Transaction,
                cancellationToken: ct);

            using var multi = await Connection.QueryMultipleAsync(cmd);
            var totalCount = await multi.ReadSingleAsync<int>();
            var items = (await multi.ReadAsync<Order>()).AsList();

            if (items.Count > 0)
            {
                var orderIds = items.Select(o => o.Id).ToArray();
                const string detailsAndItemsSql = @"
                    SELECT order_id, delivery_provider, city, warehouse_address, recipient_phone,
                           notes, created_at, created_by, updated_at, updated_by, is_deleted
                    FROM order_details
                    WHERE order_id = ANY(@Ids) AND is_deleted = false;

                    SELECT order_id, store_id, product_id, product_name, unit_price,
                           quantity, created_at, created_by, updated_at, updated_by, is_deleted
                    FROM order_items
                    WHERE order_id = ANY(@Ids) AND is_deleted = false;";

                var batchCmd = new CommandDefinition(
                    detailsAndItemsSql,
                    new { Ids = orderIds },
                    Transaction,
                    cancellationToken: ct);

                using var batchMulti = await Connection.QueryMultipleAsync(batchCmd);
                var detailsByOrderId = (await batchMulti.ReadAsync<OrderDetails>())
                    .ToDictionary(d => d.OrderId);
                var itemsByOrderId = (await batchMulti.ReadAsync<OrderItem>())
                    .GroupBy(i => i.OrderId)
                    .ToDictionary(g => g.Key, g => g.ToList());

                foreach (var order in items)
                {
                    if (detailsByOrderId.TryGetValue(order.Id, out var details))
                    {
                        order.Details = details;
                    }

                    if (itemsByOrderId.TryGetValue(order.Id, out var orderItems))
                    {
                        foreach (var oi in orderItems)
                        {
                            order.Items.Add(oi);
                        }
                    }
                }
            }

            return ((IReadOnlyList<Order>)items, totalCount);
        });
    }

    public async Task ChangeStatusAsync(
        Guid orderId,
        Guid storeId,
        int expectedVersion,
        string newStatus,
        string changedBy,
        string? comment = null,
        CancellationToken ct = default)
    {
        await PostgresExceptionMapper.ExecuteWithMappingAsync(async () =>
        {
            await EnsureOpenAsync(ct);
            const string sql = @"
                CALL usp_change_order_status(@OrderId, @StoreId, @ExpectedVer, @NewStatus, @ChangedBy, @Comment);";

            var cmd = new CommandDefinition(
                sql,
                new
                {
                    OrderId = orderId,
                    StoreId = storeId,
                    ExpectedVer = expectedVersion,
                    NewStatus = newStatus,
                    ChangedBy = changedBy,
                    Comment = comment
                },
                Transaction,
                cancellationToken: ct);

            await Connection.ExecuteAsync(cmd);
        });
    }

    public async Task CreateOrderProcedureAsync(
        Guid orderId,
        Guid customerId,
        Guid storeId,
        string deliveryProvider,
        string city,
        string warehouseAddress,
        string recipientPhone,
        string? notes,
        string paymentMethod,
        List<OrderItem> items,
        CancellationToken ct = default)
    {
        await PostgresExceptionMapper.ExecuteWithMappingAsync(async () =>
        {
            await EnsureOpenAsync(ct);

            // Serialize order items into JSONB for usp_create_order stored procedure
            var itemsJson = JsonSerializer.Serialize(items.Select(x => new
            {
                product_id = x.ProductId,
                quantity = x.Quantity
            }));

            const string sql = @"
                CALL usp_create_order(
                    @OrderId, 
                    @CustomerId, 
                    @StoreId, 
                    @DeliveryProvider, 
                    @City, 
                    @WarehouseAddress, 
                    @RecipientPhone, 
                    @Notes, 
                    @ItemsJson::jsonb, 
                    @PaymentMethod);";

            var cmd = new CommandDefinition(
                sql,
                new
                {
                    OrderId = orderId,
                    CustomerId = customerId,
                    StoreId = storeId,
                    DeliveryProvider = deliveryProvider,
                    City = city,
                    WarehouseAddress = warehouseAddress,
                    RecipientPhone = recipientPhone,
                    Notes = notes,
                    ItemsJson = itemsJson,
                    PaymentMethod = paymentMethod
                },
                Transaction,
                cancellationToken: ct);

            await Connection.ExecuteAsync(cmd);
        });
    }
}
