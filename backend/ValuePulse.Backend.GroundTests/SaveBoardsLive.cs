using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.BI.Input;

namespace GroundTests;

/// <summary>
/// Saves generated (draft) ContextLift boards into PulseBI through the app's own Save path (BiController.SaveBoard),
/// then refreshes each so it opens with data. SAVE_BOARDS = "label|path.json;label|path.json", SAVE_OUT = log file.
/// </summary>
public class SaveBoardsLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("SAVE_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        using var f = new DashboardLive.Factory();
        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        foreach (var item in Environment.GetEnvironmentVariable("SAVE_BOARDS")!.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var (label, path) = (item.Split('|')[0], item.Split('|')[1]);
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                var result = root.GetProperty("result");
                var request = JsonSerializer.Deserialize<BoardGenRequest>(result.GetRawText(), opts)!;
                request.Id = null!;
                request.Name = $"[{label}] {request.Name}";
                request.Note = $"ContextLift Bench {root.GetProperty("id").GetString()} repeat {root.GetProperty("repeat").GetInt32() + 1}, built by ValuePulse with every AI component on {root.GetProperty("model").GetString()}.";
                request.Sources = new List<SourceGenDto> { new() { From = "product", Entity = root.GetProperty("product").GetInt64().ToString() } };

                using var scope = f.Services.CreateScope();
                var ctl = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.BiController>(scope.ServiceProvider);
                ctl.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider } };
                var saved = await ctl.SaveBoard(request);
                var body = JsonSerializer.Serialize((saved as ObjectResult)?.Value);
                using var sd = JsonDocument.Parse(body);
                var key = FindKey(sd.RootElement);
                var refresh = key == null ? null : await ctl.RefreshBoard(key);
                log.Add($"{label} {root.GetProperty("id").GetString()}: saved {(saved as ObjectResult)?.StatusCode ?? 200} key={key} refresh={(refresh as ObjectResult)?.StatusCode ?? (refresh == null ? 0 : 200)} name=\"{request.Name}\"");
            }
            catch (Exception ex) { log.Add($"{label} {path}: ERROR {ex.GetType().Name}: {ex.Message}"); }
            File.WriteAllLines(outPath, log);
        }
    }

    private static string? FindKey(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in new[] { "key", "Key", "_key", "id", "Id" })
                if (e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s)
                    return s.Contains('/') ? s.Split('/')[1] : s;
            foreach (var p in e.EnumerateObject())
                if (FindKey(p.Value) is { } k) return k;
        }
        return null;
    }
}
