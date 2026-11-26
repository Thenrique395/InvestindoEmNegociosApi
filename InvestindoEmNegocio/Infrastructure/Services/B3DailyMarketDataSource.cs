using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using Microsoft.Extensions.Options;

namespace InvestindoEmNegocio.Infrastructure.Services;

public sealed class B3DailyMarketDataSource(IHttpClientFactory factory, IOptions<DailyMarketDataOptions> options) : IDailyMarketDataSource
{
    public string Name => "b3";

    public async Task<IReadOnlyList<DailyMarketPrice>> FetchAsync(IReadOnlyCollection<DailyMarketInstrument> instruments, DateOnly today, CancellationToken cancellationToken)
    {
        var result = new List<DailyMarketPrice>();
        var tracked = instruments.ToDictionary(i => i.ExternalId.ToUpperInvariant(), StringComparer.OrdinalIgnoreCase);
        var client = factory.CreateClient("MarketDaily");
        for (var offset = 1; offset <= Math.Clamp(options.Value.B3LookbackDays, 2, 31); offset++)
        {
            var date = today.AddDays(-offset);
            if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            MemoryStream file;
            try
            {
                file = await MarketDataFiles.DownloadAsync(client,
                    $"https://bvmf.bmfbovespa.com.br/InstDados/SerHist/COTAHIST_D{date:ddMMyyyy}.ZIP", cancellationToken);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound) { continue; }
            await using var downloaded = file;
            using var archive = new ZipArchive(downloaded, ZipArchiveMode.Read);
            using var stream = MarketDataFiles.SingleFile(archive).Open();
            using var reader = new StreamReader(stream, Encoding.Latin1);
            string? line;
            while ((line = await reader.ReadLineAsync(cancellationToken)) is not null)
            {
                var price = ParseLine(line, tracked);
                if (price is not null && price.Date == date) result.Add(price);
            }
        }
        return result;
    }

    public static DailyMarketPrice? ParseLine(string line, IReadOnlyDictionary<string, DailyMarketInstrument> tracked)
    {
        // Layout COTAHIST: registro 01, mercado à vista 010. Não mistura opções/fracionário.
        if (line.Length != 245 || !line.StartsWith("01", StringComparison.Ordinal) || line.Substring(24, 3) != "010") return null;
        var ticker = line.Substring(12, 12).Trim();
        if (!tracked.TryGetValue(ticker, out var instrument)) return null;
        if (instrument.Currency != "BRL" || line.Substring(52, 4).Trim() != "R$") return null;
        if (!DateOnly.TryParseExact(line.Substring(2, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || !decimal.TryParse(line.AsSpan(108, 13), NumberStyles.None, CultureInfo.InvariantCulture, out var cents)
            || !int.TryParse(line.AsSpan(210, 7), out var factor) || factor <= 0 || cents <= 0) return null;
        return new(instrument.Symbol, date, cents / 100m / factor, "BRL", "B3 COTAHIST (fechamento sem ajustes)");
    }
}
