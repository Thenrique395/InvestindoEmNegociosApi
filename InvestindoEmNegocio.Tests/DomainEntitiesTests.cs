using FluentAssertions;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;

namespace InvestindoEmNegocio.Tests;

public class DomainEntitiesTests
{
    [Fact]
    public void Goal_AddContribution_Should_Move_Status_And_Cap_At_Target()
    {
        var goal = new Goal(Guid.NewGuid(), Guid.NewGuid(), "Reserva", targetAmount: 1000m, year: 2026);

        goal.AddContribution(200m);
        goal.CurrentAmount.Should().Be(200m);
        goal.Status.Should().Be(GoalStatus.InProgress);

        goal.AddContribution(900m);
        goal.CurrentAmount.Should().Be(1000m);
        goal.Status.Should().Be(GoalStatus.Completed);
    }

    [Fact]
    public void Goal_AddContribution_Should_Not_Change_When_Amount_Is_Not_Positive()
    {
        var goal = new Goal(Guid.NewGuid(), Guid.NewGuid(), "Viagem", targetAmount: 500m, year: 2026, currentAmount: 100m, status: GoalStatus.Planned);

        goal.AddContribution(0m);
        goal.AddContribution(-10m);

        goal.CurrentAmount.Should().Be(100m);
        goal.Status.Should().Be(GoalStatus.Planned);
    }

    [Fact]
    public void MoneyPlan_Should_Enforce_Schedule_Invariants()
    {
        var userId = Guid.NewGuid();
        var spaceId = Guid.NewGuid();

        var invalidOneTime = () => new MoneyPlan(userId, spaceId, MoneyType.Expense, "Plano", 100m, ScheduleType.OneTime, new DateOnly(2026, 1, 1), installmentsCount: 2);
        var invalidRecurring = () => new MoneyPlan(userId, spaceId, MoneyType.Expense, "Plano", 100m, ScheduleType.Recurring, new DateOnly(2026, 1, 1), frequency: null, installmentsCount: null);

        invalidOneTime.Should().Throw<ArgumentException>().WithMessage("*ONE_TIME requer installmentsCount = 1*");
        invalidRecurring.Should().Throw<ArgumentException>().WithMessage("*RECURRING requer frequency*");
    }

    [Fact]
    public void Category_Should_Validate_Name_In_Constructor_And_Update()
    {
        var category = new Category(Guid.NewGuid(), "Moradia", MoneyType.Expense);

        var invalidCreate = () => new Category(Guid.NewGuid(), " ", MoneyType.Expense);
        var invalidUpdate = () => category.Update(new string('A', 61), MoneyType.Expense);

        invalidCreate.Should().Throw<ArgumentException>().WithMessage("*Nome da categoria é obrigatório*");
        invalidUpdate.Should().Throw<ArgumentException>().WithMessage("*no máximo 60 caracteres*");
    }

    [Fact]
    public void User_Should_Apply_Lockout_After_Max_Attempts_And_Reset_After_Success()
    {
        var user = new User("Henrique", "henrique@test.com", "hash");
        var now = DateTime.UtcNow;

        user.RegisterFailedLogin(now, maxAttempts: 3, lockoutDuration: TimeSpan.FromMinutes(15));
        user.RegisterFailedLogin(now.AddMinutes(1), maxAttempts: 3, lockoutDuration: TimeSpan.FromMinutes(15));

        user.FailedLoginAttempts.Should().Be(2);
        user.LockoutUntil.Should().BeNull();

        user.RegisterFailedLogin(now.AddMinutes(2), maxAttempts: 3, lockoutDuration: TimeSpan.FromMinutes(15));

        user.FailedLoginAttempts.Should().Be(0);
        user.LockoutUntil.Should().NotBeNull();
        user.IsLocked(now.AddMinutes(10)).Should().BeTrue();

        user.ResetFailedLogins(now.AddMinutes(11));
        user.FailedLoginAttempts.Should().Be(0);
        user.LockoutUntil.Should().BeNull();
    }

    [Fact]
    public void User_Should_Update_Status_Role_And_Password()
    {
        var user = new User("Henrique", "henrique@test.com", "hash");

        user.SetRole(UserRole.Admin);
        user.ChangePassword("new-hash");
        user.Deactivate();
        user.Activate();

        user.Role.Should().Be(UserRole.Admin);
        user.PasswordHash.Should().Be("new-hash");
        user.IsActive.Should().BeTrue();
    }
}
