using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;

namespace InvestindoEmNegocio.Infrastructure.Services;

public sealed class CryptoDailyMarketDataSource(IHttpClientFactory factory) : IDailyMarketDataSource
{
    public string Name => "crypto";
    public async Task<IReadOnlyList<DailyMarketPrice>> FetchAsync(IReadOnlyCollection<DailyMarketInstrument> instruments, DateOnly today, CancellationToken cancellationToken)
    {
        var client = factory.CreateClient("MarketDaily");
        var result = new List<DailyMarketPrice>();
        foreach (var i in instruments)
        {
            // Confirma a moeda na ficha do par; USDT nunca é tratado como USD ou BRL.
            if (!Regex.IsMatch(i.ExternalId, "^[A-Z0-9]{5,30}$")) throw new InvalidDataException("Par cripto inválido.");
            using var infoFile = await MarketDataFiles.DownloadAsync(client,
                $"https://data-api.binance.vision/api/v3/exchangeInfo?symbol={i.ExternalId}", cancellationToken);
            using var info = await JsonDocument.ParseAsync(infoFile, cancellationToken: cancellationToken);
            var pair = info.RootElement.GetProperty("symbols").EnumerateArray().Single();
            if (pair.GetProperty("quoteAsset").GetString() != i.Currency) throw new InvalidDataException("Moeda do par diverge do cadastro.");
            using var file = await MarketDataFiles.DownloadAsync(client,
                $"https://data-api.binance.vision/api/v3/klines?symbol={i.ExternalId}&interval=1d&limit=60", cancellationToken);
            using var json = await JsonDocument.ParseAsync(file, cancellationToken: cancellationToken);
            foreach (var candle in json.RootElement.EnumerateArray())
            {
                var date = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(candle[0].GetInt64()).UtcDateTime);
                // Nunca salva a vela de hoje, que ainda está aberta. Fechamento em UTC.
                if (date >= today) continue;
                if (!decimal.TryParse(candle[4].GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var close) || close <= 0) continue;
                result.Add(new(i.Symbol, date, close, i.Currency, "Binance Spot (fechamento UTC)"));
            }
        }
        return result;
    }
}
