using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OnlineBanking.Infrastructure.Http;
using OnlineBanking.Module.Clients.Application.Dtos;
using OnlineBanking.Module.Clients.Application.Services;
using OnlineBanking.Module.Clients.Domain;

namespace OnlineBanking.Module.Clients.Api;

[ApiController]
[Authorize]
[Route("api/v1/clients")]
public sealed class ClientsController(ClientsService clientsService, KycService kycService) : ControllerBase
{
    [HttpGet("me")]
    public async Task<IActionResult> GetMe(CancellationToken cancellationToken)
    {
        var result = await clientsService.GetMeAsync(cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [Authorize(Roles = nameof(ClientRole.Admin))]
    [HttpGet]
    public async Task<IActionResult> ListAll(CancellationToken cancellationToken)
    {
        var result = await clientsService.ListAllAsync(cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [Authorize(Roles = nameof(ClientRole.Admin))]
    [HttpPatch("{clientId:guid}/status")]
    public async Task<IActionResult> UpdateStatus(
        Guid clientId,
        [FromBody] UpdateClientStatusRequest request,
        CancellationToken cancellationToken)
    {
        var result = await clientsService.UpdateStatusAsync(clientId, request, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [Authorize(Roles = nameof(ClientRole.Admin))]
    [HttpGet("{clientId:guid}/status-history")]
    public async Task<IActionResult> GetStatusHistory(Guid clientId, CancellationToken cancellationToken)
    {
        var result = await clientsService.GetStatusHistoryAsync(clientId, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("me/kyc")]
    public async Task<IActionResult> SubmitKyc(
        [FromBody] SubmitKycRequest request,
        CancellationToken cancellationToken)
    {
        var result = await kycService.SubmitDocumentAsync(request, cancellationToken);
        return result.ToCreatedResult(HttpContext, doc => $"/api/v1/clients/me/kyc/{doc.Id}");
    }

    [HttpGet("me/kyc")]
    public async Task<IActionResult> ListMyKyc(CancellationToken cancellationToken)
    {
        var result = await kycService.ListMyDocumentsAsync(cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [Authorize(Roles = nameof(ClientRole.Admin))]
    [HttpGet("kyc/pending")]
    public async Task<IActionResult> ListPendingKyc(CancellationToken cancellationToken)
    {
        var result = await kycService.ListPendingAsync(cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [Authorize(Roles = nameof(ClientRole.Admin))]
    [HttpPatch("kyc/{documentId:guid}/review")]
    public async Task<IActionResult> ReviewKyc(
        Guid documentId,
        [FromBody] ReviewKycRequest request,
        CancellationToken cancellationToken)
    {
        var result = await kycService.ReviewDocumentAsync(documentId, request, cancellationToken);
        return result.ToActionResult(HttpContext);
    }
}
