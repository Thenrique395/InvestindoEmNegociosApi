using FluentAssertions;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Infrastructure.Data;
using InvestindoEmNegocio.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace InvestindoEmNegocio.Tests;

/// <summary>
/// COR-3 (antiga F03): editar um plano com parcelas já pagas preserva o histórico e gera SÓ o
/// que ainda é devido. Antes, a programação inteira era regerada além das preservadas.
/// </summary>
public class PlanUpdateRegenerationSqliteIntegrationTests : IAsyncLifetime
{
    private sealed class EspacoFixo(Guid id) : ICurrentSpaceAccessor
    {
        public Guid? SpaceId => id;
        public Guid RequireSpaceId() => id;
    }

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private DbContextOptions<InvestDbContext> _options = null!;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _spaceId = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _conn.OpenAsync();
        _options = new DbContextOptionsBuilder<InvestDbContext>().UseSqlite(_conn).Options;
        await using var db = new InvestDbContext(_options);
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync() => await _conn.DisposeAsync();

    private PlansService Sut(InvestDbContext db)
    {
        var acessor = new EspacoFixo(_spaceId);
        return new PlansService(
            new MoneyPlanRepository(db, acessor),
            new MoneyInstallmentRepository(db, acessor),
            new MoneyPaymentRepository(db, acessor),
            new AccountTransactionRepository(db, acessor),
            new CardRepository(db, acessor),
            new CategoryRepository(db),
            acessor,
            Mock.Of<IPlanHistoryService>(),
            NullLogger<PlansService>.Instance);
    }

    private async Task<Guid> CriarAsync(CreatePlanRequest request)
    {
        await using var db = new InvestDbContext(_options);
        return (await Sut(db).CreateAsync(_userId, request)).Id;
    }

    private async Task PagarAsync(Guid planId, params int[] numeros)
    {
        await using var db = new InvestDbContext(_options);
        foreach (var parcela in db.MoneyInstallments.Where(i => i.PlanId == planId).ToList().Where(i => numeros.Contains(i.InstallmentNo)))
        {
            db.MoneyPayments.Add(new MoneyPayment(parcela.Id, _userId, _spaceId, DateTime.UtcNow, parcela.Amount));
            parcela.RefreshPaymentStatus(parcela.Amount);
        }
        await db.SaveChangesAsync();
    }

    private async Task EditarAsync(Guid planId, CreatePlanRequest request)
    {
        await using var db = new InvestDbContext(_options);
        (await Sut(db).UpdateAsync(_userId, planId, request)).Should().NotBeNull();
    }

    private List<MoneyInstallment> Parcelas(Guid planId)
    {
        using var db = new InvestDbContext(_options);
        return db.MoneyInstallments.Where(i => i.PlanId == planId).ToList().OrderBy(i => i.InstallmentNo).ToList();
    }

    [Fact]
    public async Task Parcelado_De_12_Com_3_Pagas_Continua_Com_12_Parcelas_Ao_Editar_Valor()
    {
        var inicio = new DateOnly(2026, 1, 10);
        var planId = await CriarAsync(new CreatePlanRequest(MoneyType.Expense, "Curso", 100m, ScheduleType.Installments, inicio, InstallmentsCount: 12));
        await PagarAsync(planId, 1, 2, 3);

        await EditarAsync(planId, new CreatePlanRequest(MoneyType.Expense, "Curso", 120m, ScheduleType.Installments, inicio, InstallmentsCount: 12));

        var parcelas = Parcelas(planId);
        parcelas.Should().HaveCount(12, "antes da correção ficavam 15 (3 pagas + 12 novas)");
        parcelas.Select(i => i.InstallmentNo).Should().Equal(Enumerable.Range(1, 12));
        parcelas.Where(i => i.InstallmentNo <= 3).Should().OnlyContain(i => i.Status == InstallmentStatus.Paid && i.Amount == 100m,
            "as pagas não mudam de valor nem de status");
        parcelas.Where(i => i.InstallmentNo > 3).Should().OnlyContain(i => i.Status == InstallmentStatus.Open && i.Amount == 120m);
        parcelas.Single(i => i.InstallmentNo == 4).DueDate.Should().Be(inicio.AddMonths(3), "a parcela 4/12 continua no 4º mês");
    }

    [Fact]
    public async Task Recorrencia_Com_Janeiro_Recebido_Nao_Ganha_Outro_Janeiro_Ao_Editar_Valor()
    {
        var inicio = new DateOnly(2026, 1, 5);
        var planId = await CriarAsync(new CreatePlanRequest(MoneyType.Income, "Salário", 5000m, ScheduleType.Recurring, inicio, FrequencyType.Monthly));
        await PagarAsync(planId, 1);

        await EditarAsync(planId, new CreatePlanRequest(MoneyType.Income, "Salário", 5500m, ScheduleType.Recurring, inicio, FrequencyType.Monthly));

        var parcelas = Parcelas(planId);
        parcelas.Count(i => i.DueDate.Year == 2026 && i.DueDate.Month == 1).Should().Be(1,
            "janeiro já recebido não pode virar uma segunda obrigação em aberto");
        parcelas.Should().HaveCount(PlansService.RecurringHorizonMonths, "o horizonte continua o mesmo: 1 preservada + 59 novas");
        parcelas.GroupBy(i => (i.DueDate.Year, i.DueDate.Month)).Should().OnlyContain(g => g.Count() == 1, "um lançamento por mês");
        parcelas.Select(i => i.InstallmentNo).Should().OnlyHaveUniqueItems();
        parcelas.Single(i => i.Status == InstallmentStatus.Paid).Amount.Should().Be(5000m);
    }

    [Fact]
    public async Task Despesa_A_Vista_Paga_Nao_Ganha_Outra_Parcela_Ao_Editar_Nome()
    {
        var data = new DateOnly(2026, 3, 15);
        var planId = await CriarAsync(new CreatePlanRequest(MoneyType.Expense, "Mercdo", 250m, ScheduleType.OneTime, data, InstallmentsCount: 1));
        await PagarAsync(planId, 1);

        await EditarAsync(planId, new CreatePlanRequest(MoneyType.Expense, "Mercado", 250m, ScheduleType.OneTime, data, InstallmentsCount: 1));

        var parcelas = Parcelas(planId);
        parcelas.Should().ContainSingle("corrigir o nome não pode criar uma segunda despesa em aberto");
        parcelas[0].Status.Should().Be(InstallmentStatus.Paid);
    }

    [Fact]
    public async Task Despesa_A_Vista_Em_Aberto_Continua_Sendo_Regerada_Com_O_Novo_Valor()
    {
        var data = new DateOnly(2026, 3, 15);
        var planId = await CriarAsync(new CreatePlanRequest(MoneyType.Expense, "Luz", 180m, ScheduleType.OneTime, data, InstallmentsCount: 1));

        await EditarAsync(planId, new CreatePlanRequest(MoneyType.Expense, "Luz", 210m, ScheduleType.OneTime, data, InstallmentsCount: 1));

        var parcelas = Parcelas(planId);
        parcelas.Should().ContainSingle();
        parcelas[0].Amount.Should().Be(210m);
        parcelas[0].Status.Should().Be(InstallmentStatus.Open);
    }

    [Fact]
    public async Task Reduzir_Parcelas_Nao_Apaga_As_Ja_Pagas()
    {
        var inicio = new DateOnly(2026, 1, 10);
        var planId = await CriarAsync(new CreatePlanRequest(MoneyType.Expense, "Móvel", 100m, ScheduleType.Installments, inicio, InstallmentsCount: 6));
        await PagarAsync(planId, 1, 2);

        await EditarAsync(planId, new CreatePlanRequest(MoneyType.Expense, "Móvel", 100m, ScheduleType.Installments, inicio, InstallmentsCount: 4));

        var parcelas = Parcelas(planId);
        parcelas.Select(i => i.InstallmentNo).Should().Equal(1, 2, 3, 4);
        parcelas.Count(i => i.Status == InstallmentStatus.Paid).Should().Be(2);
    }
}
