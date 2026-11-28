using FluentAssertions;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Repositories;
using InvestindoEmNegocio.Infrastructure.Data;
using InvestindoEmNegocio.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Moq;

namespace InvestindoEmNegocio.Tests;

/// <summary>
/// Recorrência futura não é dívida. Antes, um streaming de 39,90 com 60 meses gerados entrava como
/// 2.394 em "outras obrigações" e reduzia o patrimônio (achado pela bateria, parte J).
/// </summary>
public class DebtSummaryRecurringTests
{
    private sealed class EspacoFixo(Guid id) : ICurrentSpaceAccessor
    {
        public Guid? SpaceId => id;
        public Guid RequireSpaceId() => id;
    }

    private static ILoanContractRepository LoansVazios()
    {
        var mock = new Mock<ILoanContractRepository>();
        mock.Setup(x => x.ListByUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        return mock.Object;
    }

    private static ILoanInstallmentRepository ParcelasDeEmprestimoVazias()
    {
        var mock = new Mock<ILoanInstallmentRepository>();
        mock.Setup(x => x.ListByUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        return mock.Object;
    }

    [Fact]
    public async Task Dividas_Contam_So_O_Mes_Corrente_Da_Recorrencia_E_A_Compra_Parcelada_Inteira()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestDbContext>().UseSqlite(conn).Options;
        var userId = Guid.NewGuid();
        var spaceId = Guid.NewGuid();
        var hoje = DateOnly.FromDateTime(DateTime.UtcNow);
        var inicioMes = new DateOnly(hoje.Year, hoje.Month, 1);

        await using (var db = new InvestDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            var streaming = new MoneyPlan(userId, spaceId, MoneyType.Expense, "Streaming", 39.90m, ScheduleType.Recurring, inicioMes, FrequencyType.Monthly);
            var notebook = new MoneyPlan(userId, spaceId, MoneyType.Expense, "Notebook", 500m, ScheduleType.Installments, inicioMes, installmentsCount: 4);
            var ipva = new MoneyPlan(userId, spaceId, MoneyType.Expense, "IPVA", 1200m, ScheduleType.OneTime, inicioMes.AddMonths(3));
            db.MoneyPlans.AddRange(streaming, notebook, ipva);
            await db.SaveChangesAsync();
            for (var i = 0; i < 60; i++)
                db.MoneyInstallments.Add(new MoneyInstallment(streaming.Id, userId, spaceId, i + 1, inicioMes.AddMonths(i), 39.90m));
            for (var i = 0; i < 4; i++)
                db.MoneyInstallments.Add(new MoneyInstallment(notebook.Id, userId, spaceId, i + 1, inicioMes.AddMonths(i), 500m));
            db.MoneyInstallments.Add(new MoneyInstallment(ipva.Id, userId, spaceId, 1, inicioMes.AddMonths(3), 1200m));
            await db.SaveChangesAsync();
        }

        await using var ctx = new InvestDbContext(options);
        var acessor = new EspacoFixo(spaceId);
        var installments = new MoneyInstallmentRepository(ctx, acessor);
        var sut = new AccountAnalyticsService(
            new AccountRepository(ctx, acessor), new AccountTransactionRepository(ctx, acessor), installments, new MoneyPaymentRepository(ctx, acessor),
            new MoneyPlanRepository(ctx, acessor), new CardRepository(ctx, acessor), Mock.Of<ICategoryRepository>(),
            LoansVazios(), ParcelasDeEmprestimoVazias(),
            Mock.Of<IInvestmentPositionQueryService>(), Mock.Of<IInvestmentMarketEnrichmentService>(),
            Mock.Of<ICashflowProjectionEngine>(), Mock.Of<IRiskBotService>(), Mock.Of<IInsightEngineService>(),
            Mock.Of<IRecommendationEngineService>(), new MemoryCache(new MemoryCacheOptions()), acessor);

        var dividas = await sut.GetDebtSummaryAsync(userId);

        // 1 mês de streaming + 4 parcelas do notebook + o IPVA futuro.
        dividas.TotalDebt.Should().Be(39.90m + 2000m + 1200m);
    }
}
