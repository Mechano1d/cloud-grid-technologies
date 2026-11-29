using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OnlineBanking.Infrastructure.Http;
using OnlineBanking.Module.Clients.Application.Abstractions;
using OnlineBanking.Shared.Results;

namespace OnlineBanking.ClientService.Api;

[ApiController]
[AllowAnonymous]
[Route("internal/clients")]
public sealed class InternalClientsController(IClientRepository clientRepository) : ControllerBase
{
    [HttpGet("{clientId:guid}/status")]
    public async Task<IActionResult> GetStatus(Guid clientId, CancellationToken cancellationToken)
    {
        var snapshot = await clientRepository.GetStatusSnapshotAsync(clientId, cancellationToken);
        return snapshot is null
            ? ResultActionResultExtensions.ToProblem(
                DomainError.NotFound("Clients.NotFound", "Client was not found."),
                HttpContext)
            : Ok(snapshot);
    }
}
