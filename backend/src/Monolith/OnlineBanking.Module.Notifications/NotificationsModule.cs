using Microsoft.Extensions.DependencyInjection;
using OnlineBanking.Module.Notifications.Application.Services;

namespace OnlineBanking.Module.Notifications;

public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services)
    {
        services.AddScoped<NotificationsService>();
        return services;
    }
}
