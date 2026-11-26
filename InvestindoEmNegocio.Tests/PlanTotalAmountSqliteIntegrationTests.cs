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
/// COR-1 de ponta a ponta no banco: compra de 100,00 em 3x no cartão grava 33,34 + 33,33 + 33,33,
/// cada parcela na sua fatura, e a soma bate com o total digitado.
/// </summary>
public class PlanTotalAmountSqliteIntegrationTests
{
    private sealed class EspacoFixo(Guid id) : ICurrentSpaceAccessor
    {
        public Guid? SpaceId => id;
        public Guid RequireSpaceId() => id;
    }

    [Fact]
    public async Task Compra_Parcelada_No_Cartao_Grava_Total_Exato_No_Banco()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestDbContext>().UseSqlite(conn).Options;

        var userId = Guid.NewGuid();
        var spaceId = Guid.NewGuid();
        Guid cardId;

        await using (var db = new InvestDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.CardBrands.Add(new CardBrand(1, "Visa", "visa"));
            var card = new Card(userId, spaceId, 1, null, "Nubank", "1234", null, 5000m, statementCloseDay: 3, dueDay: 10);
            db.Cards.Add(card);
            await db.SaveChangesAsync();
            cardId = card.Id;
        }

        Guid planId;
        await using (var db = new InvestDbContext(options))
        {
            var acessor = new EspacoFixo(spaceId);
            var sut = new PlansService(
                new MoneyPlanRepository(db, acessor),
                new MoneyInstallmentRepository(db, acessor),
                new MoneyPaymentRepository(db, acessor),
                new AccountTransactionRepository(db, acessor),
                new CardRepository(db, acessor),
                new CategoryRepository(db),
                acessor,
                Mock.Of<IPlanHistoryService>(),
                NullLogger<PlansService>.Instance);

            var plan = await sut.CreateAsync(userId, new CreatePlanRequest(
                MoneyType.Expense, "Fone", 33.33m, ScheduleType.Installments, new DateOnly(2026, 1, 10),
                InstallmentsCount: 3, CardId: cardId, TotalAmount: 100m));
            planId = plan.Id;
        }

        await using (var db = new InvestDbContext(options))
        {
            var parcelas = db.MoneyInstallments.Where(i => i.PlanId == planId).ToList()
                .OrderBy(i => i.InstallmentNo).ToList();

            parcelas.Select(i => i.Amount).Should().Equal(33.34m, 33.33m, 33.33m);
            parcelas.Sum(i => i.Amount).Should().Be(100m, "a soma das parcelas é o total digitado");
            parcelas.Select(i => (i.StatementYear, i.StatementMonth)).Should().OnlyHaveUniqueItems(
                "cada parcela cai numa fatura diferente");
            db.MoneyPlans.Single(p => p.Id == planId).Amount.Should().Be(33.33m);
        }
    }
}
