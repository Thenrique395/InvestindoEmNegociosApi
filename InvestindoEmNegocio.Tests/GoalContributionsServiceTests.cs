using FluentAssertions;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace InvestindoEmNegocio.Tests;

public class GoalContributionsServiceTests
{
    [Fact]
    public async Task ListAsync_Should_Return_Null_When_Goal_Does_Not_Exist()
    {
        var goalRepository = new Mock<IGoalRepository>();
        goalRepository
            .Setup(x => x.ExistsAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var sut = BuildSut(goalRepository: goalRepository);

        var result = await sut.ListAsync(Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None);

        result.Should().BeNull();
    }

    [Fact]
    public async Task CreateAsync_Should_Throw_When_Amount_Is_Invalid()
    {
        var sut = BuildSut();

        Func<Task> act = async () => await sut.CreateAsync(
            Guid.NewGuid(),
            Guid.NewGuid(),
            new GoalContributionRequest(0, DateOnly.FromDateTime(DateTime.UtcNow), null),
            CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task CreateAsync_Should_Create_Contribution_And_Complete_Goal_When_Target_Reached()
    {
        var userId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var goal = new Goal(userId, Guid.NewGuid(), "Reserva", 1000, 2026, currentAmount: 900, status: GoalStatus.InProgress, kind: GoalKind.Investment);

        var goalRepository = new Mock<IGoalRepository>();
        goalRepository
            .Setup(x => x.GetByIdAsync(goalId, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(goal);

        var contributionRepository = new Mock<IGoalContributionRepository>();

        var sut = BuildSut(goalRepository: goalRepository, goalContributionRepository: contributionRepository);

        var result = await sut.CreateAsync(
            userId,
            goalId,
            new GoalContributionRequest(100, DateOnly.FromDateTime(DateTime.UtcNow), "Aporte"),
            CancellationToken.None);

        result.Should().NotBeNull();
        goal.CurrentAmount.Should().Be(1000);
        goal.Status.Should().Be(GoalStatus.Completed);
        contributionRepository.Verify(x => x.AddAsync(It.IsAny<GoalContribution>(), It.IsAny<CancellationToken>()), Times.Once);
        contributionRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    private static GoalContributionsService BuildSut(
        Mock<IGoalRepository>? goalRepository = null,
        Mock<IGoalContributionRepository>? goalContributionRepository = null)
    {
        return new GoalContributionsService(
            goalRepository?.Object ?? Mock.Of<IGoalRepository>(),
            goalContributionRepository?.Object ?? Mock.Of<IGoalContributionRepository>(),
            NullLogger<GoalContributionsService>.Instance);
    }

    [Theory]
    [InlineData(GoalKind.Expense)]
    [InlineData(GoalKind.Income)]
    [InlineData(GoalKind.General)]
    public async Task CreateAsync_Should_Reject_Contribution_When_Goal_Is_Not_Investment(GoalKind kind)
    {
        // O progresso dessas metas vem dos lançamentos; o aporte sumia sem aviso.
        var userId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var goal = new Goal(userId, Guid.NewGuid(), "Mercado", 1000, 2026, kind: kind);
        var goalRepository = new Mock<IGoalRepository>();
        goalRepository.Setup(x => x.GetByIdAsync(goalId, userId, It.IsAny<CancellationToken>())).ReturnsAsync(goal);
        var contributionRepository = new Mock<IGoalContributionRepository>();

        var act = () => BuildSut(goalRepository: goalRepository, goalContributionRepository: contributionRepository)
            .CreateAsync(userId, goalId, new GoalContributionRequest(100, DateOnly.FromDateTime(DateTime.UtcNow), null));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*meta de investimento*");
        contributionRepository.Verify(x => x.AddAsync(It.IsAny<GoalContribution>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Contribution_When_Goal_Is_Archived()
    {
        var userId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var goal = new Goal(userId, Guid.NewGuid(), "Reserva", 1000, 2026, status: GoalStatus.Archived, kind: GoalKind.Investment);
        var goalRepository = new Mock<IGoalRepository>();
        goalRepository.Setup(x => x.GetByIdAsync(goalId, userId, It.IsAny<CancellationToken>())).ReturnsAsync(goal);

        var act = () => BuildSut(goalRepository: goalRepository).CreateAsync(userId, goalId, new GoalContributionRequest(100, DateOnly.FromDateTime(DateTime.UtcNow), null));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*arquivada*");
    }

    [Fact]
    public void Validator_Should_Reject_Future_Contribution_Date()
    {
        var validator = new InvestindoEmNegocio.Application.Validation.GoalContributionRequestValidator();

        validator.Validate(new GoalContributionRequest(10, new DateOnly(2999, 1, 1), null)).IsValid.Should().BeFalse();
        validator.Validate(new GoalContributionRequest(10, DateOnly.FromDateTime(DateTime.UtcNow), null)).IsValid.Should().BeTrue();
    }
}
