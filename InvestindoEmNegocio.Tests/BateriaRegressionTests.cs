using FluentAssertions;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Application.Validation;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace InvestindoEmNegocio.Tests;

/// <summary>
/// Achados da bateria contra a API real (scripts/homologacao-local/bateria-api.py, parte C):
/// entradas que respondiam 500 ou eram aceitas sem fazer sentido.
/// </summary>
public class BateriaRegressionTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(DateTime.UtcNow);

    private static (PlansService sut, Mock<IMoneyPlanRepository> plans) Sut(Category? doUsuario = null, Category? padrao = null)
    {
        var categories = new Mock<ICategoryRepository>();
        categories.Setup(x => x.GetByIdForUserAsync(It.IsAny<Guid>(), UserId, It.IsAny<CancellationToken>())).ReturnsAsync(doUsuario);
        categories.Setup(x => x.GetDefaultByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(padrao);
        var space = new Mock<ICurrentSpaceAccessor>();
        space.Setup(x => x.RequireSpaceId()).Returns(Guid.NewGuid());
        var plans = new Mock<IMoneyPlanRepository>();
        var sut = new PlansService(
            plans.Object, Mock.Of<IMoneyInstallmentRepository>(), Mock.Of<IMoneyPaymentRepository>(),
            Mock.Of<IAccountTransactionRepository>(), Mock.Of<ICardRepository>(), categories.Object,
            space.Object, Mock.Of<IPlanHistoryService>(), NullLogger<PlansService>.Instance);
        return (sut, plans);
    }

    private static CreatePlanRequest Despesa(Guid? categoryId) =>
        new(MoneyType.Expense, "Mercado", 50m, ScheduleType.OneTime, Hoje, CategoryId: categoryId);

    [Fact]
    public async Task Categoria_Inexistente_Ou_De_Outro_Usuario_E_Recusada()
    {
        // O repositório filtra por usuário: a categoria de outra pessoa chega aqui como "não achada".
        var (sut, plans) = Sut(doUsuario: null, padrao: null);

        var act = () => sut.CreateAsync(UserId, Despesa(Guid.NewGuid()));

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("Categoria não encontrada.");
        plans.Verify(x => x.AddAsync(It.IsAny<MoneyPlan>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Categoria_De_Receita_Em_Despesa_E_Recusada()
    {
        var (sut, plans) = Sut(doUsuario: new Category(UserId, "Salário extra", MoneyType.Income));

        var act = () => sut.CreateAsync(UserId, Despesa(Guid.NewGuid()));

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*categoria de despesa*");
        plans.Verify(x => x.AddAsync(It.IsAny<MoneyPlan>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Categoria_Desativada_E_Recusada_Em_Lancamento_Novo()
    {
        var desativada = new Category(UserId, "Pets", MoneyType.Expense);
        desativada.Deactivate();
        var (sut, plans) = Sut(doUsuario: desativada);

        var act = () => sut.CreateAsync(UserId, Despesa(Guid.NewGuid()));

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*desativada*");
        plans.Verify(x => x.AddAsync(It.IsAny<MoneyPlan>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Categoria_Do_Sistema_Do_Mesmo_Tipo_E_Aceita()
    {
        var (sut, plans) = Sut(padrao: new Category(null, "Alimentação", MoneyType.Expense));

        await sut.CreateAsync(UserId, Despesa(Guid.NewGuid()));

        plans.Verify(x => x.AddAsync(It.IsAny<MoneyPlan>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(1999, 12, 31)]
    [InlineData(2101, 1, 1)]
    public void Data_Inicial_Fora_De_2000_A_2100_E_Invalida(int ano, int mes, int dia)
    {
        var request = new CreatePlanRequest(MoneyType.Expense, "X", 10m, ScheduleType.OneTime, new DateOnly(ano, mes, dia));

        new CreatePlanRequestValidator().Validate(request).IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(1_000_000_000_000, "BRL", false)]
    [InlineData(999_999_999_999.99, "BRL", true)]
    [InlineData(100, "XYZ1", false)]
    [InlineData(100, "brl", false)]
    [InlineData(100, "USD", true)]
    public void Conta_Respeita_Limite_Do_Banco_E_Codigo_De_Moeda(decimal saldo, string moeda, bool valido)
    {
        var request = new AccountRequest("Conta", AccountType.Checking, saldo, true, moeda);

        new AccountRequestValidator().Validate(request).IsValid.Should().Be(valido);
    }

    [Theory]
    [InlineData(2000, 1, 1, "mês que já passou")]
    [InlineData(2027, 6, 1, "anterior ao vencimento")]
    public void Antecipacao_So_Traz_Para_Antes_E_Nao_Para_O_Passado(int ano, int mes, int dia, string motivo)
    {
        var hoje = new DateOnly(2026, 11, 28);
        var parcela = new MoneyInstallment(Guid.NewGuid(), UserId, Guid.NewGuid(), 3, new DateOnly(2027, 2, 15), 100m);

        var act = () => parcela.Anticipate(new DateOnly(ano, mes, dia), hoje);

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{motivo}*");
    }

    [Fact]
    public void Antecipacao_Para_Hoje_Continua_Valendo()
    {
        var hoje = new DateOnly(2026, 11, 28);
        var parcela = new MoneyInstallment(Guid.NewGuid(), UserId, Guid.NewGuid(), 3, new DateOnly(2027, 2, 15), 100m);

        parcela.Anticipate(hoje, hoje);

        parcela.Status.Should().Be(InstallmentStatus.Anticipated);
        parcela.DueDate.Should().Be(hoje);
    }

    private static UpsertUserProfileRequest Perfil(string city = "Recife", DateTime? nascimento = null, string nome = "Bateria") =>
        new(nome, "(81) 99999-0000", nascimento ?? new DateTime(1990, 5, 20), "", city, "PE", "Brasil", "Balanceado", "pt-BR", 1, "B");

    [Fact]
    public void Perfil_Respeita_Os_Limites_Das_Colunas_E_A_Data_De_Nascimento()
    {
        var validator = new UpsertUserProfileRequestValidator();

        validator.Validate(Perfil()).IsValid.Should().BeTrue();
        validator.Validate(Perfil(city: new string('x', 5000))).IsValid.Should().BeFalse("a coluna tem 120 caracteres; antes dava 500");
        validator.Validate(Perfil(nascimento: DateTime.UtcNow.AddYears(1))).IsValid.Should().BeFalse();
        validator.Validate(Perfil(nascimento: new DateTime(1800, 1, 1))).IsValid.Should().BeFalse();
        validator.Validate(Perfil(nome: new string('x', 201))).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Cadastro_Limita_Nome_E_Email_Ao_Tamanho_Da_Coluna()
    {
        var validator = new RegisterUserRequestValidator();

        validator.Validate(new RegisterUserRequest(new string('x', 201), "a@b.com", "Senha@123", "52998224725")).IsValid.Should().BeFalse();
        validator.Validate(new RegisterUserRequest("Nome", new string('a', 195) + "@b.com", "Senha@123", "52998224725")).IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData("123", false)]
    [InlineData("Atual@123", false)]
    [InlineData("Nova@1234", true)]
    public void Troca_De_Senha_Exige_O_Mesmo_Minimo_Do_Cadastro(string nova, bool valido)
    {
        new ChangePasswordRequestValidator().Validate(new ChangePasswordRequest("Atual@123", nova)).IsValid.Should().Be(valido);
    }

    [Theory]
    [InlineData("BRL", new[] { "pt-BR" }, true)]
    [InlineData("USD", new[] { "en-US", "pt-BR" }, true)]
    [InlineData("ABC", new[] { "pt-BR" }, false)]
    [InlineData("BRL", new[] { "xx" }, false)]
    [InlineData("BRL", new[] { "pt-BR", "en-US", "es-ES", "fr-FR", "de-DE", "it-IT" }, false)]
    public void Preferencias_So_Aceitam_Moedas_E_Localizacoes_Validas(string moeda, string[] locales, bool valido)
    {
        new UpdatePreferencesRequestValidator().Validate(new UpdatePreferencesRequest(moeda, locales.ToList(), null)).IsValid.Should().Be(valido);
    }
}
