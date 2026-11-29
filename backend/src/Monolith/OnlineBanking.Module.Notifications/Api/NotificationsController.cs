using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OnlineBanking.Infrastructure.Http;
using OnlineBanking.Module.Notifications.Application.Dtos;
using OnlineBanking.Module.Notifications.Application.Services;

namespace OnlineBanking.Module.Notifications.Api;

[ApiController]
[Authorize]
[Route("api/v1/notifications")]
public sealed class NotificationsController(NotificationsService notificationsService) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> ListMyNotifications(
        [FromQuery] bool unreadOnly = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var result = await notificationsService.ListMyNotificationsAsync(unreadOnly, page, pageSize, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpPatch("{notificationId:guid}/read")]
    public async Task<IActionResult> MarkAsRead(Guid notificationId, CancellationToken cancellationToken)
    {
        var result = await notificationsService.MarkAsReadAsync(notificationId, cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpGet("preferences")]
    public async Task<IActionResult> GetPreferences(CancellationToken cancellationToken)
    {
        var result = await notificationsService.GetMyPreferencesAsync(cancellationToken);
        return result.ToActionResult(HttpContext);
    }

    [HttpPut("preferences")]
    public async Task<IActionResult> UpdatePreferences(
        [FromBody] UpdateNotificationPreferencesRequest request,
        CancellationToken cancellationToken)
    {
        var result = await notificationsService.UpdateMyPreferencesAsync(request, cancellationToken);
        return result.ToActionResult(HttpContext);
    }
}
