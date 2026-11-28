using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Domain.Repositories;

namespace InvestindoEmNegocio.Application.Services;

public sealed class NotificationQueryService(
    IUserNotificationRepository notificationRepository) : INotificationQueryService
{
    public async Task<IReadOnlyList<NotificationDto>> ListAsync(Guid userId, bool unreadOnly, int? limit, CancellationToken cancellationToken = default)
    {
        // limit negativo estourava no Take (500); sem limite ou absurdo vira o padrão da tela.
        var seguro = limit is null or <= 0 ? 50 : Math.Min(limit.Value, 200);
        var items = await notificationRepository.ListByUserAsync(userId, unreadOnly, seguro, cancellationToken);
        return items.Select(NotificationDtoMapper.ToDto).ToList();
    }
}
