using FluentAssertions;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Exceptions;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.Extensions.Logging;
using Moq;

namespace InvestindoEmNegocio.Tests;

/// <summary>DEC-4: só Grátis (basic) e Pago (intermediate) são vendidos; o advanced fica no código.</summary>
public class TwoPlansCatalogTests
{
    private static SubscriptionCatalogService Catalog(User user, UserSubscription? subscription)
    {
        var users = new Mock<IUserRepository>();
        users.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var subs = new Mock<IUserSubscriptionRepository>();
        subs.Setup(x => x.GetByUserIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(subscription);
        return new SubscriptionCatalogService(users.Object, subs.Object);
    }

    [Fact]
    public async Task Catalogo_Mostra_So_Os_Dois_Planos_A_Venda()
    {
        var user = new User("Novo", "novo@teste.com", "hash");

        var catalog = await Catalog(user, null).GetCatalogAsync(user.Id);

        catalog.Plans.Select(p => p.Code).Should().Equal("basic", "intermediate");
    }

    [Fact]
    public async Task Quem_Ja_Tem_Advanced_Continua_Vendo_O_Proprio_Plano()
    {
        var user = new User("Antigo", "antigo@teste.com", "hash");
        user.SetRole(UserRole.Advanced);
        var subscription = new UserSubscription(user.Id, "advanced", UserRole.Advanced, SubscriptionBillingCycle.Monthly, 59.90m, "BRL", DateTime.UtcNow, DateTime.UtcNow.AddMonths(1));

        var catalog = await Catalog(user, subscription).GetCatalogAsync(user.Id);

        catalog.Plans.Select(p => p.Code).Should().Contain("advanced");
        catalog.Plans.Single(p => p.Code == "advanced").Current.Should().BeTrue();
    }

    [Fact]
    public async Task Checkout_Recusa_Plano_Fora_De_Venda()
    {
        var user = new User("Teste", "teste@teste.com", "hash");
        var users = new Mock<IUserRepository>();
        users.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var gateway = new Mock<IMercadoPagoBillingGateway>();
        var sut = new BillingCheckoutCommandService(
            users.Object, Mock.Of<IUserSubscriptionRepository>(), Mock.Of<IBillingCheckoutRepository>(),
            gateway.Object, Mock.Of<IBillingNotificationService>(), Mock.Of<ILogger<BillingCheckoutCommandService>>());

        var act = async () => await sut.StartCheckoutAsync(user.Id, new StartBillingCheckoutRequest("advanced", "Monthly"));

        await act.Should().ThrowAsync<AppProblemException>().WithMessage("*não está mais à venda*");
        gateway.VerifyNoOtherCalls();
    }
}
