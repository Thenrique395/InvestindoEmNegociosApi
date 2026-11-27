using System.Globalization;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.Extensions.Logging;

namespace InvestindoEmNegocio.Application.Services;

public sealed class BankStatementImportEngine(
    IAccountRepository accountRepository,
    IAccountTransactionRepository accountTransactionRepository,
    IImportIdentityEngine importIdentityEngine,
    ICategorizationService categorizationService,
    IRecurrenceDetectorService recurrenceDetectorService,
    ILogger<BankStatementImportEngine> logger) : IBankStatementImportEngine
{
    private const string SourceType = "BankStatementImport";

    public async Task<IReadOnlyList<BankStatementPreviewItemDto>> BuildPreviewAsync(
        Guid userId,
        Guid? accountId,
        IReadOnlyList<BankStatementImportItemDto> items,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
            return [];

        List<Guid>? sourceIds = null;
        var duplicateIds = new HashSet<Guid>();
        if (accountId.HasValue)
        {
            var account = await accountRepository.GetByIdAsync(accountId.Value, userId, cancellationToken)
                ?? throw new InvalidOperationException("Conta selecionada não encontrada.");
            // Mesma identidade da importação (normalizada e com as repetições numeradas).
            sourceIds = BuildSourceIds(account.Id, userId, items.Select(NormalizeItem).ToList());
            duplicateIds = await LoadExistingSourceIdsAsync(userId, sourceIds, cancellationToken);
        }

        var preview = new List<BankStatementPreviewItemDto>(items.Count);
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var sourceId = sourceIds?[index] ?? Guid.Empty;
            var suggestion = item.Kind == Domain.Enums.AccountTransactionKind.Debit
                ? await categorizationService.SuggestAsync(userId, Domain.Enums.MoneyType.Expense, item.Description, cancellationToken)
                : await categorizationService.SuggestAsync(userId, Domain.Enums.MoneyType.Income, item.Description, cancellationToken);
            var occurredAt = ParseOccurredAt(item.PostedAt);
            var recurrence = item.Kind == Domain.Enums.AccountTransactionKind.Debit
                ? await recurrenceDetectorService.SuggestAsync(userId, Domain.Enums.MoneyType.Expense, item.Description, item.Amount, occurredAt, cancellationToken)
                : await recurrenceDetectorService.SuggestAsync(userId, Domain.Enums.MoneyType.Income, item.Description, item.Amount, occurredAt, cancellationToken);
            preview.Add(new BankStatementPreviewItemDto(
                item.PostedAt,
                item.Amount,
                item.Kind,
                item.Description,
                item.Memo,
                item.ExternalId,
                item.Type,
                accountId.HasValue && duplicateIds.Contains(sourceId),
                suggestion,
                recurrence));
        }

        return preview;
    }

    public async Task<BankStatementImportResultResponse> ImportAsync(
        Guid userId,
        BankStatementImportRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Items is null || request.Items.Count == 0)
            throw new ArgumentException("Nenhuma movimentação foi enviada para importação.");

        var account = await accountRepository.GetByIdAsync(request.AccountId, userId, cancellationToken);
        if (account is null)
            throw new InvalidOperationException("Conta selecionada não encontrada.");
        if (!account.IsActive)
            throw new InvalidOperationException("Conta selecionada está inativa.");

        var normalizedItems = request.Items.Select(NormalizeItem).ToList();
        var sourceIds = BuildSourceIds(account.Id, userId, normalizedItems);
        var existingSourceIds = await LoadExistingSourceIdsAsync(userId, sourceIds, cancellationToken);
        var created = 0;
        var skipped = 0;

        for (var index = 0; index < normalizedItems.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var normalized = normalizedItems[index];
            var sourceId = sourceIds[index];
            if (request.SkipDuplicates && existingSourceIds.Contains(sourceId))
            {
                skipped++;
                continue;
            }

            var occurredAt = ParseOccurredAt(normalized.PostedAt);
            await accountTransactionRepository.AddAsync(new AccountTransaction(
                account.Id,
                userId,
                account.SpaceId,
                occurredAt,
                normalized.Kind,
                normalized.Amount,
                normalized.Description,
                SourceType,
                sourceId), cancellationToken);

            if (normalized.CategoryId.HasValue)
            {
                var moneyType = normalized.Kind == Domain.Enums.AccountTransactionKind.Debit
                    ? Domain.Enums.MoneyType.Expense
                    : Domain.Enums.MoneyType.Income;
                await categorizationService.LearnAsync(
                    userId,
                    moneyType,
                    normalized.Description,
                    normalized.CategoryId.Value,
                    cancellationToken);
            }

            existingSourceIds.Add(sourceId);
            created++;
        }

        await accountTransactionRepository.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Importacao de extrato concluida para {UserId}. AccountId={AccountId} Created={Created} Skipped={Skipped}",
            userId,
            account.Id,
            created,
            skipped);

        return new BankStatementImportResultResponse(created, skipped);
    }

    private async Task<HashSet<Guid>> LoadExistingSourceIdsAsync(
        Guid userId,
        IReadOnlyList<Guid> sourceIds,
        CancellationToken cancellationToken)
    {
        if (sourceIds.Count == 0)
            return [];

        var existing = await accountTransactionRepository.ListBySourceAsync(
            userId,
            SourceType,
            sourceIds.Distinct().ToList(),
            cancellationToken) ?? [];

        return existing
            .Where(x => x.SourceId.HasValue)
            .Select(x => x.SourceId!.Value)
            .ToHashSet();
    }

    private BankStatementImportItemDto NormalizeItem(BankStatementImportItemDto item)
    {
        if (string.IsNullOrWhiteSpace(item.PostedAt))
            throw new ArgumentException("Data da movimentação é obrigatória.");
        if (item.Amount <= 0)
            throw new ArgumentException("Valor da movimentação deve ser maior que zero.");
        if (string.IsNullOrWhiteSpace(item.Description))
            throw new ArgumentException("Descrição da movimentação é obrigatória.");

        return item with
        {
            Description = CollapseSpaces(item.Description),
            Memo = string.IsNullOrWhiteSpace(item.Memo) ? null : CollapseSpaces(item.Memo),
            ExternalId = string.IsNullOrWhiteSpace(item.ExternalId) ? null : item.ExternalId.Trim(),
            Type = string.IsNullOrWhiteSpace(item.Type) ? null : item.Type.Trim()
        };
    }

    /// <summary>
    /// Identidade de cada linha do extrato. Duas compras iguais no mesmo dia (mesmo valor e
    /// descrição, sem id externo) são compras diferentes: a 1ª mantém o id de sempre e as
    /// seguintes ganham um id derivado da posição entre as repetidas. Reimportar o mesmo
    /// arquivo gera os mesmos ids e continua sem duplicar.
    /// </summary>
    private List<Guid> BuildSourceIds(Guid accountId, Guid userId, IReadOnlyList<BankStatementImportItemDto> items)
    {
        var ocorrencias = new Dictionary<Guid, int>();
        var ids = new List<Guid>(items.Count);
        foreach (var item in items)
        {
            var baseId = BuildSourceId(accountId, userId, item);
            var n = ocorrencias.GetValueOrDefault(baseId);
            ocorrencias[baseId] = n + 1;
            ids.Add(n == 0 ? baseId : DeriveOccurrenceId(baseId, n));
        }
        return ids;
    }

    private static Guid DeriveOccurrenceId(Guid baseId, int occurrence)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{baseId:N}#{occurrence}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    private Guid BuildSourceId(Guid accountId, Guid userId, BankStatementImportItemDto item)
        => importIdentityEngine.BuildLedgerSourceId(
            accountId,
            userId,
            ParseOccurredAt(item.PostedAt),
            item.Amount,
            item.Kind,
            item.Description,
            item.Memo,
            item.ExternalId,
            item.Type);

    private static DateTime ParseOccurredAt(string postedAt)
    {
        if (DateTime.TryParse(postedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var value))
            return value;
        throw new ArgumentException("Data da movimentação inválida.");
    }

    private static string CollapseSpaces(string value)
        => System.Text.RegularExpressions.Regex.Replace(value.Trim(), "\\s+", " ");
}
