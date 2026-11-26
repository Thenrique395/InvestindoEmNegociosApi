using FluentAssertions;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Finance;
using InvestindoEmNegocio.Domain.Repositories;
using InvestindoEmNegocio.Infrastructure.Data;
using InvestindoEmNegocio.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Moq;

namespace InvestindoEmNegocio.Tests;

/// <summary>
/// COR-5: "quanto sobra" tem uma regra só. O saldo real do dashboard e a projeção de caixa devem dar
/// o mesmo número para o mesmo cenário. Antes, cada motor tratava atrasado, parcial e antecipada
/// do seu jeito (neste cenário davam 350 e 250).
/// </summary>
public class OpenObligationsConsistencyTests
{
    private sealed class EspacoFixo(Guid id) : ICurrentSpaceAccessor
    {
        public Guid? SpaceId => id;
        public Guid RequireSpaceId() => id;
    }

    [Fact]
    public void Regra_De_Dominio()
    {
        OpenObligations.IsOutstanding(InstallmentStatus.Open).Should().BeTrue();
        OpenObligations.IsOutstanding(InstallmentStatus.PartiallyPaid).Should().BeTrue();
        OpenObligations.IsOutstanding(InstallmentStatus.Anticipated).Should().BeTrue("antecipar não paga");
        OpenObligations.IsOutstanding(InstallmentStatus.Paid).Should().BeFalse();
        OpenObligations.IsOutstanding(InstallmentStatus.Canceled).Should().BeFalse();
        OpenObligations.Remaining(400m, 150m).Should().Be(250m);
        OpenObligations.Remaining(400m, 0m).Should().Be(400m, "pago e estornado: líquido zero");
        OpenObligations.Remaining(100m, 120m).Should().Be(0m);
    }

    [Fact]
    public async Task Saldo_Real_E_Projecao_Dao_O_Mesmo_Resultado()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestDbContext>().UseSqlite(conn).Options;

        var userId = Guid.NewGuid();
        var spaceId = Guid.NewGuid();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var monthEnd = new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));

        await using (var db = new InvestDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            var conta = new Account(userId, spaceId, "Conta", AccountType.Checking, 1000m);
            db.Accounts.Add(conta);
            var despesas = new MoneyPlan(userId, spaceId, MoneyType.Expense, "Despesas", 1m, ScheduleType.OneTime, today);
            var receitas = new MoneyPlan(userId, spaceId, MoneyType.Income, "Receitas", 1m, ScheduleType.OneTime, today);
            db.MoneyPlans.AddRange(despesas, receitas);
            await db.SaveChangesAsync();

            // A: 300 atrasada do mês passado, em aberto.
            db.MoneyInstallments.Add(new MoneyInstallment(despesas.Id, userId, spaceId, 1, today.AddMonths(-1), 300m));

            // B: 400 com 150 já pagos (o débito de 150 já saiu da conta).
            var parcial = new MoneyInstallment(despesas.Id, userId, spaceId, 2, monthEnd, 400m);
            parcial.RefreshPaymentStatus(150m);
            db.MoneyInstallments.Add(parcial);

            // C: 200 do mês que vem, antecipada para este mês (não paga).
            var antecipada = new MoneyInstallment(despesas.Id, userId, spaceId, 3, monthEnd.AddMonths(1), 200m);
            antecipada.Anticipate(monthEnd, today);
            db.MoneyInstallments.Add(antecipada);

            // D: receita de 500 com 200 já recebidos (o crédito já entrou na conta).
            var receitaParcial = new MoneyInstallment(receitas.Id, userId, spaceId, 1, monthEnd, 500m);
            receitaParcial.RefreshPaymentStatus(200m);
            db.MoneyInstallments.Add(receitaParcial);

            // E: despesa paga, não entra em nada.
            var paga = new MoneyInstallment(despesas.Id, userId, spaceId, 4, monthEnd, 999m);
            paga.RefreshPaymentStatus(999m);
            db.MoneyInstallments.Add(paga);
            await db.SaveChangesAsync();

            db.MoneyPayments.Add(new MoneyPayment(parcial.Id, userId, spaceId, DateTime.UtcNow, 150m, accountId: conta.Id));
            db.MoneyPayments.Add(new MoneyPayment(receitaParcial.Id, userId, spaceId, DateTime.UtcNow, 200m, accountId: conta.Id));
            db.MoneyPayments.Add(new MoneyPayment(paga.Id, userId, spaceId, DateTime.UtcNow, 999m));
            db.AccountTransactions.Add(new AccountTransaction(conta.Id, userId, spaceId, DateTime.UtcNow, AccountTransactionKind.Debit, 150m, "Pagamento B"));
            db.AccountTransactions.Add(new AccountTransaction(conta.Id, userId, spaceId, DateTime.UtcNow, AccountTransactionKind.Credit, 200m, "Recebimento D"));
            await db.SaveChangesAsync();
        }

        // F: parcela de empréstimo de 100 em aberto no mês.
        var emprestimos = new Mock<ILoanInstallmentRepository>();
        emprestimos.Setup(x => x.ListByUserAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new LoanInstallment(Guid.NewGuid(), userId, 1, monthEnd, 100m, 90m, 10m, 100m, 0m)]);

        await using var ctx = new InvestDbContext(options);
        var acessor = new EspacoFixo(spaceId);
        var accounts = new AccountRepository(ctx, acessor);
        var transactions = new AccountTransactionRepository(ctx, acessor);
        var installments = new MoneyInstallmentRepository(ctx, acessor);
        var payments = new MoneyPaymentRepository(ctx, acessor);
        var reader = new OpenObligationsReader(installments, payments, emprestimos.Object);

        var projecao = await new CashflowProjectionEngine(accounts, transactions, reader).ProjectAsync(userId, "month", today);

        var analytics = new AccountAnalyticsService(
            accounts, transactions, installments, payments,
            Mock.Of<IMoneyPlanRepository>(), Mock.Of<ICardRepository>(), Mock.Of<ICategoryRepository>(),
            Mock.Of<ILoanContractRepository>(), emprestimos.Object,
            Mock.Of<IInvestmentPositionQueryService>(), Mock.Of<IInvestmentMarketEnrichmentService>(),
            Mock.Of<ICashflowProjectionEngine>(), Mock.Of<IRiskBotService>(), Mock.Of<IInsightEngineService>(),
            Mock.Of<IRecommendationEngineService>(), new MemoryCache(new MemoryCacheOptions()), acessor);
        var saldoReal = await analytics.GetRealAvailableBalanceAsync(userId, "month", today);

        // Saldo em conta: 1000 − 150 + 200 = 1050.
        // Devido: A 300 + B 250 (falta) + C 200 + F 100 = 850. A receber: D 300 (falta).
        saldoReal.ActiveAccountsBalance.Should().Be(1050m);
        saldoReal.PendingExpensesAmount.Should().Be(850m);
        saldoReal.PendingIncomesAmount.Should().Be(300m);
        saldoReal.OverdueExpensesAmount.Should().Be(300m, "o atrasado do mês passado não some quando o mês vira");
        saldoReal.RealAvailableBalance.Should().Be(200m);
        saldoReal.ProjectedAvailableBalance.Should().Be(500m);

        projecao.OpeningBalance.Should().Be(1050m);
        projecao.ProjectedClosingBalance.Should().Be(saldoReal.ProjectedAvailableBalance,
            "dashboard e projeção respondem a mesma pergunta: quanto sobra no fim do mês");
    }
}
