using System.Text.RegularExpressions;
using InvestindoEmNegocio.Domain.Enums;

namespace InvestindoEmNegocio.Application.Services;

public sealed class DailyMarketDataOptions
{
    public const string SectionName = "MarketData:Daily";
    public bool Enabled { get; set; } = true;
    public bool B3Enabled { get; set; }
    public bool CryptoEnabled { get; set; }
    public int B3LookbackDays { get; set; } = 10;
    public List<DailyMarketInstrument> Instruments { get; set; } = [];

    public DailyMarketInstrument? Resolve(string asset, InvestmentType type, string currency)
    {
        var mapped = Instruments.FirstOrDefault(i => string.Equals(i.Asset, asset.Trim(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(i.Currency, currency, StringComparison.OrdinalIgnoreCase));
        if (mapped is not null) return mapped;
        if (type is InvestmentType.ACOES or InvestmentType.FUNDOS && currency == "BRL")
        {
            var match = Regex.Match(asset.ToUpperInvariant(), @"(?<![A-Z0-9])[A-Z]{4}[0-9]{1,2}(?![A-Z0-9])");
            if (match.Success) return new DailyMarketInstrument { Asset = asset, Symbol = match.Value, ExternalId = match.Value, Source = "b3" };
        }
        if (type == InvestmentType.FUNDOS && currency == "BRL")
        {
            var cnpj = Regex.Match(asset, @"(?<![0-9])(?:[0-9]{2}\.[0-9]{3}\.[0-9]{3}/[0-9]{4}-[0-9]{2}|[0-9]{14})(?![0-9])");
            if (cnpj.Success)
            {
                var id = string.Concat(cnpj.Value.Where(char.IsAsciiDigit));
                return new DailyMarketInstrument { Asset = asset, Symbol = "CVM:" + id, ExternalId = id, Source = "cvm" };
            }
        }
        if (type == InvestmentType.CRIPTO && Regex.IsMatch(asset.Trim().ToUpperInvariant(), @"^[A-Z0-9]{2,10}$"))
        {
            var pair = asset.Trim().ToUpperInvariant() + currency;
            return new DailyMarketInstrument { Asset = asset, Symbol = pair, ExternalId = pair, Currency = currency, Source = "crypto" };
        }
        return null;
    }
}

public sealed class DailyMarketInstrument
{
    // Asset é o nome exato cadastrado na posição; não envia dados pessoais à fonte.
    public string Asset { get; set; } = "";
    public string Symbol { get; set; } = "";
    public string Source { get; set; } = "";
    public string ExternalId { get; set; } = "";
    public string Currency { get; set; } = "BRL";
}
