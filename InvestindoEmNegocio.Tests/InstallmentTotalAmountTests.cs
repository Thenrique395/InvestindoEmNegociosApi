using FluentAssertions;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Application.Validation;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Finance;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace InvestindoEmNegocio.Tests;

/// <summary>
/// COR-1 (antiga F01): a compra parcelada é cadastrada pelo valor TOTAL. Antes, a tela mostrava
/// total ÷ parcelas, mas a API replicava o total em cada parcela (1.200 em 3x virava 3.600).
/// </summary>
public class InstallmentTotalAmountTests
{
    [Theory]
    [InlineData(1200, 3, new[] { 400.00, 400.00, 400.00 })]
    [InlineData(100, 3, new[] { 33.34, 33.33, 33.33 })]
    [InlineData(1000, 12, new[] { 83.37, 83.33, 83.33, 83.33, 83.33, 83.33, 83.33, 83.33, 83.33, 83.33, 83.33, 83.33 })]
    [InlineData(0.05, 2, new[] { 0.03, 0.02 })]
    public void Split_Should_Keep_Exact_Total_With_Difference_On_First_Installment(double total, int count, double[] expected)
    {
        var result = InstallmentSplitter.Split((decimal)total, count);

        result.Should().Equal(expected.Select(v => (decimal)v));
        result.Sum().Should().Be((decimal)total);
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(-10, 3)]
    [InlineData(10.001, 2)]
    [InlineData(0.02, 3)]
    [InlineData(100, 0)]
    public void Split_Should_Reject_Invalid_Input(double total, int count)
    {
        var act = () => InstallmentSplitter.Split((decimal)total, count);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task CreateAsync_With_TotalAmount_Should_Split_Total_Across_Installments()
    {
        var installmentRepository = new Mock<IMoneyInstallmentRepository>();
        List<MoneyInstallment>? created = null;
        installmentRepository
            .Setup(x => x.AddRangeAsync(It.IsAny<IEnumerable<MoneyInstallment>>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<MoneyInstallment>, CancellationToken>((items, _) => created = items.ToList())
            .Returns(Task.CompletedTask);
        var sut = BuildSut(installmentRepository);

        var result = await sut.CreateAsync(Guid.NewGuid(), new CreatePlanRequest(
            MoneyType.Expense, "TV", 400m, ScheduleType.Installments, new DateOnly(2026, 1, 10),
            InstallmentsCount: 3, TotalAmount: 1200m));

        created.Should().NotBeNull();
        created!.Select(i => i.Amount).Should().Equal(400m, 400m, 400m);
        created.Sum(i => i.Amount).Should().Be(1200m);
        result.Amount.Should().Be(400m);
    }

    [Fact]
    public async Task CreateAsync_With_TotalAmount_Should_Ignore_Amount_And_Fix_Cents()
    {
        var installmentRepository = new Mock<IMoneyInstallmentRepository>();
        List<MoneyInstallment>? created = null;
        installmentRepository
            .Setup(x => x.AddRangeAsync(It.IsAny<IEnumerable<MoneyInstallment>>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<MoneyInstallment>, CancellationToken>((items, _) => created = items.ToList())
            .Returns(Task.CompletedTask);
        var sut = BuildSut(installmentRepository);

        // O front manda Amount = 33,33 (arredondado) para passar na validação; o que vale é o total.
        await sut.CreateAsync(Guid.NewGuid(), new CreatePlanRequest(
            MoneyType.Expense, "Fone", 33.33m, ScheduleType.Installments, new DateOnly(2026, 1, 10),
            InstallmentsCount: 3, TotalAmount: 100m));

        created!.Select(i => i.Amount).Should().Equal(33.34m, 33.33m, 33.33m);
        created.Select(i => i.InstallmentNo).Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task CreateAsync_Without_TotalAmount_Should_Keep_Monthly_Amount_For_Fixed_Expense()
    {
        // Despesa fixa por N meses (ex.: aluguel 1.500/mês por 12 meses) também usa
        // Schedule = Installments, mas o valor é mensal e NÃO pode ser dividido.
        var installmentRepository = new Mock<IMoneyInstallmentRepository>();
        List<MoneyInstallment>? created = null;
        installmentRepository
            .Setup(x => x.AddRangeAsync(It.IsAny<IEnumerable<MoneyInstallment>>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<MoneyInstallment>, CancellationToken>((items, _) => created = items.ToList())
            .Returns(Task.CompletedTask);
        var sut = BuildSut(installmentRepository);

        await sut.CreateAsync(Guid.NewGuid(), new CreatePlanRequest(
            MoneyType.Expense, "Aluguel", 1500m, ScheduleType.Installments, new DateOnly(2026, 1, 5),
            InstallmentsCount: 12));

        created!.Should().HaveCount(12);
        created.Should().OnlyContain(i => i.Amount == 1500m);
    }

    [Fact]
    public async Task CreateAsync_With_TotalAmount_On_Non_Installments_Should_Throw()
    {
        var sut = BuildSut(new Mock<IMoneyInstallmentRepository>());

        var act = async () => await sut.CreateAsync(Guid.NewGuid(), new CreatePlanRequest(
            MoneyType.Expense, "Mercado", 100m, ScheduleType.OneTime, new DateOnly(2026, 1, 10),
            InstallmentsCount: 1, TotalAmount: 100m));

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task UpdateAsync_With_TotalAmount_Should_Throw_Before_Touching_Installments()
    {
        var planRepository = new Mock<IMoneyPlanRepository>(MockBehavior.Strict);
        var installmentRepository = new Mock<IMoneyInstallmentRepository>(MockBehavior.Strict);
        var sut = BuildSut(installmentRepository, planRepository);

        var act = async () => await sut.UpdateAsync(Guid.NewGuid(), Guid.NewGuid(), new CreatePlanRequest(
            MoneyType.Expense, "TV", 400m, ScheduleType.Installments, new DateOnly(2026, 1, 10),
            InstallmentsCount: 3, TotalAmount: 1200m));

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public void Validator_Should_Accept_TotalAmount_On_Installments()
    {
        var result = new CreatePlanRequestValidator().Validate(new CreatePlanRequest(
            MoneyType.Expense, "TV", 400m, ScheduleType.Installments, new DateOnly(2026, 1, 10),
            InstallmentsCount: 3, TotalAmount: 1200m));

        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(ScheduleType.OneTime, 1, 100)]
    [InlineData(ScheduleType.Installments, 3, 0)]
    [InlineData(ScheduleType.Installments, 3, 10.005)]
    [InlineData(ScheduleType.Installments, 3, 0.02)]
    public void Validator_Should_Reject_Invalid_TotalAmount(ScheduleType schedule, int count, double total)
    {
        var result = new CreatePlanRequestValidator().Validate(new CreatePlanRequest(
            MoneyType.Expense, "Teste", 10m, schedule, new DateOnly(2026, 1, 10),
            InstallmentsCount: count, TotalAmount: (decimal)total));

        result.IsValid.Should().BeFalse();
    }

    private static PlansService BuildSut(
        Mock<IMoneyInstallmentRepository> installmentRepository,
        Mock<IMoneyPlanRepository>? planRepository = null)
    {
        var spaceId = Guid.NewGuid();
        var currentSpaceAccessor = new Mock<ICurrentSpaceAccessor>();
        currentSpaceAccessor.Setup(x => x.SpaceId).Returns(spaceId);
        currentSpaceAccessor.Setup(x => x.RequireSpaceId()).Returns(spaceId);

        return new PlansService(
            planRepository?.Object ?? Mock.Of<IMoneyPlanRepository>(),
            installmentRepository.Object,
            Mock.Of<IMoneyPaymentRepository>(),
            Mock.Of<IAccountTransactionRepository>(),
            Mock.Of<ICardRepository>(),
            Mock.Of<ICategoryRepository>(),
            currentSpaceAccessor.Object,
            Mock.Of<IPlanHistoryService>(),
            NullLogger<PlansService>.Instance);
    }
}
