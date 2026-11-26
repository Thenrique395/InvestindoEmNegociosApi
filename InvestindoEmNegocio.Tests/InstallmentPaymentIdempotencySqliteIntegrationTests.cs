using FluentAssertions;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Repositories;
using InvestindoEmNegocio.Infrastructure.Data;
using InvestindoEmNegocio.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace InvestindoEmNegocio.Tests;

/// <summary>
/// COR-2b no banco: "marcar como paga" repetido com a mesma chave grava UM pagamento e UMA
/// movimentação; o índice único barra uma segunda linha com a mesma chave.
/// </summary>
public class InstallmentPaymentIdempotencySqliteIntegrationTests
{
    private sealed class EspacoFixo(Guid id) : ICurrentSpaceAccessor
    {
        public Guid? SpaceId => id;
        public Guid RequireSpaceId() => id;
    }

    private static InstallmentsService Sut(InvestDbContext db, Guid spaceId, User user)
    {
        var acessor = new EspacoFixo(spaceId);
        var users = new Mock<IUserRepository>();
        users.Setup(x => x.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(user);
        return new InstallmentsService(
            new MoneyInstallmentRepository(db, acessor),
            new MoneyPaymentRepository(db, acessor),
            new MoneyPlanRepository(db, acessor),
            users.Object,
            new AccountRepository(db, acessor),
            new AccountTransactionRepository(db, acessor),
            Mock.Of<IReceiptStorageService>(),
            Mock.Of<IPlanHistoryService>(),
            NullLogger<InstallmentsService>.Instance);
    }

    [Fact]
    public async Task Repetir_Pagamento_Com_Mesma_Chave_Grava_Uma_Vez()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestDbContext>().UseSqlite(conn).Options;

        var user = new User("Teste", "teste@local", BCrypt.Net.BCrypt.HashPassword("Password123!"));
        user.SetRole(UserRole.Intermediate);
        var spaceId = Guid.NewGuid();
        Guid installmentId, accountId;

        await using (var db = new InvestDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            var conta = new Account(user.Id, spaceId, "Conta", AccountType.Checking, 0m);
            db.Accounts.Add(conta);
            var plan = new MoneyPlan(user.Id, spaceId, MoneyType.Expense, "Luz", 1000m, ScheduleType.OneTime, new DateOnly(2026, 1, 10));
            db.MoneyPlans.Add(plan);
            await db.SaveChangesAsync();
            var parcela = new MoneyInstallment(plan.Id, user.Id, spaceId, 1, new DateOnly(2026, 1, 10), 1000m);
            db.MoneyInstallments.Add(parcela);
            await db.SaveChangesAsync();
            installmentId = parcela.Id;
            accountId = conta.Id;
        }

        var request = new PaymentRequest(DateTime.UtcNow, 1000m, AccountId: accountId, PayRemaining: true, IdempotencyKey: "clique-1");
        await using (var db = new InvestDbContext(options))
            (await Sut(db, spaceId, user).PayAsync(user.Id, installmentId, request)).Should().BeTrue();
        await using (var db = new InvestDbContext(options))
            (await Sut(db, spaceId, user).PayAsync(user.Id, installmentId, request)).Should().BeTrue(
                "a repetição é sucesso, não erro de 'já paga'");

        await using (var db = new InvestDbContext(options))
        {
            db.MoneyPayments.Count(p => p.InstallmentId == installmentId).Should().Be(1);
            db.AccountTransactions.Count(t => t.AccountId == accountId).Should().Be(1, "um único débito na conta");
            db.MoneyInstallments.Single(i => i.Id == installmentId).Status.Should().Be(InstallmentStatus.Paid);
        }
    }

    [Fact]
    public async Task Indice_Unico_Barra_Segunda_Linha_Com_Mesma_Chave()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestDbContext>().UseSqlite(conn).Options;
        var userId = Guid.NewGuid();
        var spaceId = Guid.NewGuid();

        await using var db = new InvestDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var plan = new MoneyPlan(userId, spaceId, MoneyType.Expense, "Luz", 100m, ScheduleType.OneTime, new DateOnly(2026, 1, 10));
        db.MoneyPlans.Add(plan);
        await db.SaveChangesAsync();
        var parcela = new MoneyInstallment(plan.Id, userId, spaceId, 1, new DateOnly(2026, 1, 10), 100m);
        db.MoneyInstallments.Add(parcela);
        await db.SaveChangesAsync();

        db.MoneyPayments.Add(new MoneyPayment(parcela.Id, userId, spaceId, DateTime.UtcNow, 50m, idempotencyKey: "dup"));
        db.MoneyPayments.Add(new MoneyPayment(parcela.Id, userId, spaceId, DateTime.UtcNow, 50m, idempotencyKey: "dup"));
        var act = async () => await db.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Pagamentos_Sem_Chave_Continuam_Permitidos()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestDbContext>().UseSqlite(conn).Options;
        var userId = Guid.NewGuid();
        var spaceId = Guid.NewGuid();

        await using var db = new InvestDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var plan = new MoneyPlan(userId, spaceId, MoneyType.Expense, "Luz", 100m, ScheduleType.OneTime, new DateOnly(2026, 1, 10));
        db.MoneyPlans.Add(plan);
        await db.SaveChangesAsync();
        var parcela = new MoneyInstallment(plan.Id, userId, spaceId, 1, new DateOnly(2026, 1, 10), 100m);
        db.MoneyInstallments.Add(parcela);
        await db.SaveChangesAsync();

        // Pagamento + estorno antigos, ambos sem chave: NULL não colide no índice único.
        db.MoneyPayments.Add(new MoneyPayment(parcela.Id, userId, spaceId, DateTime.UtcNow, 100m));
        db.MoneyPayments.Add(new MoneyPayment(parcela.Id, userId, spaceId, DateTime.UtcNow, -100m));
        var act = async () => await db.SaveChangesAsync();

        await act.Should().NotThrowAsync();
    }
}
