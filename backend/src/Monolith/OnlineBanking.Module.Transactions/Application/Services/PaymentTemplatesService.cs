using OnlineBanking.Infrastructure.Auth;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.Module.Transactions.Application.Dtos;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.Module.Transactions.Application.Services;

public sealed class PaymentTemplatesService(
    ITransactionCategoryRepository categoryRepository,
    IPaymentTemplateRepository templateRepository,
    IClientsApi clientsApi,
    TransfersService transfersService,
    ICurrentUser currentUser,
    IDateTimeProvider dateTimeProvider)
{
    public async Task<Result<IReadOnlyList<TransactionCategoryResponse>>> ListCategoriesAsync(
        CancellationToken cancellationToken = default)
    {
        var categories = await categoryRepository.ListAllAsync(cancellationToken);
        IReadOnlyList<TransactionCategoryResponse> response = categories
            .Select(c => new TransactionCategoryResponse(c.Id, c.Code, c.Name, c.IsSystem))
            .ToList();
        return Result.Success(response);
    }

    public async Task<Result<IReadOnlyList<PaymentTemplateResponse>>> ListTemplatesAsync(
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<IReadOnlyList<PaymentTemplateResponse>>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var templates = await templateRepository.ListByClientIdAsync(clientId, cancellationToken);
        var categoryIds = templates
            .Where(t => t.CategoryId.HasValue)
            .Select(t => t.CategoryId!.Value)
            .Distinct()
            .ToList();

        var categoryMap = categoryIds.Count > 0
            ? await categoryRepository.GetCodeMapByIdsAsync(categoryIds, cancellationToken)
            : new Dictionary<Guid, string>();

        IReadOnlyList<PaymentTemplateResponse> response = templates
            .Select(t => MapToResponse(
                t,
                t.CategoryId.HasValue && categoryMap.TryGetValue(t.CategoryId.Value, out var code) ? code : null))
            .ToList();

        return Result.Success(response);
    }

    public async Task<Result<PaymentTemplateResponse>> CreateTemplateAsync(
        CreatePaymentTemplateRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<PaymentTemplateResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientsApi.IsActiveClientAsync(clientId, cancellationToken))
        {
            return Result.Failure<PaymentTemplateResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Client account is not active."));
        }

        TransactionCategory? category = null;
        if (!string.IsNullOrWhiteSpace(request.CategoryCode))
        {
            var normalizedCode = request.CategoryCode.Trim().ToUpperInvariant();
            category = await categoryRepository.GetByCodeAsync(normalizedCode, cancellationToken);
            if (category is null)
            {
                return Result.Failure<PaymentTemplateResponse>(DomainError.Validation(
                    "Transactions.CategoryNotFound",
                    $"Transaction category '{normalizedCode}' does not exist."));
            }
        }

        var templateResult = PaymentTemplate.Create(
            clientId,
            request.Name,
            request.ToIban,
            request.DefaultAmount,
            category?.Id,
            request.Description,
            dateTimeProvider.UtcNow);

        if (templateResult.IsFailure)
        {
            return Result.Failure<PaymentTemplateResponse>(templateResult.Error);
        }

        var template = templateResult.Value;
        await templateRepository.AddAsync(template, cancellationToken);
        await templateRepository.SaveChangesAsync(cancellationToken);

        return Result.Success(MapToResponse(template, category?.Code));
    }

    public async Task<Result> DeleteTemplateAsync(
        Guid templateId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientsApi.IsActiveClientAsync(clientId, cancellationToken))
        {
            return Result.Failure(DomainError.Forbidden(
                "Clients.Inactive",
                "Client account is not active."));
        }

        var template = await templateRepository.GetByIdAsync(templateId, cancellationToken);
        if (template is null)
        {
            return Result.Failure(DomainError.NotFound(
                "Transactions.TemplateNotFound",
                "Payment template was not found."));
        }

        if (!currentUser.IsAdmin && template.ClientId != clientId)
        {
            return Result.Failure(DomainError.Forbidden(
                "Transactions.Forbidden",
                "You do not own this payment template."));
        }

        templateRepository.Remove(template);
        await templateRepository.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<TransactionResponse>> ExecuteTemplateAsync(
        Guid templateId,
        ExecutePaymentTemplateRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<TransactionResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var template = await templateRepository.GetByIdAsync(templateId, cancellationToken);
        if (template is null)
        {
            return Result.Failure<TransactionResponse>(DomainError.NotFound(
                "Transactions.TemplateNotFound",
                "Payment template was not found."));
        }

        if (template.ClientId != clientId)
        {
            return Result.Failure<TransactionResponse>(DomainError.Forbidden(
                "Transactions.Forbidden",
                "You do not own this payment template."));
        }

        var amount = request.Amount ?? template.DefaultAmount;
        if (!amount.HasValue)
        {
            return Result.Failure<TransactionResponse>(DomainError.Validation(
                "Transactions.TemplateAmountRequired",
                "Amount is required when the template has no default amount."));
        }

        string? categoryCode = null;
        if (template.CategoryId.HasValue)
        {
            var map = await categoryRepository.GetCodeMapByIdsAsync([template.CategoryId.Value], cancellationToken);
            map.TryGetValue(template.CategoryId.Value, out categoryCode);
        }

        var transferRequest = new CreateTransferRequest(
            request.FromAccountId,
            template.ToIban,
            amount.Value,
            string.IsNullOrWhiteSpace(request.Description) ? template.Description : request.Description,
            categoryCode);

        return await transfersService.CreateTransferInternalAsync(
            transferRequest,
            idempotencyKey,
            TransactionType.TemplateTransfer,
            cancellationToken);
    }

    private static PaymentTemplateResponse MapToResponse(PaymentTemplate template, string? categoryCode) =>
        new(
            template.Id,
            template.Name,
            template.ToIban,
            template.DefaultAmount,
            template.Description,
            categoryCode,
            template.CreatedAtUtc);
}
