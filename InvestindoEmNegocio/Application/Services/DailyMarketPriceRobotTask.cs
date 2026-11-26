using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Domain.Security;
using Microsoft.Extensions.Options;

namespace InvestindoEmNegocio.Application.Services;

public sealed class DailyMarketPriceRobotTask(
    IDailyMarketPriceRepository repository,
    IEnumerable<IDailyMarketDataSource> sources,
    IOptions<DailyMarketDataOptions> options,
    IOptionsMonitor<ModulesOptions> modules,
    TimeProvider clock,
    ILogger<DailyMarketPriceRobotTask> logger) : IRobotTask
{
    public string Name => "RoboCotacoesDiarias";

    public async Task<RobotTaskExecutionResult> RunAsync(CancellationToken cancellationToken = default)
    {
        if (modules.CurrentValue.IsDisabled(AppModules.Investments))
            return new(0, ZeroItemsReasonCode: "MODULE_DISABLED");
        if (!options.Value.Enabled) return new(0, ZeroItemsReasonCode: "DAILY_MARKET_DISABLED");
        var assets = await repository.ListTrackedAssetsAsync(cancellationToken);
        var instruments = assets.Select(a => options.Value.Resolve(a.Asset, a.Type, a.Currency))
            .OfType<DailyMarketInstrument>().ToArray();
        if (instruments.Length < assets.Count)
            logger.LogWarning("{Count} ativos sem identificador de mercado suportado; valores manuais preservados.", assets.Count - instruments.Length);
        if (instruments.Length == 0)
            return new(0, ZeroItemsReasonCode: assets.Count == 0 ? "NO_TRACKED_ASSETS" : "NO_MAPPED_ASSETS");
        var attempted = 0;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var count = 0;
        var failures = new List<string>();
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (source.Name == "b3" && !options.Value.B3Enabled || source.Name == "crypto" && !options.Value.CryptoEnabled) continue;
            var tracked = instruments.Where(i => string.Equals(i.Source, source.Name, StringComparison.OrdinalIgnoreCase))
                .DistinctBy(i => i.Symbol.ToUpperInvariant()).ToArray();
            if (tracked.Length == 0) continue;
            // Arquivos CVM/Tesouro/B3 são compartilhados. Cripto consulta cada par separadamente:
            // um par indisponível não impede atualizar os demais.
            var batches = source.Name == "crypto" ? tracked.Select(i => new[] { i }).ToArray() : [tracked];
            foreach (var batch in batches)
            {
                attempted++;
                try
                {
                    var prices = await source.FetchAsync(batch, today, cancellationToken);
                    if (prices.Count == 0) throw new InvalidDataException("Fonte não retornou preços para os ativos acompanhados.");
                    count += await repository.UpsertAsync(prices, cancellationToken);
                    var missing = batch.Count(i => !prices.Any(p => p.Symbol.Equals(i.Symbol, StringComparison.OrdinalIgnoreCase)));
                    if (missing > 0) logger.LogWarning("Fonte {Source}: {Count} ativos sem cotação publicada.", source.Name, missing);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    failures.Add(source.Name);
                    logger.LogWarning(ex, "Falha na coleta diária de {Source}; últimas cotações preservadas.", source.Name);
                }
            }
        }
        // O monitor deve registrar falha, inclusive parcial, e permitir nova execução.
        if (failures.Count > 0) throw new InvalidOperationException($"Falha nas fontes: {string.Join(", ", failures)}. {count} cotações gravadas nas demais fontes.");
        return new(count, ZeroItemsReasonCode: count == 0 ? (attempted == 0 ? "SOURCES_DISABLED" : "NO_NEW_MARKET_PRICES") : null);
    }
}
