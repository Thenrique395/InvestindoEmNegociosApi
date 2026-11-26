using FluentAssertions;
using InvestindoEmNegocio.Application.Exceptions;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.Extensions.Options;
using Moq;

namespace InvestindoEmNegocio.Tests;

/// <summary>Mercado Pago não tem portal hospedado: o "portal" é a tela de assinatura do app.</summary>
public class BillingPortalServiceTests
{
    private static BillingPortalService CreateSut(Mock<IUserSubscriptionRepository> userSubscriptionRepository) =>
        new(
            userSubscriptionRepository.Object,
            Options.Create(new MercadoPagoOptions { FrontendBaseUrl = "https://app.test/" }),
            Options.Create(new BillingOptions { PortalReturnPath = "/assinatura" }));

    [Fact]
    public async Task CreatePortalSessionAsync_Should_Redirect_To_Own_Subscription_Page()
    {
        var userId = Guid.NewGuid();
        var subscription = new UserSubscription(userId, "intermediate", UserRole.Intermediate, SubscriptionBillingCycle.Monthly, 29.90m, "BRL", DateTime.UtcNow, DateTime.UtcNow.AddMonths(1));
        subscription.Activate("intermediate", UserRole.Intermediate, SubscriptionBillingCycle.Monthly, 29.90m, "BRL", DateTime.UtcNow, DateTime.UtcNow.AddMonths(1), null, "preapproval_test", null);
        subscription.SetProvider("mercado_pago");

        var repo = new Mock<IUserSubscriptionRepository>();
        repo.Setup(x => x.GetByUserIdAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(subscription);

        var result = await CreateSut(repo).CreatePortalSessionAsync(userId);

        result.Url.Should().Be("https://app.test/assinatura");
    }

    [Fact]
    public async Task CreatePortalSessionAsync_Should_Throw_When_Subscription_Not_Found()
    {
        var userId = Guid.NewGuid();
        var repo = new Mock<IUserSubscriptionRepository>();
        repo.Setup(x => x.GetByUserIdAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync((UserSubscription?)null);

        await CreateSut(repo).Invoking(x => x.CreatePortalSessionAsync(userId))
            .Should().ThrowAsync<AppProblemException>();
    }
}
