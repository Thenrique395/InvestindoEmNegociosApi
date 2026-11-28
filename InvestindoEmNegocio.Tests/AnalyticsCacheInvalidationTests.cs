using FluentAssertions;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace InvestindoEmNegocio.Tests;

/// <summary>
/// Os resumos (saldo real, dívidas, assinaturas...) ficavam 5 minutos em cache sem refletir
/// pagamentos e lançamentos novos. Toda gravação de dado do usuário troca a versão do cache dele.
/// </summary>
public class AnalyticsCacheInvalidationTests
{
    [Fact]
    public async Task Gravar_Dado_Do_Usuario_Invalida_So_O_Cache_Dele()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var cache = new MemoryCache(new MemoryCacheOptions());
        var options = new DbContextOptionsBuilder<InvestDbContext>()
            .UseSqlite(conn)
            .AddInterceptors(new AnalyticsCacheInvalidationInterceptor(cache))
            .Options;
        var usuario = Guid.NewGuid();
        var outro = Guid.NewGuid();
        await using var db = new InvestDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var antes = AnalyticsCacheVersion.Current(cache, usuario);
        var antesOutro = AnalyticsCacheVersion.Current(cache, outro);

        db.MoneyPlans.Add(new MoneyPlan(usuario, Guid.NewGuid(), MoneyType.Expense, "Conserto", 350m, ScheduleType.OneTime, new DateOnly(2026, 11, 28)));
        await db.SaveChangesAsync();

        AnalyticsCacheVersion.Current(cache, usuario).Should().NotBe(antes, "o resumo do usuário precisa ser recalculado");
        AnalyticsCacheVersion.Current(cache, outro).Should().Be(antesOutro, "o cache dos outros usuários continua valendo");
    }
}
