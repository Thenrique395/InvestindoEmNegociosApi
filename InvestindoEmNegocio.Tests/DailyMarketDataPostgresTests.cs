using FluentAssertions;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Infrastructure.Data;
using InvestindoEmNegocio.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace InvestindoEmNegocio.Tests;

public sealed class DailyMarketDataPostgresTests
{
    [PostgresFact]
    public async Task Migration_And_Concurrent_Upserts_Should_Preserve_Exact_Prices()
    {
        var connection = Environment.GetEnvironmentVariable("IEN_TEST_POSTGRES")!;
        var schema = "ien_market_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(connection);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await create.ExecuteNonQueryAsync();
        try
        {
            var isolated = new NpgsqlConnectionStringBuilder(connection) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<InvestDbContext>().UseNpgsql(isolated).Options;
            await using var db = new InvestDbContext(options);
            await db.Database.MigrateAsync();
            await db.Database.MigrateAsync();
            var date = new DateOnly(2026, 11, 25);
            var price = new DailyMarketPrice("CVM:00017024000153", date, 45.360755300123m, "BRL", "CVM");
            async Task<int> Save()
            {
                await using var context = new InvestDbContext(options);
                return await new DailyMarketPriceRepository(context).UpsertAsync([price], default);
            }
            var writes = await Task.WhenAll(Save(), Save());
            writes.Sum().Should().Be(1);
            var repo = new DailyMarketPriceRepository(db);
            (await repo.ReadAsync([price.Symbol], date, default)).Should().ContainSingle().Which.Close.Should().Be(price.Close);
            var corrected = new DailyMarketPrice(price.Symbol, date, 46.360755300123m, "BRL", "CVM");
            (await repo.UpsertAsync([corrected], default)).Should().Be(1);
            (await repo.ReadAsync([price.Symbol], date, default)).Should().ContainSingle().Which.Close.Should().Be(corrected.Close);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
