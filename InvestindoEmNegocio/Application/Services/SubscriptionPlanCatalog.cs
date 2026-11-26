using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Security;

namespace InvestindoEmNegocio.Application.Services;

internal sealed record SubscriptionPlanDefinition(
    string Code,
    string Name,
    UserRole Role,
    string Description,
    decimal MonthlyPrice,
    decimal YearlyPrice,
    bool Recommended,
    IReadOnlyList<string> Features,
    IReadOnlyDictionary<string, string> Limits,
    // DEC-4 (2026-11-23): só dois planos são vendidos (Grátis = basic, Pago = intermediate).
    // O advanced continua existindo para quem já o tem, mas não aparece no catálogo nem no checkout.
    bool Sellable = true);

internal static class SubscriptionPlanCatalog
{
    public static readonly IReadOnlyList<SubscriptionPlanDefinition> Plans =
    [
        new(
            "basic",
            "Basic",
            UserRole.Basic,
            "Base gratuita para controle financeiro essencial.",
            0m,
            0m,
            false,
            [
                "Dashboard, calendário, despesas, receitas (únicas, parceladas e recorrentes) e metas simples",
                "Cadastro de cartões e leitura de contas e categorias",
                "Centro de privacidade e exportação de dados"
            ],
            new Dictionary<string, string>
            {
                ["contas"] = "leitura da conta principal, sem gestão",
                ["cartoes"] = "cadastro e leitura, sem fatura por competência",
                ["importacao-fatura"] = "não incluída",
                ["relatorios"] = "não incluídos"
            }),
        new(
            "intermediate",
            "Intermediate",
            UserRole.Intermediate,
            "Para rotina mensal com calendário, categorias e importação de fatura.",
            29.90m,
            299m,
            true,
            [
                "Tudo do Basic",
                "Gestão de contas com saldo consolidado",
                "Fatura do cartão por competência e antecipação de parcelas",
                "Categorias personalizadas e visões avançadas do calendário",
                "Importação OFX, CSV e PDF de fatura",
                "Relatórios mensais"
            ],
            new Dictionary<string, string>
            {
                ["contas"] = "gestão completa",
                ["cartoes"] = "com fatura por competência",
                ["importacao-fatura"] = "incluída",
                ["relatorios"] = "incluídos"
            }),
        new(
            "advanced",
            "Advanced",
            UserRole.Advanced,
            "Camada patrimonial e de investimentos para operação completa.",
            59.90m,
            599m,
            false,
            [
                "Tudo do Intermediate",
                "Investimentos e wealth",
                "Recorrência, insights e recomendação em nível avançado",
                "Planejamento patrimonial ampliado"
            ],
            new Dictionary<string, string>
            {
                ["contas"] = "ilimitadas",
                ["cartoes"] = "ilimitados",
                ["importacao-fatura"] = "incluída",
                ["investimentos"] = "incluído"
            },
            Sellable: false)
    ];

    public static SubscriptionPlanDefinition GetByCodeOrThrow(string code)
    {
        var plan = Plans.FirstOrDefault(x => string.Equals(x.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));
        return plan ?? throw new ArgumentException("Plano informado não é válido.");
    }

    public static IReadOnlyList<string> BuildFeatureSummary(UserRole role)
    {
        return AppFeatureMatrix.GetRoleFeatures(role)
            .OrderBy(x => x)
            .ToList();
    }
}
