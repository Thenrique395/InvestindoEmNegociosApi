using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace InvestindoEmNegocio.Application.Services;

public class InvestmentMarketEnrichmentService(
    IMarketDataService marketDataService,
    ILogger<InvestmentMarketEnrichmentService> logger,
    IOptions<DailyMarketDataOptions>? dailyOptions = null) : IInvestmentMarketEnrichmentService
{
    private string? ResolveSymbol(InvestmentPositionDto item) =>
        (dailyOptions?.Value ?? new DailyMarketDataOptions()).Resolve(item.Asset, item.Type, item.Currency)?.Symbol;

    private readonly ILogger<InvestmentMarketEnrichmentService> _logger = logger;

    public async Task<List<InvestmentPositionDto>> EnrichWithMarketAsync(List<InvestmentPositionDto> items, CancellationToken cancellationToken = default)
    {
        if (items.Count == 0) return items;

        var symbols = items
            .Select(i => ResolveSymbol(i))
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (symbols.Length == 0) return items;

        IReadOnlyDictionary<string, MarketSnapshotResponse> snapshots;
        try
        {
            snapshots = await marketDataService.GetSnapshotsAsync(symbols, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Falha ao enriquecer posições com dados de mercado.");
            return items;
        }

        if (snapshots.Count == 0) return items;

        return items.Select(item =>
        {
            var symbol = ResolveSymbol(item);
            if (string.IsNullOrWhiteSpace(symbol) || !snapshots.TryGetValue(symbol, out var snap)
                || !string.Equals(item.Currency, snap.Currency, StringComparison.OrdinalIgnoreCase))
                return item;

            return item with
            {
                MarketSymbol = snap.Symbol,
                MarketPrice = snap.Price,
                MarketChangePercent = snap.ChangePercent,
                MarketName = snap.Name,
                MarketLogoUrl = snap.LogoUrl,
                MarketSource = snap.Source,
                MarketProvider = snap.ProviderLabel,
                MarketAsOf = snap.LastUpdatedUtc.HasValue ? DateOnly.FromDateTime(snap.LastUpdatedUtc.Value.UtcDateTime) : null
            };
        }).ToList();
    }
}
