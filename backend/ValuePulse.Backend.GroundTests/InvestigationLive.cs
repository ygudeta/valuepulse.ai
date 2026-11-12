using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.API.Semantic;
using Xunit.Abstractions;

namespace GroundTests;

/// Live run against the local stack (Postgres 5433, shared Arango, Databricks, Anthropic).
/// Only runs when INVESTIGATE_Q is set. Removes every hosted service so no background job runs.
public class InvestigationLive(ITestOutputHelper output)
{
    private sealed class Factory : WebApplicationFactory<ValuePulse.Backend.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(s => s.RemoveAll<IHostedService>());
        }
    }

    [Fact]
    public async Task Run()
    {
        var q = Environment.GetEnvironmentVariable("INVESTIGATE_Q");
        if (string.IsNullOrWhiteSpace(q)) return;
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<IOntologyGraphExplorerService>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = await svc.InvestigateAsync(Environment.GetEnvironmentVariable("INVESTIGATE_PRODUCT") ?? "18", new InvestigationRequest { Question = q, Entity = Environment.GetEnvironmentVariable("INVESTIGATE_ENTITY") });
        var json = JsonSerializer.Serialize(new
        {
            seconds = sw.Elapsed.TotalSeconds,
            r.Reading, r.Headline, r.Highlights, r.NextStep, r.FollowUps, r.NotInData, r.Error, r.Warnings,
            steps = r.Steps.Select(s => new { s.Index, s.EntityName, s.Via, s.Filters, s.Count, s.Measures, s.Breakdowns, s.RankedBy, examples = s.Examples.Select(e => e.Name) }),
        }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Environment.GetEnvironmentVariable("INVESTIGATE_OUT")!, json + "\n\n---SUMMARY---\n" + r.Summary + "\n");
    }
}
