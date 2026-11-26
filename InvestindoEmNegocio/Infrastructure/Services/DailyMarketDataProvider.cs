using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;

namespace InvestindoEmNegocio.Infrastructure.Services;

public sealed class DailyMarketDataProvider(IDailyMarketPriceRepository repository, TimeProvider clock) : IMarketDataProvider
{
    public string Name => "daily";
    public bool IsEstimated => false;

    public async Task<MarketQuoteResponse> GetQuoteAsync(string symbol, CancellationToken cancellationToken = default)
    {
        var snapshots = await GetSnapshotsAsync([symbol], cancellationToken);
        if (snapshots.TryGetValue(symbol, out var s))
            return new(s.Symbol, s.Price, s.ChangePercent, s.Currency, s.Name, s.LastUpdatedUtc, s.Source, false, s.ProviderLabel);
        return new(symbol, null, null, "BRL", null, null, "Cotação diária ainda não disponível", false, "Diário");
    }

    public Task<MarketProfileResponse> GetProfileAsync(string symbol, CancellationToken cancellationToken = default)
        => Task.FromResult(new MarketProfileResponse(symbol, null, null, null, null, null, "Sem dados fundamentalistas na fonte diária", false, "Diário"));

    public async Task<MarketHistoryResponse> GetHistoryAsync(string symbol, string period = "6mo", CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var months = period switch { "1mo" => 1, "3mo" => 3, "1y" => 12, "2y" => 24, "5y" => 60, _ => 6 };
        var prices = await repository.ReadAsync([symbol], today.AddMonths(-months), cancellationToken);
        return new(symbol, period, prices.LastOrDefault()?.Source ?? "Sem histórico diário", false, "Diário",
            prices.Select(p => new MarketHistoryPointResponse(p.Date, p.Close)).ToArray());
    }

    public async Task<IReadOnlyDictionary<string, MarketSnapshotResponse>> GetSnapshotsAsync(IReadOnlyCollection<string> symbols, CancellationToken cancellationToken = default)
    {
        var prices = await repository.ReadAsync(symbols, DateOnly.MinValue, cancellationToken);
        return prices.GroupBy(p => p.Symbol).ToDictionary(g => g.Key, g =>
        {
            var latest = g.OrderByDescending(p => p.Date).Take(2).ToArray();
            var p = latest[0];
            decimal? change = latest.Length > 1 ? (p.Close / latest[1].Close - 1) * 100 : null;
            return new MarketSnapshotResponse(p.Symbol, p.Close, change, p.Currency, null, null,
                new DateTimeOffset(p.Date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)), p.Source, false, "Diário");
        }, StringComparer.OrdinalIgnoreCase);
    }
}
