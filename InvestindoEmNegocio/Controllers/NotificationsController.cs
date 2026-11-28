using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Infrastructure.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InvestindoEmNegocio.Controllers;

[ApiController]
[Route("api/v1/notifications")]
[Authorize(Policy = AppAuthorizationPolicies.FeatureNotificationsAccess)]
public class NotificationsController(
    INotificationQueryService notificationQueryService,
    INotificationGenerationService notificationGenerationService,
    INotificationCommandService notificationCommandService) : AuthenticatedControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool unreadOnly = false, [FromQuery] int? limit = 50, CancellationToken cancellationToken = default)
    {
        var userId = GetUserId();
        var items = await notificationQueryService.ListAsync(userId, unreadOnly, limit, cancellationToken);
        return Ok(items);
    }

    [HttpPost("generate")]
    public async Task<IActionResult> Generate(CancellationToken cancellationToken = default)
    {
        var userId = GetUserId();
        var count = await notificationGenerationService.GenerateAsync(userId, cancellationToken);
        return Ok(new { created = count });
    }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken cancellationToken = default)
    {
        var userId = GetUserId();
        // De outro usuário ou inexistente: 404 (antes respondia 204 sem ter feito nada).
        return await notificationCommandService.MarkAsReadAsync(userId, id, cancellationToken) ? NoContent() : NotFound();
    }

}
