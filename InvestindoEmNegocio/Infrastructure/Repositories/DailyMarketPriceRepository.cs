using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace InvestindoEmNegocio.Infrastructure.Repositories;

public sealed class DailyMarketPriceRepository(InvestDbContext context) : IDailyMarketPriceRepository
{
    public async Task<IReadOnlyList<TrackedInvestmentAsset>> ListTrackedAssetsAsync(CancellationToken cancellationToken)
        => await context.InvestmentPositions.AsNoTracking()
            .Where(x => x.Quantity > 0 && context.Users.Any(u => u.Id == x.UserId && u.IsActive))
            .Select(x => new TrackedInvestmentAsset(x.Asset, x.Type, x.Currency)).Distinct().ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DailyMarketPrice>> ReadAsync(IReadOnlyCollection<string> symbols, DateOnly from, CancellationToken cancellationToken)
        => await context.Set<DailyMarketPrice>().AsNoTracking()
            .Where(x => symbols.Contains(x.Symbol) && x.Date >= from)
            .OrderBy(x => x.Date).ToListAsync(cancellationToken);

    public async Task<int> UpsertAsync(IReadOnlyCollection<DailyMarketPrice> prices, CancellationToken cancellationToken)
    {
        // ON CONFLICT é atômico também quando duas instâncias do robô concorrem.
        // Transação por fonte: uma falha não deixa importação pela metade.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var changed = 0;
        foreach (var p in prices)
        {
            changed += await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO daily_market_prices ("Symbol", "Date", "Close", "Currency", "Source", "CollectedAtUtc")
                VALUES ({p.Symbol}, {p.Date}, {p.Close}, {p.Currency}, {p.Source}, {p.CollectedAtUtc})
                ON CONFLICT ("Symbol", "Date") DO UPDATE SET
                    "Close" = EXCLUDED."Close", "Source" = EXCLUDED."Source", "CollectedAtUtc" = EXCLUDED."CollectedAtUtc"
                WHERE daily_market_prices."Currency" = EXCLUDED."Currency"
                  AND (daily_market_prices."Close" <> EXCLUDED."Close" OR daily_market_prices."Source" <> EXCLUDED."Source")
                """, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return changed;
    }
}
