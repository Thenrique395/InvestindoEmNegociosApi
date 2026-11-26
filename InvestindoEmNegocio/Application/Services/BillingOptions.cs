namespace InvestindoEmNegocio.Application.Services;

/// <summary>
/// Configurações de billing independentes de gateway. Desde 2026-11-23 (DEC-2) o único gateway é
/// o Mercado Pago; a URL base do frontend fica em <see cref="MercadoPagoOptions.FrontendBaseUrl"/>.
/// </summary>
public sealed class BillingOptions
{
    public const string SectionName = "Billing";

    /// <summary>Gateway gravado em checkouts e assinaturas novas.</summary>
    public const string Provider = "mercado_pago";

    /// <summary>Tela de assinatura do app (o Mercado Pago não tem portal de cobrança hospedado).</summary>
    public string PortalReturnPath { get; set; } = "/assinatura";
}
