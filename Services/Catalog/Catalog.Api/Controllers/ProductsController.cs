using System;
using System.Diagnostics;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Catalog.Bll.Dtos;
using Catalog.Bll.Interfaces;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Platform.ServiceDefaults.Authorization;
using ValidationException = Catalog.Domain.Exceptions.ValidationException;

namespace Catalog.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ProductsController : ControllerBase
{
    private static readonly ActivitySource ActivitySource = new("Catalog.Api");
    private readonly IProductService _productService;
    private readonly IValidator<CreateProductDto> _createValidator;
    private readonly IValidator<UpdateProductDto> _updateValidator;
    private readonly Catalog.Api.Metrics.CatalogMetrics _metrics;
    private readonly ILogger<ProductsController> _logger;

    public ProductsController(
        IProductService productService,
        IValidator<CreateProductDto> createValidator,
        IValidator<UpdateProductDto> updateValidator,
        Catalog.Api.Metrics.CatalogMetrics metrics,
        ILogger<ProductsController> logger)
    {
        _productService = productService;
        _createValidator = createValidator;
        _updateValidator = updateValidator;
        _metrics = metrics;
        _logger = logger;
    }

    [HttpGet]
    [RequirePermission("products:read")]
    public async Task<ActionResult<PagedResult<ProductDto>>> GetPaged([FromQuery] ProductQuery query, CancellationToken ct)
    {
        if (query.StoreId == Guid.Empty &&
            Request.Headers.TryGetValue("X-Store-Id", out var headerVal) &&
            Guid.TryParse(headerVal, out var headerStoreId))
        {
            query = query with { StoreId = headerStoreId };
        }

        if (query.StoreId == Guid.Empty)
        {
            throw new ValidationException("StoreId is required either as a query parameter or 'X-Store-Id' header");
        }

        var result = await _productService.GetPagedAsync(query, ct);
        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("products:read")]
    public async Task<ActionResult<ProductDto>> GetById(Guid id, CancellationToken ct)
    {
        var product = await _productService.GetByIdAsync(id, ct);
        return Ok(product);
    }

    [HttpPost]
    [RequirePermission("products:create")]
    public async Task<ActionResult<ProductDto>> Create([FromBody] CreateProductDto dto, CancellationToken ct)
    {
        var validation = await _createValidator.ValidateAsync(dto, ct);
        if (!validation.IsValid)
        {
            var errors = validation.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());
            throw new ValidationException("Product validation failed", errors);
        }

        using var activity = ActivitySource.StartActivity("CreateProduct");
        var sw = Stopwatch.StartNew();
        try
        {
            var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
            var created = await _productService.CreateAsync(dto, ct);
            activity?.SetTag("product.id", created.Id);
            activity?.SetTag("product.actor", actorId);

            _metrics.ProductUpdated("create");
            _metrics.IncrementActiveProducts();
            _metrics.RecordDuration("create", success: true, sw.Elapsed.TotalMilliseconds);

            _logger.LogInformation("Product {ProductId} created with name '{ProductName}' and price {Price} by {ActorId}",
                created.Id, created.Name, created.Price, actorId);

            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }
        catch
        {
            _metrics.RecordDuration("create", success: false, sw.Elapsed.TotalMilliseconds);
            throw;
        }
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("products:update")]
    public async Task<ActionResult<ProductDto>> Update(Guid id, [FromBody] UpdateProductDto dto, CancellationToken ct)
    {
        var validation = await _updateValidator.ValidateAsync(dto, ct);
        if (!validation.IsValid)
        {
            var errors = validation.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());
            throw new ValidationException("Product update validation failed", errors);
        }

        using var activity = ActivitySource.StartActivity("UpdateProduct");
        activity?.SetTag("product.id", id);

        var sw = Stopwatch.StartNew();
        try
        {
            var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
            var updated = await _productService.UpdateAsync(id, dto, ct);

            activity?.SetTag("product.actor", actorId);
            _metrics.ProductUpdated("update");
            _metrics.RecordDuration("update", success: true, sw.Elapsed.TotalMilliseconds);

            _logger.LogInformation("Product {ProductId} updated successfully by {ActorId}", id, actorId);

            return Ok(updated);
        }
        catch
        {
            _metrics.RecordDuration("update", success: false, sw.Elapsed.TotalMilliseconds);
            throw;
        }
    }

    [HttpPatch("{id:guid}/price")]
    [RequirePermission("products:update")]
    public async Task<ActionResult<ProductDto>> UpdatePrice(Guid id, [FromBody] UpdateProductPriceDto dto, CancellationToken ct)
    {
        using var activity = ActivitySource.StartActivity("UpdateProductPrice");
        activity?.SetTag("product.id", id);

        var updated = await _productService.UpdatePriceAsync(id, dto.NewPrice, ct);

        _logger.LogInformation("Product {ProductId} price updated to {Price}", id, dto.NewPrice);

        return Ok(updated);
    }

    [HttpPatch("{id:guid}/stock")]
    [RequirePermission("products:update")]
    public async Task<ActionResult<ProductDto>> AdjustStock(Guid id, [FromBody] AdjustStockDto dto, CancellationToken ct)
    {
        using var activity = ActivitySource.StartActivity("AdjustProductStock");
        activity?.SetTag("product.id", id);

        var updated = await _productService.AdjustStockAsync(id, dto.Quantity, ct);

        _logger.LogInformation("Product {ProductId} stock adjusted by {Quantity}", id, dto.Quantity);

        return Ok(updated);
    }

    [HttpPost("{id:guid}/publish")]
    [RequirePermission("products:publish")]
    public async Task<IActionResult> Publish(Guid id, CancellationToken ct)
    {
        var actor = User.FindFirstValue(ClaimTypes.Name) ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
        var product = await _productService.GetByIdAsync(id, ct);
        return Ok(new { productId = product.Id, status = "Published", publishedBy = actor, publishedAtUtc = DateTime.UtcNow });
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("products:delete")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _productService.DeleteAsync(id, ct);
        _metrics.DecrementActiveProducts();
        return NoContent();
    }
}
