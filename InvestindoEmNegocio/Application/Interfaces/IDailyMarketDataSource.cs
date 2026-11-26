using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;

namespace InvestindoEmNegocio.Application.Interfaces;

public interface IDailyMarketDataSource
{
    string Name { get; }
    Task<IReadOnlyList<DailyMarketPrice>> FetchAsync(IReadOnlyCollection<DailyMarketInstrument> instruments, DateOnly today, CancellationToken cancellationToken);
}
