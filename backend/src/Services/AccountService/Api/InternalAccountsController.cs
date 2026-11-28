using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OnlineBanking.AccountService.Data.Repositories;
using OnlineBanking.Infrastructure.Http;
using OnlineBanking.Module.Accounts.Application.Abstractions;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Results;

namespace OnlineBanking.AccountService.Api;

[ApiController]
[AllowAnonymous]
[Route("internal/accounts")]
public sealed class InternalAccountsController(
    IAccountRepository accountRepository,
    IProcessedTransferReader processedTransferReader,
    IAccountsApi accountsApi) : ControllerBase
{
    [HttpGet("{accountId:guid}")]
    public async Task<IActionResult> GetById(Guid accountId, CancellationToken cancellationToken)
    {
        var summary = await accountsApi.GetByIdAsync(accountId, cancellationToken);
        return summary is null
            ? ResultActionResultExtensions.ToProblem(
                DomainError.NotFound("Accounts.NotFound", "Account was not found."),
                HttpContext)
            : Ok(summary);
    }

    [HttpGet("by-iban/{iban}")]
    public async Task<IActionResult> GetByIban(string iban, CancellationToken cancellationToken)
    {
        var summary = await accountsApi.GetByIbanAsync(iban, cancellationToken);
        return summary is null
            ? ResultActionResultExtensions.ToProblem(
                DomainError.NotFound("Accounts.NotFound", "Account was not found."),
                HttpContext)
            : Ok(summary);
    }

    [HttpGet("by-client/{clientId:guid}")]
    public async Task<IActionResult> GetAccountIdsByClient(Guid clientId, CancellationToken cancellationToken)
    {
        var accountIds = await accountsApi.GetAccountIdsByClientAsync(clientId, cancellationToken);
        return Ok(accountIds);
    }

    [HttpPost("transfer")]
    public async Task<IActionResult> ExecuteTransfer(
        [FromBody] TransferExecutionRequest request,
        CancellationToken cancellationToken)
    {
        var result = await accountRepository.ExecuteAtomicTransferAsync(request, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpGet("transfers/{transactionId:guid}")]
    public async Task<IActionResult> GetProcessedTransfer(Guid transactionId, CancellationToken cancellationToken)
    {
        var transfer = await processedTransferReader.GetProcessedTransferAsync(transactionId, cancellationToken);
        return transfer is null
            ? ResultActionResultExtensions.ToProblem(
                DomainError.NotFound("Accounts.TransferNotFound", "Processed transfer was not found."),
                HttpContext)
            : Ok(transfer);
    }
}
