using System.Globalization;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;

namespace InvestindoEmNegocio.Infrastructure.Services;

public sealed class TreasuryDailyMarketDataSource(IHttpClientFactory factory) : IDailyMarketDataSource
{
    public string Name => "treasury";
    private const string Url = "https://www.tesourotransparente.gov.br/ckan/dataset/df56aa42-484a-4a59-8184-7676580c81e3/resource/796d2059-14e9-44e3-80c9-2d9e30b405c1/download/precotaxatesourodireto.csv";

    public async Task<IReadOnlyList<DailyMarketPrice>> FetchAsync(IReadOnlyCollection<DailyMarketInstrument> instruments, DateOnly today, CancellationToken cancellationToken)
    {
        await using var file = await MarketDataFiles.DownloadAsync(factory.CreateClient("MarketDaily"), Url, cancellationToken);
        return ParseCsv(file, instruments.ToDictionary(i => i.ExternalId, StringComparer.OrdinalIgnoreCase), today, cancellationToken);
    }

    public static IReadOnlyList<DailyMarketPrice> ParseCsv(Stream stream, IReadOnlyDictionary<string, DailyMarketInstrument> tracked, DateOnly today, CancellationToken ct)
    {
        using var rows = MarketDataFiles.Csv(stream, ct).GetEnumerator();
        if (!rows.MoveNext()) throw new InvalidDataException("CSV Tesouro vazio.");
        var header = rows.Current;
        var typeIndex = Array.IndexOf(header, "Tipo Titulo");
        var maturityIndex = Array.IndexOf(header, "Data Vencimento");
        var dateIndex = Array.IndexOf(header, "Data Base");
        // Preço de venda representa o valor de saída do investidor, não preço de aquisição.
        var priceIndex = Array.IndexOf(header, "PU Venda Manha");
        if (typeIndex < 0 || maturityIndex < 0 || dateIndex < 0 || priceIndex < 0) throw new InvalidDataException("Layout Tesouro desconhecido.");
        var result = new List<DailyMarketPrice>();
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        while (rows.MoveNext())
        {
            var row = rows.Current;
            if (row.Length != header.Length) throw new InvalidDataException("Linha Tesouro incompleta.");
            if (!DateOnly.TryParseExact(row[maturityIndex], "dd/MM/yyyy", culture, DateTimeStyles.None, out var maturity)) continue;
            var key = $"{row[typeIndex]}|{maturity:yyyy-MM-dd}";
            if (!tracked.TryGetValue(key, out var instrument) || instrument.Currency != "BRL") continue;
            if (!DateOnly.TryParseExact(row[dateIndex], "dd/MM/yyyy", culture, DateTimeStyles.None, out var date)
                || date >= today || date < today.AddMonths(-2)
                || !decimal.TryParse(row[priceIndex], NumberStyles.Number, culture, out var price) || price <= 0) continue;
            result.Add(new(instrument.Symbol, date, price, "BRL", "Tesouro Direto (PU venda manhã)"));
        }
        return result;
    }
}
