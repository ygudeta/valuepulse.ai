using Microsoft.EntityFrameworkCore;

namespace ValuePulse.Backend.API.Services.Sandboxes;

public static class SandboxSetup
{
    public static void AddSandboxes(IServiceCollection services, string? connectionString)
    {
        services.AddDbContext<SandboxDbContext>(options => options.UseNpgsql(connectionString));
        services.AddSingleton<SandboxCoordinator>();
        services.AddSingleton<ISandboxProcessRunner, SandboxProcessRunner>();
        services.AddSingleton<ISandboxProvider, LocalDockerProvider>();
        services.AddSingleton<ISandboxCheckout, SandboxGitCheckout>();
        services.AddScoped<SandboxService>();
        services.AddHostedService<SandboxSweeper>();
    }
}
