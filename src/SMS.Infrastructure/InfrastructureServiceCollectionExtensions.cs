using Microsoft.Extensions.DependencyInjection;
using SMS.Application.Abstractions;
using SMS.Application.Security;
using SMS.Infrastructure.Environment;
using SMS.Infrastructure.Security;

namespace SMS.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IAppPaths paths)
    {
        services.AddSingleton(paths);
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IPasswordHasher, Argon2idPasswordHasher>();
        services.AddSingleton<UserSession>();
        services.AddSingleton<ICurrentUser>(sp => sp.GetRequiredService<UserSession>());
        return services;
    }
}
