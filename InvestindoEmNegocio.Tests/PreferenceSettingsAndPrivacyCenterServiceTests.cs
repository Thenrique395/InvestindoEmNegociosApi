using FluentAssertions;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Exceptions;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Repositories;
using InvestindoEmNegocio.Infrastructure.Data;
using InvestindoEmNegocio.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace InvestindoEmNegocio.Tests;

public class PreferenceSettingsAndPrivacyCenterServiceTests
{
    [Fact]
    public async Task GetAsync_Should_Return_Default_When_Profile_Not_Found()
    {
        var profileRepository = new Mock<IUserProfileRepository>();
        profileRepository
            .Setup(x => x.GetByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UserProfile?)null);
        var sut = new PreferenceSettingsService(profileRepository.Object);

        var result = await sut.GetAsync(Guid.NewGuid());

        result.Currency.Should().Be("BRL");
        result.Locales.Should().ContainSingle().Which.Should().Be("pt-BR");
        result.Notifications.UpcomingEnabled.Should().BeTrue();
        result.Notifications.OverdueEnabled.Should().BeTrue();
        result.Notifications.InAppEnabled.Should().BeTrue();
        result.Notifications.EmailEnabled.Should().BeFalse();
        result.Notifications.DaysBeforeDue.Should().Be(3);
    }

    [Fact]
    public async Task UpdateAsync_Should_Create_Profile_When_Not_Found()
    {
        var userId = Guid.NewGuid();
        var profileRepository = new Mock<IUserProfileRepository>();
        profileRepository
            .Setup(x => x.GetByUserIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((UserProfile?)null);
        var sut = new PreferenceSettingsService(profileRepository.Object);

        var request = new UpdatePreferencesRequest(
            "USD",
            ["en-US"],
            new NotificationPreferencesDto(
                UpcomingEnabled: false,
                OverdueEnabled: true,
                InAppEnabled: false,
                EmailEnabled: true,
                DaysBeforeDue: 5));

        var result = await sut.UpdateAsync(userId, request);

        result.Currency.Should().Be("USD");
        result.Locales.Should().Equal("en-US");
        result.Notifications.Should().BeEquivalentTo(request.Notifications);
        profileRepository.Verify(x => x.AddAsync(It.IsAny<UserProfile>(), It.IsAny<CancellationToken>()), Times.Once);
        profileRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteOwnAccountAsync_Should_Anonymize_User_And_Remove_Operational_Data_When_Request_Is_Valid()
    {
        await using var dbContext = CreateDbContext();
        var userRepository = new UserRepository(dbContext);
        var user = new User("Teste", "teste@teste.com", BCrypt.Net.BCrypt.HashPassword("Senha@123"));
        var userId = user.Id;

        await dbContext.Users.AddAsync(user);
        await dbContext.UserProfiles.AddAsync(new UserProfile(userId));
        await dbContext.Categories.AddAsync(new Category(userId, "Moradia", MoneyType.Expense));
        await dbContext.Accounts.AddAsync(new Account(userId, Guid.NewGuid(), "Conta principal", AccountType.Checking, 1000m));
        await dbContext.RefreshTokens.AddAsync(new RefreshToken(userId, Guid.NewGuid(), "refresh-hash", DateTime.UtcNow.AddDays(7)));
        await dbContext.PasswordResetTokens.AddAsync(new PasswordResetToken(userId, "reset-hash", DateTime.UtcNow.AddHours(1)));
        await dbContext.AuditLogs.AddAsync(new AuditLog(userId, "account.delete.requested", "User", userId.ToString(), null, null, null));
        await dbContext.SaveChangesAsync();

        var sut = new UserPrivacyCenterService(userRepository, new RefreshTokenRepository(dbContext), Mock.Of<IAuditService>(), dbContext, Mock.Of<IUserFileCleanupService>());
        var request = new DeleteOwnAccountRequest("Senha@123", "EXCLUIR");

        await sut.DeleteOwnAccountAsync(userId, request);

        // Usuário anonimizado (não deletado) — PII zerado, registro mantido para auditoria
        var anonymizedUser = await dbContext.Users.SingleAsync(x => x.Id == userId);
        anonymizedUser.IsAnonymized.Should().BeTrue();
        anonymizedUser.Name.Should().Be("Usuário Removido");
        anonymizedUser.Email.Should().StartWith("deleted-");
        anonymizedUser.IsActive.Should().BeFalse();
        anonymizedUser.DeletedAt.Should().NotBeNull();

        // Dados operacionais removidos
        (await dbContext.UserProfiles.CountAsync(x => x.UserId == userId)).Should().Be(0);
        (await dbContext.Categories.CountAsync(x => x.UserId == userId)).Should().Be(0);
        (await dbContext.Accounts.CountAsync(x => x.UserId == userId)).Should().Be(0);
        (await dbContext.RefreshTokens.CountAsync(x => x.UserId == userId)).Should().Be(0);
        (await dbContext.PasswordResetTokens.CountAsync(x => x.UserId == userId)).Should().Be(0);

        // Audit logs retidos como trilha de segurança
        (await dbContext.AuditLogs.CountAsync(x => x.UserId == userId)).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task DeleteOwnAccountAsync_Should_Throw_When_Password_Is_Invalid()
    {
        await using var dbContext = CreateDbContext();
        var userRepository = new UserRepository(dbContext);
        var profileRepository = new UserProfileRepository(dbContext);
        var user = new User("Teste", "teste@teste.com", BCrypt.Net.BCrypt.HashPassword("Senha@123"));
        var userId = user.Id;

        await dbContext.Users.AddAsync(user);
        await dbContext.UserProfiles.AddAsync(new UserProfile(userId));
        await dbContext.SaveChangesAsync();

        var sut = new UserPrivacyCenterService(userRepository, new RefreshTokenRepository(dbContext), Mock.Of<IAuditService>(), dbContext, Mock.Of<IUserFileCleanupService>());
        var request = new DeleteOwnAccountRequest("SenhaErrada", "EXCLUIR");

        var act = async () => await sut.DeleteOwnAccountAsync(userId, request);

        await act.Should().ThrowAsync<AppProblemException>()
            .Where(ex => ex.Title == "Senha inválida");
        (await dbContext.Users.CountAsync(x => x.Id == userId)).Should().Be(1);
    }

    [Fact]
    public async Task DeleteOwnAccountAsync_Should_Abort_When_Subscription_Cannot_Be_Cancelled()
    {
        // COR-8: se o gateway não cancela, a conta NÃO é excluída (evita cobrança órfã).
        await using var dbContext = CreateDbContext();
        var user = new User("Teste", "abort@teste.com", BCrypt.Net.BCrypt.HashPassword("Senha@123"));
        await dbContext.Users.AddAsync(user);
        await dbContext.UserProfiles.AddAsync(new UserProfile(user.Id));
        await dbContext.SaveChangesAsync();
        var subscriptions = new Mock<ISubscriptionManagementService>();
        subscriptions.Setup(x => x.CancelForAccountDeletionAsync(user.Id, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AppProblemException("Não foi possível cancelar a assinatura", "x", 503));

        var sut = new UserPrivacyCenterService(new UserRepository(dbContext), new RefreshTokenRepository(dbContext),
            Mock.Of<IAuditService>(), dbContext, Mock.Of<IUserFileCleanupService>(), subscriptions.Object);

        var act = async () => await sut.DeleteOwnAccountAsync(user.Id, new DeleteOwnAccountRequest("Senha@123", "EXCLUIR"));

        await act.Should().ThrowAsync<AppProblemException>();
        (await dbContext.UserProfiles.CountAsync(x => x.UserId == user.Id)).Should().Be(1, "nenhum dado foi apagado");
        (await dbContext.Users.SingleAsync(x => x.Id == user.Id)).Email.Should().Be("abort@teste.com", "não foi anonimizado");
    }

    [Fact]
    public async Task DeleteOwnAccountAsync_Should_Cancel_Subscription_Before_Removing_Data()
    {
        await using var dbContext = CreateDbContext();
        var user = new User("Teste", "cancela@teste.com", BCrypt.Net.BCrypt.HashPassword("Senha@123"));
        await dbContext.Users.AddAsync(user);
        await dbContext.SaveChangesAsync();
        var subscriptions = new Mock<ISubscriptionManagementService>();

        var sut = new UserPrivacyCenterService(new UserRepository(dbContext), new RefreshTokenRepository(dbContext),
            Mock.Of<IAuditService>(), dbContext, Mock.Of<IUserFileCleanupService>(), subscriptions.Object);

        await sut.DeleteOwnAccountAsync(user.Id, new DeleteOwnAccountRequest("Senha@123", "EXCLUIR"));

        subscriptions.Verify(x => x.CancelForAccountDeletionAsync(user.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DependencyInjection_Should_Provide_Subscription_Service_To_Privacy_Center()
    {
        // O parâmetro é opcional (para testes antigos); este teste garante que a DI injeta de fato.
        var subscriptions = new Mock<ISubscriptionManagementService>();
        subscriptions.Setup(x => x.CancelForAccountDeletionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("chamado-pela-di"));
        var user = new User("DI", "di@teste.com", BCrypt.Net.BCrypt.HashPassword("Senha@123"));
        var users = new Mock<IUserRepository>();
        users.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, users.Object);
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, Mock.Of<IRefreshTokenRepository>());
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, Mock.Of<IAuditService>());
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, Mock.Of<IInvestDbContext>());
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, Mock.Of<IUserFileCleanupService>());
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, subscriptions.Object);
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<IUserPrivacyCenterService, UserPrivacyCenterService>(services);
        await using var provider = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
        var sut = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<IUserPrivacyCenterService>(provider);

        var act = async () => await sut.DeleteOwnAccountAsync(user.Id, new DeleteOwnAccountRequest("Senha@123", "EXCLUIR"));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("chamado-pela-di");
    }

    [Fact]
    public async Task GetPrivacySummaryAsync_Should_Report_Runtime_Privacy_Controls()
    {
        await using var dbContext = CreateDbContext();
        var userRepository = new UserRepository(dbContext);
        var profileRepository = new UserProfileRepository(dbContext);
        var user = new User("Teste", "teste@teste.com", BCrypt.Net.BCrypt.HashPassword("Senha@123"));
        var userId = user.Id;

        await dbContext.Users.AddAsync(user);
        await dbContext.RefreshTokens.AddRangeAsync(
            new RefreshToken(userId, Guid.NewGuid(), "refresh-1", DateTime.UtcNow.AddHours(2)),
            new RefreshToken(userId, Guid.NewGuid(), "refresh-2", DateTime.UtcNow.AddHours(-1)));
        await dbContext.PasswordResetTokens.AddAsync(new PasswordResetToken(userId, "reset-1", DateTime.UtcNow.AddHours(2)));
        await dbContext.AuditLogs.AddRangeAsync(
            new AuditLog(userId, "login", "Auth", null, null, null, null),
            new AuditLog(userId, "export", "DataPortability", null, null, null, null));
        await dbContext.SaveChangesAsync();

        var sut = new UserPrivacyCenterService(userRepository, new RefreshTokenRepository(dbContext), Mock.Of<IAuditService>(), dbContext, Mock.Of<IUserFileCleanupService>());

        var result = await sut.GetPrivacySummaryAsync(userId);

        result.ActiveSessions.Should().Be(1);
        result.PendingPasswordResetRequests.Should().Be(1);
        result.AuditEntries.Should().Be(2);
        result.SelfServiceDeletionEnabled.Should().BeTrue();
        result.DeletionScope.Should().Contain("tokens de sessão, reset de senha e confirmação de e-mail");
    }

    [Fact]
    public async Task RevokeOwnSessionsAsync_Should_Revoke_Only_Active_Sessions()
    {
        await using var dbContext = CreateDbContext();
        var userRepository = new UserRepository(dbContext);
        var profileRepository = new UserProfileRepository(dbContext);
        var refreshTokenRepository = new RefreshTokenRepository(dbContext);
        var user = new User("Teste", "teste@teste.com", BCrypt.Net.BCrypt.HashPassword("Senha@123"));
        var userId = user.Id;

        await dbContext.Users.AddAsync(user);
        await dbContext.RefreshTokens.AddRangeAsync(
            new RefreshToken(userId, Guid.NewGuid(), "refresh-1", DateTime.UtcNow.AddHours(2)),
            new RefreshToken(userId, Guid.NewGuid(), "refresh-2", DateTime.UtcNow.AddHours(2)),
            new RefreshToken(userId, Guid.NewGuid(), "refresh-3", DateTime.UtcNow.AddHours(-2)));
        await dbContext.SaveChangesAsync();

        var sut = new UserPrivacyCenterService(userRepository, refreshTokenRepository, Mock.Of<IAuditService>(), dbContext, Mock.Of<IUserFileCleanupService>());

        var result = await sut.RevokeOwnSessionsAsync(userId);

        result.RevokedSessions.Should().Be(2);
        (await dbContext.RefreshTokens.CountAsync(x => x.UserId == userId && x.RevokedAt.HasValue)).Should().Be(2);
    }

    [Fact]
    public async Task GetSecuritySummaryAsync_Should_Report_Login_State_And_Last_Login()
    {
        await using var dbContext = CreateDbContext();
        var userRepository = new UserRepository(dbContext);
        var profileRepository = new UserProfileRepository(dbContext);
        var refreshTokenRepository = new RefreshTokenRepository(dbContext);
        var user = new User("Teste", "teste@teste.com", BCrypt.Net.BCrypt.HashPassword("Senha@123"));
        user.RegisterFailedLogin(DateTime.UtcNow, 5, TimeSpan.FromMinutes(15));
        user.UpdateLastLogin(DateTime.UtcNow.AddMinutes(-10));
        var userId = user.Id;

        await dbContext.Users.AddAsync(user);
        await dbContext.RefreshTokens.AddAsync(new RefreshToken(userId, Guid.NewGuid(), "refresh-1", DateTime.UtcNow.AddHours(2)));
        await dbContext.SaveChangesAsync();

        var sut = new UserPrivacyCenterService(userRepository, refreshTokenRepository, Mock.Of<IAuditService>(), dbContext, Mock.Of<IUserFileCleanupService>());

        var result = await sut.GetSecuritySummaryAsync(userId);

        result.ActiveSessions.Should().Be(1);
        result.FailedLoginAttempts.Should().Be(1);
        result.LastLoginAt.Should().NotBeNull();
        result.Controls.Should().Contain("revogação de sessões ativas pelo próprio usuário");
    }

    private static InvestDbContext CreateDbContext()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<InvestDbContext>()
            .UseSqlite(connection)
            .Options;

        var context = new InvestDbContext(options);
        context.Database.EnsureCreated();
        return context;
    }
}
