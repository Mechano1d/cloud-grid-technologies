using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OnlineBanking.Infrastructure.Http;
using OnlineBanking.Module.Accounts.Application.Dtos;
using OnlineBanking.Module.Accounts.Application.Services;

namespace OnlineBanking.Module.Accounts.Api;

[ApiController]
[Authorize]
[Route("api/v1/accounts")]
public sealed class AccountsController(
    AccountsService accountsService,
    AccountHoldsService accountHoldsService) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> ListMyAccounts(CancellationToken cancellationToken)
    {
        var result = await accountsService.ListMyAccountsAsync(cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost]
    public async Task<IActionResult> OpenAccount(
        [FromBody] OpenAccountRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await accountsService.OpenAccountAsync(request ?? new OpenAccountRequest(), cancellationToken);
        return result.ToCreatedResult(HttpContext, account => $"/api/v1/accounts/{account.Id}");
    }

    [HttpGet("{accountId:guid}")]
    public async Task<IActionResult> GetById(Guid accountId, CancellationToken cancellationToken)
    {
        var result = await accountsService.GetByIdAsync(accountId, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("{accountId:guid}/close")]
    public async Task<IActionResult> Close(Guid accountId, CancellationToken cancellationToken)
    {
        var result = await accountsService.CloseAccountAsync(accountId, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("{accountId:guid}/freeze")]
    public async Task<IActionResult> Freeze(
        Guid accountId,
        [FromBody] FreezeAccountRequest request,
        CancellationToken cancellationToken)
    {
        var result = await accountsService.FreezeAccountAsync(accountId, request, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("{accountId:guid}/unfreeze")]
    public async Task<IActionResult> Unfreeze(Guid accountId, CancellationToken cancellationToken)
    {
        var result = await accountsService.UnfreezeAccountAsync(accountId, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpGet("{accountId:guid}/limits")]
    public async Task<IActionResult> GetLimits(Guid accountId, CancellationToken cancellationToken)
    {
        var result = await accountsService.GetLimitsAsync(accountId, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpPut("{accountId:guid}/limits")]
    public async Task<IActionResult> UpdateLimits(
        Guid accountId,
        [FromBody] UpdateAccountLimitsRequest request,
        CancellationToken cancellationToken)
    {
        var result = await accountsService.UpdateLimitsAsync(accountId, request, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpGet("{accountId:guid}/holds")]
    public async Task<IActionResult> ListHolds(Guid accountId, CancellationToken cancellationToken)
    {
        var result = await accountHoldsService.ListHoldsAsync(accountId, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("{accountId:guid}/holds")]
    public async Task<IActionResult> PlaceHold(
        Guid accountId,
        [FromBody] PlaceHoldRequest request,
        CancellationToken cancellationToken)
    {
        var result = await accountHoldsService.PlaceHoldAsync(accountId, request, cancellationToken);
        return result.ToCreatedResult(HttpContext, hold => $"/api/v1/accounts/{accountId}/holds/{hold.Id}");
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("{accountId:guid}/holds/{holdId:guid}/capture")]
    public async Task<IActionResult> CaptureHold(
        Guid accountId,
        Guid holdId,
        CancellationToken cancellationToken)
    {
        var result = await accountHoldsService.CaptureHoldAsync(accountId, holdId, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("{accountId:guid}/holds/{holdId:guid}/release")]
    public async Task<IActionResult> ReleaseHold(
        Guid accountId,
        Guid holdId,
        CancellationToken cancellationToken)
    {
        var result = await accountHoldsService.ReleaseHoldAsync(accountId, holdId, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpGet("{accountId:guid}/ledger")]
    public async Task<IActionResult> GetLedger(
        Guid accountId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var result = await accountsService.GetLedgerAsync(accountId, page, pageSize, cancellationToken);
        return result.ToActionResult(HttpContext);
    }
}
