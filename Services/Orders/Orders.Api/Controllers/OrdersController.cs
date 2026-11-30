using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Orders.Bll.Dtos.Orders;
using Orders.Bll.Interfaces;
using Platform.ServiceDefaults.Authorization;

namespace Orders.Api.Controllers;

/// <summary>
/// Controller for managing orders, checkout, and status workflows.
/// </summary>
[ApiController]
[Route("api/orders")]
public class OrdersController : ControllerBase
{
    private static readonly ActivitySource ActivitySource = new("Orders.Api");
    private readonly IOrderService _orderService;
    private readonly Orders.Api.Metrics.OrderMetrics _metrics;
    private readonly ILogger<OrdersController> _logger;

    public OrdersController(IOrderService orderService, Orders.Api.Metrics.OrderMetrics metrics, ILogger<OrdersController> logger)
    {
        _orderService = orderService ?? throw new ArgumentNullException(nameof(orderService));
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Retrieves a complete order aggregate with items and delivery details.
    /// </summary>
    [HttpGet("{id:guid}")]
    [RequirePermission("orders:read")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderDto>> GetById(
        [FromRoute] Guid id,
        [FromQuery, System.ComponentModel.DataAnnotations.Required] Guid storeId,
        CancellationToken ct)
    {
        if (storeId == Guid.Empty &&
            Request.Headers.TryGetValue("X-Store-Id", out var headerVal) &&
            Guid.TryParse(headerVal, out var headerStoreId))
        {
            storeId = headerStoreId;
        }

        if (storeId == Guid.Empty)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Validation Error",
                Detail = "storeId is required either as a query parameter or 'X-Store-Id' header"
            });
        }

        var order = await _orderService.GetByIdAsync(id, storeId, ct);
        return Ok(order);
    }

    /// <summary>
    /// Retrieves order history for a customer.
    /// </summary>
    [HttpGet("customer/{customerId:guid}")]
    [Authorize(Policy = "orders.read")]
    [ProducesResponseType(typeof(IReadOnlyList<OrderDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<OrderDto>>> GetByCustomer(
        [FromRoute] Guid customerId,
        CancellationToken ct)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!User.IsInRole("Admin") &&
            !User.IsInRole("Manager") &&
            Guid.TryParse(currentUserId, out var parsedUserId) &&
            parsedUserId != customerId)
        {
            return Forbid();
        }

        var orders = await _orderService.GetByCustomerAsync(customerId, ct);
        return Ok(orders);
    }

    /// <summary>
    /// Retrieves paginated orders for a store with optional search and status filters.
    /// </summary>
    [HttpGet("paged")]
    [RequirePermission("orders:read")]
    [ProducesResponseType(typeof(PagedOrdersResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedOrdersResult>> GetPaged(
        [FromQuery] Guid storeId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        if (storeId == Guid.Empty &&
            Request.Headers.TryGetValue("X-Store-Id", out var headerVal) &&
            Guid.TryParse(headerVal, out var headerStoreId))
        {
            storeId = headerStoreId;
        }

        if (storeId == Guid.Empty)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Validation Error",
                Detail = "storeId is required either as a query parameter or 'X-Store-Id' header"
            });
        }

        var result = await _orderService.GetPagedAsync(storeId, page, pageSize, search, status, ct);
        return Ok(result);
    }

    /// <summary>
    /// Retrieves orders filtered by store and status for merchant dashboard.
    /// </summary>
    [HttpGet]
    [RequirePermission("orders:read")]
    [ProducesResponseType(typeof(IReadOnlyList<OrderDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<OrderDto>>> GetByStoreAndStatus(
        [FromQuery] Guid storeId,
        [FromQuery] string? status,
        CancellationToken ct)
    {
        var statusFilter = string.IsNullOrWhiteSpace(status) ? "Submitted" : status;
        var orders = await _orderService.GetByStoreAndStatusAsync(storeId, statusFilter, ct);
        return Ok(orders);
    }

    /// <summary>
    /// Creates and places a new order. Supports registered customers and guest checkout.
    /// Coordinates stock deduction, price snapshotting, and logistic details insertion.
    /// </summary>
    [HttpPost]
    [RequirePermission("orders:create")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrderDto>> Create(
        [FromBody] CreateOrderDto dto,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var activity = ActivitySource.StartActivity("CreateOrder");
            var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            activity?.SetTag("order.actor", actorId ?? "guest");

            var created = await _orderService.CreateAsync(dto, ct);

            activity?.SetTag("order.id", created.Id);
            activity?.SetTag("order.storeId", created.StoreId);

            _metrics.OrderCreated(created.Status ?? "Created");
            _metrics.IncrementAwaitingValidation();
            _metrics.RecordDuration("create", success: true, sw.Elapsed.TotalMilliseconds);

            _logger.LogInformation("Order {OrderId} created for store {StoreId} with {ItemCount} items, total {TotalAmount}",
                created.Id, created.StoreId, created.Items?.Count ?? 0, created.TotalAmount);

            return CreatedAtAction(
                nameof(GetById),
                new { id = created.Id, storeId = created.StoreId },
                created);
        }
        catch
        {
            _metrics.RecordDuration("create", success: false, sw.Elapsed.TotalMilliseconds);
            throw;
        }
    }

    /// <summary>
    /// Confirms and records order payment in a multi-repository transaction.
    /// Validates payment method transitions (Prepaid vs CashOnDelivery).
    /// </summary>
    [HttpPost("{id:guid}/pay")]
    [RequirePermission("orders:approve")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> PayOrder(
        [FromRoute] Guid id,
        [FromQuery] Guid storeId,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var activity = ActivitySource.StartActivity("PayOrder");
            activity?.SetTag("order.id", id);

            await _orderService.PayOrderAsync(id, storeId, ct);

            _metrics.OrderConfirmed("Paid");
            _metrics.DecrementAwaitingValidation();
            _metrics.RecordDuration("confirm", success: true, sw.Elapsed.TotalMilliseconds);

            _logger.LogInformation("Order {OrderId} confirmed, payment processed, status {Status}", id, "Paid");

            return Ok(new { message = $"Order '{id}' payment processed successfully." });
        }
        catch
        {
            _metrics.RecordDuration("confirm", success: false, sw.Elapsed.TotalMilliseconds);
            throw;
        }
    }

    /// <summary>
    /// Updates the order status enforcing optimistic concurrency and State Machine transitions.
    /// </summary>
    [HttpPut("{id:guid}/status")]
    [RequirePermission("orders:update")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ChangeStatus(
        [FromRoute] Guid id,
        [FromBody] ChangeOrderStatusDto dto,
        CancellationToken ct)
    {
        using var activity = ActivitySource.StartActivity("ChangeOrderStatus");
        var actor = User.FindFirstValue(ClaimTypes.Name) ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
        activity?.SetTag("order.id", id);
        activity?.SetTag("order.status", dto.NewStatus);
        activity?.SetTag("order.actor", actor);

        await _orderService.ChangeStatusAsync(id, dto, ct);

        _logger.LogInformation("Order {OrderId} status transitioned to {Status} by {Actor}", id, dto.NewStatus, actor);

        return Ok(new { message = $"Order '{id}' status transitioned to '{dto.NewStatus}'." });
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission("orders:approve")]
    public async Task<IActionResult> Approve(
        [FromRoute] Guid id,
        [FromQuery] Guid storeId,
        CancellationToken ct)
    {
        var actor = User.FindFirstValue(ClaimTypes.Name) ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
        await _orderService.PayOrderAsync(id, storeId, ct);
        return Ok(new { orderId = id, status = "Paid", approvedBy = actor });
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("orders:delete")]
    public async Task<IActionResult> Cancel(
        [FromRoute] Guid id,
        [FromQuery] Guid storeId,
        [FromQuery] int expectedVersion = 1,
        CancellationToken ct = default)
    {
        var actor = User.FindFirstValue(ClaimTypes.Name) ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
        await _orderService.ChangeStatusAsync(id, new ChangeOrderStatusDto
        {
            StoreId = storeId,
            ExpectedVersion = expectedVersion,
            NewStatus = "Cancelled",
            ChangedBy = actor,
            Comment = "Cancelled via DELETE endpoint"
        }, ct);

        return NoContent();
    }
}
