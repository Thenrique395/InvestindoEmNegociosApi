namespace InvestindoEmNegocio.Domain.Entities;

// Dado público compartilhado: não pertence a usuário ou espaço.
public sealed class DailyMarketPrice
{
    public string Symbol { get; private set; } = "";
    public DateOnly Date { get; private set; }
    public decimal Close { get; private set; }
    public string Currency { get; private set; } = "BRL";
    public string Source { get; private set; } = "";
    public DateTime CollectedAtUtc { get; private set; }

    private DailyMarketPrice() { }

    public DailyMarketPrice(string symbol, DateOnly date, decimal close, string currency, string source)
    {
        if (string.IsNullOrWhiteSpace(symbol) || symbol.Length > 200) throw new ArgumentException("Identificador inválido.", nameof(symbol));
        if (close <= 0 || decimal.Round(close, 12) <= 0 || close >= 10000000000000000m) throw new ArgumentOutOfRangeException(nameof(close));
        if (string.IsNullOrWhiteSpace(currency) || currency.Length > 10) throw new ArgumentException("Moeda inválida.", nameof(currency));
        if (string.IsNullOrWhiteSpace(source) || source.Length > 100) throw new ArgumentException("Fonte inválida.", nameof(source));
        Symbol = symbol.Trim().ToUpperInvariant();
        Date = date;
        Close = close;
        Currency = currency.Trim().ToUpperInvariant();
        Source = source;
        CollectedAtUtc = DateTime.UtcNow;
    }
}
