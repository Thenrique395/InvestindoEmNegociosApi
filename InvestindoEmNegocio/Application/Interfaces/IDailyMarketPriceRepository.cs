using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;

namespace InvestindoEmNegocio.Application.Interfaces;

public sealed record TrackedInvestmentAsset(string Asset, InvestmentType Type, string Currency);

public interface IDailyMarketPriceRepository
{
    Task<IReadOnlyList<TrackedInvestmentAsset>> ListTrackedAssetsAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<DailyMarketPrice>> ReadAsync(IReadOnlyCollection<string> symbols, DateOnly from, CancellationToken cancellationToken);
    Task<int> UpsertAsync(IReadOnlyCollection<DailyMarketPrice> prices, CancellationToken cancellationToken);
}
