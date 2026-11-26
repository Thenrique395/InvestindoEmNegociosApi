namespace InvestindoEmNegocio.Domain.Security;

/// <summary>
/// Módulos que podem ser desligados no lançamento sem apagar código (DEC-1, 2026-11-23).
/// Desligar um módulo nega as features dele para TODOS (inclusive Admin): a API responde 403,
/// <c>GET /me/features</c> deixa de devolvê-las e o front esconde menu e rotas.
/// Para religar: tirar o nome de <c>Modules:Disabled</c> no appsettings (vale sem reiniciar)
/// ou na variável de ambiente correspondente.
/// </summary>
public static class AppModules
{
    public const string Investments = "investments";
    public const string Loans = "loans";
    public const string Assistant = "assistant";
    public const string Scenarios = "scenarios";
    public const string MonthlySnapshots = "monthly-snapshots";
    public const string Budget = "budget";
    public const string DataImport = "data-import";

    /// <summary>Claim adicionada por requisição para cada feature de módulo desligado.</summary>
    public const string DisabledFeatureClaimType = "feature_disabled";

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> FeaturesByModule =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [Investments] = [AppFeatureKeys.InvestmentsAccess],
            [Loans] = [AppFeatureKeys.LoansAccess],
            [Assistant] = [AppFeatureKeys.FinancialAssistantAccess],
            [Scenarios] = [AppFeatureKeys.ScenariosAccess],
            [MonthlySnapshots] = [AppFeatureKeys.MonthlySnapshotsAccess],
            [Budget] = [AppFeatureKeys.BudgetAccess],
            [DataImport] = [AppFeatureKeys.DataPortabilityImport],
        };

    public static IEnumerable<string> FeaturesOf(IEnumerable<string> disabledModules) =>
        disabledModules
            .Where(m => FeaturesByModule.ContainsKey(m))
            .SelectMany(m => FeaturesByModule[m])
            .Distinct(StringComparer.OrdinalIgnoreCase);
}
