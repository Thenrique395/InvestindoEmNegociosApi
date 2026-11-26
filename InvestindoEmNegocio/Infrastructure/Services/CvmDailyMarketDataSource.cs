using System.Globalization;
using System.IO.Compression;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;

namespace InvestindoEmNegocio.Infrastructure.Services;

public sealed class CvmDailyMarketDataSource(IHttpClientFactory factory) : IDailyMarketDataSource
{
    public string Name => "cvm";
    public async Task<IReadOnlyList<DailyMarketPrice>> FetchAsync(IReadOnlyCollection<DailyMarketInstrument> instruments, DateOnly today, CancellationToken cancellationToken)
    {
        var result = new List<DailyMarketPrice>();
        var tracked = instruments.ToDictionary(i => NormalizeId(i.ExternalId), StringComparer.OrdinalIgnoreCase);
        // Reprocessa M e M-1: recebe retificações e cobre a virada do mês.
        for (var month = 0; month < 2; month++)
        {
            MemoryStream downloaded;
            try
            {
                downloaded = await MarketDataFiles.DownloadAsync(factory.CreateClient("MarketDaily"),
                $"https://dados.cvm.gov.br/dados/FI/DOC/INF_DIARIO/DADOS/inf_diario_fi_{today.AddMonths(-month):yyyyMM}.zip", cancellationToken);
            }
            catch (HttpRequestException ex) when (month == 0 && ex.StatusCode == System.Net.HttpStatusCode.NotFound) { continue; }
            await using var file = downloaded;
            using var zip = new ZipArchive(downloaded, ZipArchiveMode.Read);
            using var stream = MarketDataFiles.SingleFile(zip).Open();
            result.AddRange(ParseCsv(stream, tracked, today, cancellationToken));
        }
        return result;
    }

    public static IReadOnlyList<DailyMarketPrice> ParseCsv(Stream stream, IReadOnlyDictionary<string, DailyMarketInstrument> tracked, DateOnly today, CancellationToken ct)
    {
        using var rows = MarketDataFiles.Csv(stream, ct).GetEnumerator();
        if (!rows.MoveNext()) throw new InvalidDataException("CSV CVM vazio.");
        var header = rows.Current;
        var id = Array.IndexOf(header, "CNPJ_FUNDO_CLASSE");
        if (id < 0) id = Array.IndexOf(header, "CNPJ_FUNDO");
        var subclass = Array.IndexOf(header, "ID_SUBCLASSE");
        var dateIndex = Array.IndexOf(header, "DT_COMPTC");
        var priceIndex = Array.IndexOf(header, "VL_QUOTA");
        if (id < 0 || dateIndex < 0 || priceIndex < 0) throw new InvalidDataException("Layout CVM desconhecido.");
        var result = new List<DailyMarketPrice>();
        while (rows.MoveNext())
        {
            var row = rows.Current;
            if (row.Length != header.Length) throw new InvalidDataException("Linha CVM incompleta.");
            var key = NormalizeId(row[id] + (subclass >= 0 && row[subclass].Length > 0 ? "|" + row[subclass] : ""));
            if (!tracked.TryGetValue(key, out var instrument) || instrument.Currency != "BRL") continue;
            if (!DateOnly.TryParseExact(row[dateIndex], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || date >= today || !decimal.TryParse(row[priceIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out var price) || price <= 0) continue;
            result.Add(new(instrument.Symbol, date, price, "BRL", "CVM Informe Diário (cota)"));
        }
        return result;
    }

    public static string NormalizeId(string value)
    {
        var parts = value.Split('|', 2);
        var cnpj = string.Concat(parts[0].Where(char.IsAsciiDigit));
        return cnpj + (parts.Length > 1 ? "|" + parts[1].Trim() : "");
    }
}
