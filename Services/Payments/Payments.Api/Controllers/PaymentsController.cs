using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Platform.ServiceDefaults.Authorization;

namespace Payments.Api.Controllers;

[ApiController]
[Route("payments")]
public sealed class PaymentsController : ControllerBase
{
    [HttpGet]
    [RequirePermission("payments:read")]
    public IActionResult GetPayments()
    {
        var actor = User.FindFirstValue(ClaimTypes.Name) ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        var items = new[]
        {
            new
            {
                PaymentId = Guid.Parse("a1111111-1111-1111-1111-111111111111"),
                OrderId = Guid.Parse("019273c8-0001-7000-8000-000000000001"),
                Amount = 8500.00m,
                Currency = "UAH",
                Status = "Processed"
            },
            new
            {
                PaymentId = Guid.Parse("a2222222-2222-2222-2222-222222222222"),
                OrderId = Guid.Parse("019273c8-0002-7000-8000-000000000002"),
                Amount = 4200.00m,
                Currency = "UAH",
                Status = "Pending"
            }
        };

        return Ok(new { requestedBy = actor, items });
    }

    [HttpPost("process")]
    [RequirePermission("payments:process")]
    public IActionResult ProcessPayment([FromBody] ProcessPaymentRequest request)
    {
        var actor = User.FindFirstValue(ClaimTypes.Name) ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Ok(new
        {
            PaymentId = Guid.NewGuid(),
            request.OrderId,
            request.Amount,
            request.Currency,
            Status = "Processed",
            ProcessedBy = actor,
            ProcessedAtUtc = DateTime.UtcNow
        });
    }

    [HttpPost("refund")]
    [RequirePermission("payments:refund")]
    public IActionResult RefundPayment([FromBody] RefundPaymentRequest request)
    {
        var actor = User.FindFirstValue(ClaimTypes.Name) ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Ok(new
        {
            RefundId = Guid.NewGuid(),
            request.PaymentId,
            request.Reason,
            Status = "Refunded",
            RefundedBy = actor,
            RefundedAtUtc = DateTime.UtcNow
        });
    }
}

public sealed record ProcessPaymentRequest(Guid OrderId, decimal Amount, string Currency = "UAH");
public sealed record RefundPaymentRequest(Guid PaymentId, string Reason);
