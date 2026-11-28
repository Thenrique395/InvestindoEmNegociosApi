using Microsoft.Extensions.Caching.Memory;

namespace InvestindoEmNegocio.Application.Services;

/// <summary>
/// Versão dos dados financeiros de cada usuário, usada na chave do cache das análises (saldo real,
/// projeção, dívidas, patrimônio, risco, insights, assinaturas). Qualquer gravação que mexe em dado
/// do usuário troca a versão e o cache anterior deixa de ser usado. Antes, os resumos ficavam
/// 5 minutos sem refletir pagamentos e lançamentos novos (achado pela bateria, parte J).
/// </summary>
public static class AnalyticsCacheVersion
{
    private static string Key(Guid userId) => $"analytics-version:{userId:N}";

    public static string Current(IMemoryCache cache, Guid userId) =>
        cache.TryGetValue(Key(userId), out string? version) && version is not null ? version : "0";

    public static void Bump(IMemoryCache cache, Guid userId) =>
        cache.Set(Key(userId), Guid.NewGuid().ToString("N"), TimeSpan.FromHours(6));
}
