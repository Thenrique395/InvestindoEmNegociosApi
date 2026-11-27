using FluentAssertions;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace InvestindoEmNegocio.Tests;

public class BankStatementImportEngineTests
{
    [Fact]
    public async Task ImportAsync_Should_Skip_Duplicate_Transactions_When_Enabled()
    {
        var userId = Guid.NewGuid();
        var spaceId = Guid.NewGuid();
        var account = new Account(userId, spaceId, "Conta", AccountType.Checking, 0);
        var accountId = account.Id;

        var accountRepository = new Mock<IAccountRepository>();
        accountRepository.Setup(x => x.GetByIdAsync(accountId, userId, It.IsAny<CancellationToken>())).ReturnsAsync(account);

        var captured = new List<AccountTransaction>();
        var transactionRepository = new Mock<IAccountTransactionRepository>();
        transactionRepository
            .Setup(x => x.ListBySourceAsync(userId, "BankStatementImport", It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, string _, IEnumerable<Guid> ids, CancellationToken _) =>
            {
                var duplicate = ids.First();
                return [new AccountTransaction(accountId, userId, spaceId, DateTime.UtcNow, AccountTransactionKind.Debit, 10m, "Existente", "BankStatementImport", duplicate)];
            });
        transactionRepository
            .Setup(x => x.AddAsync(It.IsAny<AccountTransaction>(), It.IsAny<CancellationToken>()))
            .Callback<AccountTransaction, CancellationToken>((tx, _) => captured.Add(tx))
            .Returns(Task.CompletedTask);
        var categorizationService = new Mock<ICategorizationService>();
        categorizationService
            .Setup(x => x.SuggestAsync(It.IsAny<Guid>(), It.IsAny<MoneyType>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CategorizationSuggestionDto?)null);
        categorizationService
            .Setup(x => x.LearnAsync(It.IsAny<Guid>(), It.IsAny<MoneyType>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var recurrenceDetectorService = new Mock<IRecurrenceDetectorService>();
        recurrenceDetectorService
            .Setup(x => x.SuggestAsync(It.IsAny<Guid>(), It.IsAny<MoneyType>(), It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((RecurrenceSuggestionDto?)null);

        var sut = new BankStatementImportEngine(
            accountRepository.Object,
            transactionRepository.Object,
            new ImportIdentityEngine(),
            categorizationService.Object,
            recurrenceDetectorService.Object,
            NullLogger<BankStatementImportEngine>.Instance);

        var result = await sut.ImportAsync(userId, new BankStatementImportRequest(
            accountId,
            true,
            [
                new BankStatementImportItemDto("2026-03-01T00:00:00Z", 10m, AccountTransactionKind.Debit, "Padaria", null, "1", "DEBIT", null),
                new BankStatementImportItemDto("2026-03-02T00:00:00Z", 20m, AccountTransactionKind.Credit, "Salário", null, "2", "CREDIT", null)
            ]), CancellationToken.None);

        result.Created.Should().Be(1);
        result.Skipped.Should().Be(1);
        captured.Should().HaveCount(1);
        captured[0].Description.Should().Be("Salário");
    }

    [Fact]
    public async Task ImportAsync_Should_Keep_Identical_Purchases_And_Not_Duplicate_On_Reimport()
    {
        // Duas compras iguais no mesmo dia, sem id externo, são compras diferentes. Antes a 2ª
        // virava "duplicada" e sumia do saldo (achado pela bateria contra a API real).
        var userId = Guid.NewGuid();
        var account = new Account(userId, Guid.NewGuid(), "Conta", AccountType.Checking, 0);
        var accountRepository = new Mock<IAccountRepository>();
        accountRepository.Setup(x => x.GetByIdAsync(account.Id, userId, It.IsAny<CancellationToken>())).ReturnsAsync(account);

        var gravadas = new List<AccountTransaction>();
        var transactionRepository = new Mock<IAccountTransactionRepository>();
        transactionRepository
            .Setup(x => x.ListBySourceAsync(userId, "BankStatementImport", It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, string _, IEnumerable<Guid> ids, CancellationToken _) =>
                gravadas.Where(t => t.SourceId.HasValue && ids.Contains(t.SourceId.Value)).ToList());
        transactionRepository
            .Setup(x => x.AddAsync(It.IsAny<AccountTransaction>(), It.IsAny<CancellationToken>()))
            .Callback<AccountTransaction, CancellationToken>((tx, _) => gravadas.Add(tx))
            .Returns(Task.CompletedTask);

        var sut = new BankStatementImportEngine(
            accountRepository.Object, transactionRepository.Object, new ImportIdentityEngine(),
            Mock.Of<ICategorizationService>(), Mock.Of<IRecurrenceDetectorService>(),
            NullLogger<BankStatementImportEngine>.Instance);
        var extrato = new BankStatementImportRequest(account.Id, true,
        [
            new BankStatementImportItemDto("2026-11-06T00:00:00Z", 250.35m, AccountTransactionKind.Debit, "Mercado", null, null, null),
            new BankStatementImportItemDto("2026-11-06T00:00:00Z", 250.35m, AccountTransactionKind.Debit, "Mercado", null, null, null),
            new BankStatementImportItemDto("2026-11-05T00:00:00Z", 3000m, AccountTransactionKind.Credit, "Salario", null, null, null)
        ]);

        var primeira = await sut.ImportAsync(userId, extrato, CancellationToken.None);
        var segunda = await sut.ImportAsync(userId, extrato, CancellationToken.None);

        primeira.Created.Should().Be(3);
        primeira.Skipped.Should().Be(0);
        segunda.Created.Should().Be(0, "reimportar o mesmo arquivo não pode duplicar");
        segunda.Skipped.Should().Be(3);
        gravadas.Select(t => t.SourceId).Distinct().Should().HaveCount(3);
    }
}
