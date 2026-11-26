using System.Security.Claims;
using FluentAssertions;
using InvestindoEmNegocio.Controllers;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Repositories;
using InvestindoEmNegocio.Domain.Security;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Infrastructure.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;

namespace InvestindoEmNegocio.Tests;

/// <summary>DEC-1: módulos desligados no lançamento somem para todos e voltam ao religar.</summary>
public class LaunchModulesTests
{
    private sealed class Monitor(ModulesOptions value) : IOptionsMonitor<ModulesOptions>
    {
        public ModulesOptions Value { get; set; } = value;
        public ModulesOptions CurrentValue => Value;
        public ModulesOptions Get(string? name) => Value;
        public IDisposable? OnChange(Action<ModulesOptions, string?> listener) => null;
    }

    private static async Task<ClaimsPrincipal> Principal(string role, Monitor modules)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, role)], "Test"));
        var overrides = new Mock<IUserFeatureOverrideRepository>();
        overrides.Setup(x => x.ListByUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new List<UserFeatureOverride>());
        return await new UserFeatureClaimsTransformation(overrides.Object, modules).TransformAsync(principal);
    }

    [Fact]
    public async Task Modulo_Desligado_Some_Ate_Para_Advanced_E_Admin()
    {
        var modules = new Monitor(new ModulesOptions { Disabled = [AppModules.Investments, AppModules.Loans] });

        var advanced = await Principal("Advanced", modules);
        var admin = await Principal("Admin", modules);

        FeatureAccessEvaluator.HasFeature(advanced, AppFeatureKeys.InvestmentsAccess).Should().BeFalse();
        FeatureAccessEvaluator.HasFeature(admin, AppFeatureKeys.LoansAccess).Should().BeFalse("o dono vê o mesmo que o usuário");
        FeatureAccessEvaluator.HasFeature(advanced, AppFeatureKeys.ReportsAccess).Should().BeTrue("módulos ligados não são afetados");
        FeatureAccessEvaluator.HasFeature(admin, AppFeatureKeys.AdminUsersManage).Should().BeTrue();
    }

    [Fact]
    public async Task Religar_O_Modulo_Devolve_O_Acesso()
    {
        var modules = new Monitor(new ModulesOptions { Disabled = [AppModules.Budget] });
        (FeatureAccessEvaluator.HasFeature(await Principal("Intermediate", modules), AppFeatureKeys.BudgetAccess)).Should().BeFalse();

        modules.Value = new ModulesOptions { Disabled = [] };

        (FeatureAccessEvaluator.HasFeature(await Principal("Intermediate", modules), AppFeatureKeys.BudgetAccess)).Should().BeTrue();
    }

    [Fact]
    public async Task Me_Features_Nao_Devolve_Features_De_Modulo_Desligado()
    {
        var modules = new Monitor(new ModulesOptions { Disabled = [AppModules.Assistant, AppModules.MonthlySnapshots] });
        var controller = new MyFeaturesController
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = await Principal("Intermediate", modules) } }
        };

        var result = (MyFeaturesResponse)((OkObjectResult)controller.Get().Result!).Value!;

        result.Features.Should().NotContain([AppFeatureKeys.FinancialAssistantAccess, AppFeatureKeys.MonthlySnapshotsAccess]);
        result.Features.Should().Contain(AppFeatureKeys.ReportsAccess);
    }

    [Fact]
    public void Nome_De_Modulo_Desconhecido_E_Invalido()
    {
        new ModulesOptions { Disabled = ["investimentos"] }.IsValid(out var unknown).Should().BeFalse();
        unknown.Should().Equal("investimentos");
        new ModulesOptions { Disabled = [AppModules.Loans] }.IsValid(out _).Should().BeTrue();
    }

    [Fact]
    public void Appsettings_Desliga_Exatamente_O_Escopo_Aprovado()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var disabled = json.RootElement.GetProperty("Modules").GetProperty("Disabled").EnumerateArray().Select(e => e.GetString()).ToList();

        disabled.Should().BeEquivalentTo(AppModules.FeaturesByModule.Keys,
            "DEC-1: no lançamento, todos os módulos extras começam desligados");
    }
}
