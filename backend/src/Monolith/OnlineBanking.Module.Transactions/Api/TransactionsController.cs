using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OnlineBanking.Infrastructure.Http;
using OnlineBanking.Module.Transactions.Application.Dtos;
using OnlineBanking.Module.Transactions.Application.Services;

namespace OnlineBanking.Module.Transactions.Api;

[ApiController]
[Authorize]
[Route("api/v1/transactions")]
public sealed class TransactionsController(
    TransfersService transfersService,
    PaymentTemplatesService paymentTemplatesService) : ControllerBase
{
    [HttpPost("transfers")]
    public async Task<IActionResult> CreateTransfer(
        [FromBody] CreateTransferRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await transfersService.CreateTransferAsync(request, idempotencyKey, cancellationToken);
        return result.ToCreatedResult(HttpContext, tx => $"/api/v1/transactions/{tx.Id}");
    }

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] Guid? accountId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var result = await transfersService.ListAsync(accountId, page, pageSize, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpGet("{transactionId:guid}")]
    public async Task<IActionResult> GetById(Guid transactionId, CancellationToken cancellationToken)
    {
        var result = await transfersService.GetByIdAsync(transactionId, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpGet("categories")]
    public async Task<IActionResult> ListCategories(CancellationToken cancellationToken)
    {
        var result = await paymentTemplatesService.ListCategoriesAsync(cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpGet("templates")]
    public async Task<IActionResult> ListTemplates(CancellationToken cancellationToken)
    {
        var result = await paymentTemplatesService.ListTemplatesAsync(cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("templates")]
    public async Task<IActionResult> CreateTemplate(
        [FromBody] CreatePaymentTemplateRequest request,
        CancellationToken cancellationToken)
    {
        var result = await paymentTemplatesService.CreateTemplateAsync(request, cancellationToken);
        return result.ToCreatedResult(HttpContext, t => $"/api/v1/transactions/templates/{t.Id}");
    }

    [HttpDelete("templates/{templateId:guid}")]
    public async Task<IActionResult> DeleteTemplate(Guid templateId, CancellationToken cancellationToken)
    {
        var result = await paymentTemplatesService.DeleteTemplateAsync(templateId, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("templates/{templateId:guid}/execute")]
    public async Task<IActionResult> ExecuteTemplate(
        Guid templateId,
        [FromBody] ExecutePaymentTemplateRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await paymentTemplatesService.ExecuteTemplateAsync(templateId, request, idempotencyKey, cancellationToken);
        return result.ToCreatedResult(HttpContext, tx => $"/api/v1/transactions/{tx.Id}");
    }

    [HttpGet("/api/v1/accounts/{accountId:guid}/aggregates")]
    public async Task<IActionResult> GetAccountAggregates(
        Guid accountId,
        [FromQuery] int periodMonths = 12,
        CancellationToken cancellationToken = default)
    {
        var result = await transfersService.GetAccountAggregatesAsync(accountId, periodMonths, cancellationToken);
        return result.ToActionResult(HttpContext);
    }
}
