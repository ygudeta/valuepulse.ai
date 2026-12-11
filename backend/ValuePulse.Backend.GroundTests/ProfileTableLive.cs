using Microsoft.Extensions.DependencyInjection;

namespace GroundTests;

/// <summary>Profiles one table and builds its value dictionaries (PROFILE_TABLE = table key, PROFILE_OUT = log).</summary>
public class ProfileTableLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("PROFILE_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Service.ValueDictionaryService>();
        var r = await svc.BuildForTableAsync(Environment.GetEnvironmentVariable("PROFILE_TABLE")!, draftMeanings: true, companyId: 2);
        File.WriteAllText(outPath, $"{r.Table}: {r.Columns} columns, {r.Dictionaries} dictionaries, {r.Meanings} meanings | {string.Join("; ", r.Notes)}");
    }
}
