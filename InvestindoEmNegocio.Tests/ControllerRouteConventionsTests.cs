using FluentAssertions;
using InvestindoEmNegocio.Controllers;
using Microsoft.AspNetCore.Mvc;

namespace InvestindoEmNegocio.Tests;

public class ControllerRouteConventionsTests
{
    [Fact]
    public void FinancialAssistantController_Should_Expose_Canonical_Route()
    {
        var routes = GetRoutes(typeof(FinancialAssistantController));

        routes.Should().Contain("api/v1/financial-assistant");
        routes.Should().NotContain("api/financialassistant");
        routes.Should().NotContain("api/v1/financialassistant");
    }

    [Fact]
    public void MonthlyFinancialSnapshotsController_Should_Expose_Canonical_Routes()
    {
        var routes = GetRoutes(typeof(MonthlyFinancialSnapshotsController));

        routes.Should().Contain("api/v1/monthly-snapshots");
        routes.Should().NotContain("api/monthlysnapshots");
        routes.Should().NotContain("api/v1/monthlysnapshots");
    }

    [Fact]
    public void DataPortabilityController_Should_Expose_Canonical_Route()
    {
        var routes = GetRoutes(typeof(DataPortabilityController));

        routes.Should().Contain("api/v1/data-portability");
        routes.Should().NotContain("api/dataportability");
        routes.Should().NotContain("api/v1/dataportability");
    }

    [Fact]
    public void InvoiceImportController_Should_Expose_Only_Explicit_Invoice_Import_Routes()
    {
        var routes = GetRoutes(typeof(InvoiceImportController));

        routes.Should().Contain("api/v1/invoice-import");
        routes.Should().NotContain("api/[controller]");
        routes.Should().NotContain("api/v1/[controller]");
    }

    [Fact]
    public void Todas_As_Rotas_Sao_Versionadas_Em_Api_V1()
    {
        // LIM-2 (2026-11-26): as rotas "api/..." sem versão saíram (o front e os scripts só usam
        // /api/v1). Esta regra impede que uma rota sem versão volte por engano.
        var naoVersionadas = typeof(AuthController).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => GetRoutes(t).Select(r => $"{t.Name}: {r}"))
            .Where(x => !x.Split(": ")[1].StartsWith("api/v1/", StringComparison.Ordinal))
            // Exceção documentada: links de comprovante já gravados no banco (ReceiptUrl) usam
            // /uploads/receipts; a rota exige autenticação e dono (ver AUTHORIZATION_MATRIX.md).
            .Where(x => x != "ReceiptsController: uploads/receipts")
            .ToList();

        naoVersionadas.Should().BeEmpty();
    }

    private static string[] GetRoutes(Type controllerType) =>
        controllerType
            .GetCustomAttributes(typeof(RouteAttribute), inherit: true)
            .Cast<RouteAttribute>()
            .Select(x => x.Template)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Cast<string>()
            .ToArray();
}
