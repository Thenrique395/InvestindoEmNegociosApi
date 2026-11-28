using InvestindoEmNegocio.Application.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;

namespace InvestindoEmNegocio.Infrastructure.Data;

/// <summary>
/// Depois de cada gravação bem-sucedida, invalida o cache das análises dos usuários cujos dados
/// mudaram (toda entidade com UserId). Um ponto só, em vez de lembrar em cada serviço.
/// </summary>
public sealed class AnalyticsCacheInvalidationInterceptor(IMemoryCache cache) : SaveChangesInterceptor
{
    private readonly HashSet<Guid> pendentes = [];

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Capturar(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Capturar(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Liberar();
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Liberar();
        return base.SavedChanges(eventData, result);
    }

    private void Capturar(DbContext? context)
    {
        if (context is null) return;
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            var prop = entry.Metadata.FindProperty("UserId");
            if (prop is null) continue;
            if (entry.Property("UserId").CurrentValue is Guid userId && userId != Guid.Empty)
                pendentes.Add(userId);
        }
    }

    private void Liberar()
    {
        foreach (var userId in pendentes) AnalyticsCacheVersion.Bump(cache, userId);
        pendentes.Clear();
    }
}
