using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ValuePulse.Backend.API.Services.WorkIq;

namespace GroundTests;

/// PulseIQ router decisions in WorkIQ, catalog/file search, and the Word polisher (WORKIQ_ROUTER_OUT).
public class WorkIqRouterLive
{
    private sealed class Factory : WebApplicationFactory<ValuePulse.Backend.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder b) { b.UseEnvironment("Development"); b.ConfigureServices(s => s.RemoveAll<IHostedService>()); }
    }

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("WORKIQ_ROUTER_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var a = scope.ServiceProvider.GetRequiredService<WorkIqAssistant>();
        var cases = new (string Kind, string Prompt, bool Sources, string Want)[]
        {
            ("document", "Make this document look professional", false, "polish"),
            ("spreadsheet", "beautify this sheet", false, "polish"),
            ("presentation", "Polish this deck", false, "polish"),
            ("document", "Summarize this document in five bullets", false, "write"),
            ("document", "Find the Q3 fleet report", false, "search_files"),
            ("document", "Which data products have loan data?", false, "search_catalog"),
            ("spreadsheet", "Get revenue by region for the last 12 months", false, "find_data"),
            ("document", "Conduct deep research on airline disruption and its impact", true, "research"),
            ("spreadsheet", "monthly cancellations by airport", true, "find_data"),
            ("document", "Translate this into French", false, "write"),
        };
        foreach (var c in cases)
        {
            var r = await a.RouteAsync(2, c.Kind, c.Prompt, c.Sources, CancellationToken.None);
            log.Add($"{(r.Name == c.Want ? "ok  " : "FAIL")} [{c.Kind}{(c.Sources ? "+source" : "")}] \"{c.Prompt}\" → {r.Name} ({r.Why})");
        }
        var cat = await a.SearchAsync(2, 2, "catalog", "loan default status", CancellationToken.None);
        log.Add($"{(cat.Count > 0 ? "ok  " : "FAIL")} catalog search 'loan default status': {string.Join("; ", cat.Take(4).Select(h => $"{h.Type}:{h.Name}#{h.Id}"))}");
        var files = await a.SearchAsync(2, 2, "files", "loan default rate", CancellationToken.None);
        log.Add($"{(files.Any(h => h.Name == "Report.docx") ? "ok  " : "FAIL")} file search 'loan default rate': {string.Join("; ", files.Take(3).Select(h => $"{h.Type}:{h.Name}"))}");
        var input = await File.ReadAllBytesAsync(Path.Combine(Environment.GetEnvironmentVariable("WORKIQ_SAMPLES")!, "fleet.docx"));
        var output = WorkIqPolisher.PolishDocx(input, "Ocean", "Fleet review");
        await File.WriteAllBytesAsync(Path.Combine(Path.GetDirectoryName(outPath)!, "polished-fleet.docx"), output);
        log.Add($"ok   polished fleet.docx: {input.Length} → {output.Length} bytes");
        File.WriteAllLines(outPath, log);
    }
}
