using FluentAssertions;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Extensions;
using InvestindoEmNegocio.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit.Abstractions;

namespace InvestindoEmNegocio.Tests;

// Usa as mesmas inscrições de DI da API, fontes HTTP reais e PostgreSQL descartável.
// Nenhum hosted service é iniciado; somente o robô solicitado roda via IRobotRunner.
public sealed class DailyMarketRobotLiveTests(ITestOutputHelper output)
{
    [MarketRobotLiveFact]
    public async Task Robot_Should_Collect_Real_Prices_Persist_Enrich_And_Repeat_Without_Duplicates()
    {
        await WithDatabaseAsync(b3Only: false, async services =>
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<InvestDbContext>();
            var positions = await SeedAsync(db, b3Only: false);
            var runner = scope.ServiceProvider.GetRequiredService<IRobotRunner>();
            var first = await runner.RunByNameAsync("RoboCotacoesDiarias");
            first.Should().NotBeNull();
            output.WriteLine($"FIRST RUN: success={first!.Success}; changed={first.ProcessedCount}; durationMs={first.DurationMs}; error={first.Error}");
            first.Success.Should().BeTrue(first.Error);
            first.ProcessedCount.Should().BeGreaterThan(0);
            var prices = await db.DailyMarketPrices.AsNoTracking().ToListAsync();
            prices.Select(p => p.Symbol).Distinct().Should().BeEquivalentTo(["CVM:00017024000153", "TD:SELIC:2027-03-01", "BTCBRL"]);
            prices.Should().OnlyContain(p => p.Close > 0 && p.Currency == "BRL" && p.Date < DateOnly.FromDateTime(DateTime.UtcNow));

            // Leitura pública e enriquecimento usam os serviços reais, consultando o banco.
            var market = scope.ServiceProvider.GetRequiredService<IMarketDataService>();
            foreach (var group in prices.GroupBy(p => p.Symbol))
            {
                var last = group.MaxBy(p => p.Date)!;
                var quote = await market.GetQuoteAsync(group.Key);
                quote.Price.Should().Be(last.Close);
                quote.LastUpdatedUtc!.Value.Date.Should().Be(last.Date.ToDateTime(TimeOnly.MinValue));
                var history = await market.GetHistoryAsync(group.Key, "3mo");
                history.Points.Should().HaveCount(group.Count());
                output.WriteLine($"PRICE: symbol={last.Symbol}; date={last.Date:yyyy-MM-dd}; price={last.Close}; currency={last.Currency}; historyRows={group.Count()}; source={last.Source}");
            }
            var dtos = positions.Select(p => new InvestmentPositionDto(p.Id, p.Type, p.Asset, p.Quantity, p.AvgPrice, p.OpenedAt, p.Account, p.Category, p.Note, [], p.Currency)).ToList();
            var enriched = await scope.ServiceProvider.GetRequiredService<IInvestmentMarketEnrichmentService>().EnrichWithMarketAsync(dtos);
            enriched.Should().OnlyContain(p => p.MarketPrice > 0 && p.MarketAsOf != null && p.MarketSource != null);
            output.WriteLine($"ENRICHMENT: {enriched.Count} positions with price, reference date and source.");

            var second = await runner.RunByNameAsync("RoboCotacoesDiarias");
            second!.Success.Should().BeTrue(second.Error);
            var after = await db.DailyMarketPrices.AsNoTracking().ToListAsync();
            after.Count.Should().Be(after.Select(p => (p.Symbol, p.Date)).Distinct().Count());
            after.Count.Should().BeGreaterThanOrEqualTo(prices.Count);
            (await db.RobotExecutionLogs.CountAsync(x => x.RobotName == "RoboCotacoesDiarias" && x.Success)).Should().Be(2);
            output.WriteLine($"SECOND RUN: success={second.Success}; changed={second.ProcessedCount}; storedRows={after.Count}; duplicateKeys=0; successfulMonitorLogs=2.");
        });
    }

    [MarketRobotLiveFact]
    public async Task B3_Actual_Access_Should_Be_Reported_And_Existing_Prices_Preserved_On_Failure()
    {
        await WithDatabaseAsync(b3Only: true, async services =>
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<InvestDbContext>();
            await SeedAsync(db, b3Only: true);
            // Preço de fixture, apenas para conferir retenção em falha; não é cotação de mercado real.
            var fixture = new DailyMarketPrice("PETR4", DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-30), 30m, "BRL", "TEST FIXTURE - NOT LIVE QUOTE");
            db.DailyMarketPrices.Add(fixture);
            await db.SaveChangesAsync();
            var result = await scope.ServiceProvider.GetRequiredService<IRobotRunner>().RunByNameAsync("RoboCotacoesDiarias");
            var log = await db.RobotExecutionLogs.AsNoTracking().SingleAsync();
            log.Success.Should().Be(result!.Success);
            if (result.Success)
            {
                var actual = await db.DailyMarketPrices.AsNoTracking().Where(p => p.Source != fixture.Source).ToListAsync();
                actual.Should().NotBeEmpty();
                output.WriteLine($"B3 ACCESS: success=true; importedRows={actual.Count}; latestDate={actual.Max(p => p.Date):yyyy-MM-dd}.");
            }
            else
            {
                var saved = await db.DailyMarketPrices.AsNoTracking().SingleAsync();
                saved.Close.Should().Be(fixture.Close);
                saved.Date.Should().Be(fixture.Date);
                saved.Source.Should().Be(fixture.Source);
                log.Error.Should().NotBeNullOrWhiteSpace();
                output.WriteLine($"B3 ACCESS: success=false; monitorError={result.Error}; originalFixturePreserved=true. See HTTP logs for upstream status.");
            }
        });
    }

    private static async Task<List<InvestmentPosition>> SeedAsync(InvestDbContext db, bool b3Only)
    {
        var user = new User("Robot live test", Guid.NewGuid().ToString("N") + "@example.test", "unused-test-hash");
        var space = new Space(user.Id, "Test", isDefault: true);
        db.Users.Add(user); db.Spaces.Add(space);
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(-2);
        var positions = b3Only
            ? new List<InvestmentPosition> { new(user.Id, space.Id, InvestmentType.ACOES, "PETR4", 1, 1, date, "Test", "Test") }
            : new List<InvestmentPosition> {
                new(user.Id, space.Id, InvestmentType.FUNDOS, "00.017.024/0001-53", 1, 1, date, "Test", "Test"),
                new(user.Id, space.Id, InvestmentType.RF, "Tesouro de teste", 1, 1, date, "Test", "Test"),
                new(user.Id, space.Id, InvestmentType.CRIPTO, "BTC", 1, 1, date, "Test", "Test") };
        db.InvestmentPositions.AddRange(positions);
        await db.SaveChangesAsync();
        return positions;
    }

    private static async Task WithDatabaseAsync(bool b3Only, Func<ServiceProvider, Task> run)
    {
        var connection = Environment.GetEnvironmentVariable("IEN_TEST_POSTGRES")!;
        var schema = "ien_robot_live_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(connection);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await create.ExecuteNonQueryAsync();
        try
        {
            var isolated = new NpgsqlConnectionStringBuilder(connection) { SearchPath = schema }.ConnectionString;
            var values = new Dictionary<string, string?> {
                ["ConnectionStrings:Default"] = isolated,
                ["MarketData:Provider"] = "daily",
                ["MarketData:Daily:Enabled"] = "true",
                ["MarketData:Daily:B3Enabled"] = b3Only.ToString(),
                ["MarketData:Daily:CryptoEnabled"] = "true",
                ["MarketData:Daily:B3LookbackDays"] = "2",
                ["MarketData:Daily:Instruments:0:Asset"] = "Tesouro de teste",
                ["MarketData:Daily:Instruments:0:Symbol"] = "TD:SELIC:2027-03-01",
                ["MarketData:Daily:Instruments:0:Source"] = "treasury",
                ["MarketData:Daily:Instruments:0:ExternalId"] = "Tesouro Selic|2027-03-01",
                ["MarketData:Daily:Instruments:0:Currency"] = "BRL" };
            var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(config);
            services.AddLogging(); services.AddMemoryCache(); services.AddHttpContextAccessor();
            services.AddAppOptions(config).AddPersistence(config).AddApplicationDependencies();
            // Preserva o registro real deste robô e não instancia os demais robôs de billing/IA.
            foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IRobotTask) && d.ImplementationType != typeof(DailyMarketPriceRobotTask)).ToArray())
                services.Remove(descriptor);
            await using var provider = services.BuildServiceProvider();
            await using (var scope = provider.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<InvestDbContext>().Database.MigrateAsync();
            await run(provider);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}

public sealed class MarketRobotLiveFactAttribute : FactAttribute
{
    public MarketRobotLiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("IEN_TEST_MARKET_LIVE") != "1"
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IEN_TEST_POSTGRES")))
            Skip = "Requer IEN_TEST_MARKET_LIVE=1 e IEN_TEST_POSTGRES apontando para PostgreSQL descartável.";
    }
}
