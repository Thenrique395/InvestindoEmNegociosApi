using System.Reflection;
using InvestindoEmNegocio.Domain.Security;
using InvestindoEmNegocio.Infrastructure.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InvestindoEmNegocio.Controllers;

/// <summary>
/// Features EFETIVAS do usuário logado: matriz do plano + overrides do admin (liberar/negar por
/// usuário, aplicados por <c>UserFeatureClaimsTransformation</c> a cada requisição). O frontend
/// usa esta lista no menu e nos guards para concordar com a API (COR-4). Antes, ele só conhecia
/// a matriz do plano e ignorava os overrides.
/// Fica fora do <c>AuthController</c> para não cair no rate limit de login.
/// Policy: <c>feature.profile.manage</c>, presente em todos os planos (as features fazem parte
/// do perfil do usuário). Se um admin negá-la, o front cai na matriz do plano; a proteção real
/// de cada tela continua nas policies de cada controller.
/// </summary>
[ApiController]
[Route("api/v1/me/features")]
[Authorize(Policy = AppAuthorizationPolicies.FeatureProfileManage)]
public class MyFeaturesController : AuthenticatedControllerBase
{
    private static readonly IReadOnlyList<string> TodasAsFeatures = typeof(AppFeatureKeys)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!)
        .OrderBy(k => k, StringComparer.Ordinal)
        .ToList();

    [HttpGet]
    public ActionResult<MyFeaturesResponse> Get()
    {
        var role = FeatureAccessEvaluator.ResolveRole(User);
        var features = TodasAsFeatures.Where(k => FeatureAccessEvaluator.HasFeature(User, k)).ToList();
        return Ok(new MyFeaturesResponse(role?.ToString() ?? string.Empty, features));
    }
}

public sealed record MyFeaturesResponse(string Role, IReadOnlyList<string> Features);
