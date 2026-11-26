using FluentAssertions;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Exceptions;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.Extensions.Logging;
using Moq;

namespace InvestindoEmNegocio.Tests;

/// <summary>Desde 2026-11-23 (DEC-2) o checkout usa só o Mercado Pago.</summary>
public class BillingCheckoutCommandServiceTests
{
    private static (BillingCheckoutCommandService Sut, Mock<IMercadoPagoBillingGateway> MercadoPagoGateway, List<BillingCheckout> Saved)
        CreateSut(User user)
    {
        var userRepository = new Mock<IUserRepository>();
        userRepository.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        var saved = new List<BillingCheckout>();
        var checkoutRepository = new Mock<IBillingCheckoutRepository>();
        checkoutRepository
            .Setup(x => x.AddAsync(It.IsAny<BillingCheckout>(), It.IsAny<CancellationToken>()))
            .Callback<BillingCheckout, CancellationToken>((c, _) => saved.Add(c))
            .Returns(Task.CompletedTask);

        var mercadoPagoGateway = new Mock<IMercadoPagoBillingGateway>();
        mercadoPagoGateway
            .Setup(x => x.CreatePreapprovalAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<Domain.Enums.SubscriptionBillingCycle>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MercadoPagoPreapproval("preapproval_test", "pending", "checkout-ref", user.Email, "https://mercadopago.test/checkout", 29.90m, "BRL", null));

        var sut = new BillingCheckoutCommandService(
            userRepository.Object,
            Mock.Of<IUserSubscriptionRepository>(),
            checkoutRepository.Object,
            mercadoPagoGateway.Object,
            Mock.Of<IBillingNotificationService>(),
            Mock.Of<ILogger<BillingCheckoutCommandService>>());

        return (sut, mercadoPagoGateway, saved);
    }

    [Fact]
    public async Task StartCheckoutAsync_Should_Create_MercadoPago_Preapproval()
    {
        var user = new User("Teste", "user@teste.com", "hash");
        var (sut, mercadoPagoGateway, saved) = CreateSut(user);

        var response = await sut.StartCheckoutAsync(user.Id, new StartBillingCheckoutRequest("intermediate", "Monthly"));

        response.Provider.Should().Be("mercado_pago");
        response.CheckoutUrl.Should().Be("https://mercadopago.test/checkout");
        mercadoPagoGateway.Verify(
            x => x.CreatePreapprovalAsync(It.IsAny<string>(), user.Email, saved.Single().Id.ToString(), It.IsAny<decimal>(), "BRL", Domain.Enums.SubscriptionBillingCycle.Monthly, It.IsAny<CancellationToken>()),
            Times.Once,
            "o external_reference do MP é o Id do checkout, usado na volta para a tela de sucesso");
        saved.Single().Provider.Should().Be("mercado_pago");
    }

    [Fact]
    public async Task StartCheckoutAsync_Should_Reject_Free_Plan()
    {
        var user = new User("Teste", "user@teste.com", "hash");
        var (sut, mercadoPagoGateway, _) = CreateSut(user);

        var act = async () => await sut.StartCheckoutAsync(user.Id, new StartBillingCheckoutRequest("basic", "Monthly"));

        await act.Should().ThrowAsync<AppProblemException>();
        mercadoPagoGateway.Verify(x => x.CreatePreapprovalAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<Domain.Enums.SubscriptionBillingCycle>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
