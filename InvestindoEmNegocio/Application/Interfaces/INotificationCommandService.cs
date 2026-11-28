namespace InvestindoEmNegocio.Application.Interfaces;

public interface INotificationCommandService
{
    /// <returns><c>false</c> quando a notificação não existe ou é de outro usuário.</returns>
    Task<bool> MarkAsReadAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken = default);
}
