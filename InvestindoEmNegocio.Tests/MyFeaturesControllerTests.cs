using System.Security.Claims;
using FluentAssertions;
using InvestindoEmNegocio.Controllers;
using InvestindoEmNegocio.Domain.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace InvestindoEmNegocio.Tests;

/// <summary>COR-4: a lista que o front usa tem que refletir os overrides do admin, como a API.</summary>
public class MyFeaturesControllerTests
{
    private static MyFeaturesResponse Get(string role, params Claim[] extras)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new(ClaimTypes.Role, role) };
        claims.AddRange(extras);
        var controller = new MyFeaturesController
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) }
            }
        };
        return (MyFeaturesResponse)((OkObjectResult)controller.Get().Result!).Value!;
    }

    [Fact]
    public void Basic_Sem_Override_Recebe_So_A_Matriz_Do_Plano()
    {
        var result = Get("Basic");

        result.Role.Should().Be("Basic");
        result.Features.Should().BeEquivalentTo(AppFeatureMatrix.GetRoleFeatures(Domain.Enums.UserRole.Basic));
        result.Features.Should().NotContain(AppFeatureKeys.InvestmentsAccess);
    }

    [Fact]
    public void Basic_Com_Feature_Liberada_Pelo_Admin_Recebe_A_Feature()
    {
        var result = Get("Basic", new Claim("feature", AppFeatureKeys.InvestmentsAccess));

        result.Features.Should().Contain(AppFeatureKeys.InvestmentsAccess);
    }

    [Fact]
    public void Advanced_Com_Feature_Negada_Pelo_Admin_Nao_Recebe_A_Feature()
    {
        var result = Get("Advanced", new Claim("feature_deny", AppFeatureKeys.InvestmentsAccess));

        result.Features.Should().NotContain(AppFeatureKeys.InvestmentsAccess);
        result.Features.Should().Contain(AppFeatureKeys.ReportsAccess, "negar uma não afeta as outras");
    }

    [Fact]
    public void Lista_Bate_Com_A_Avaliacao_Usada_Pelas_Policies()
    {
        var principalClaims = new[] { new Claim("feature", AppFeatureKeys.LoansAccess), new Claim("feature_deny", AppFeatureKeys.CardsDelete) };
        var result = Get("Basic", principalClaims);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            principalClaims.Append(new Claim(ClaimTypes.Role, "Basic")), "Test"));

        foreach (var key in typeof(AppFeatureKeys).GetFields().Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!))
            result.Features.Contains(key).Should().Be(FeatureAccessEvaluator.HasFeature(principal, key), key);
    }
}
