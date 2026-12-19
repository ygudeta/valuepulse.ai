using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.API.Services.BoardDelivery;

/// <summary>
/// A person's saved view of a dashboard: the page, filter values (including marks picked by click) and drill level
/// they set, under a name. It belongs to its creator; nobody else can read, change or apply it. It holds only board
/// state, never data values or access information.
/// </summary>
public sealed class BoardViewDoc : ArangoVertex
{
    [JsonPropertyName("boardId")] public string BoardId { get; set; } = "";
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("isDefault")] public bool IsDefault { get; set; }
    /// <summary>The board state as JSON: { page?, filters?, drill? } (see <see cref="BoardDeliveryService.CleanState"/>).</summary>
    [JsonPropertyName("stateJson")] public string StateJson { get; set; } = "{}";
    [JsonPropertyName("createdById")] public long CreatedById { get; set; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class BoardViewInput
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("isDefault")] public bool? IsDefault { get; set; }
    [JsonPropertyName("state")] public JsonElement? State { get; set; }
}

public sealed partial class BoardDeliveryService
{
    public const string ViewCollection = "BoardView";
    private const int MaxViewsPerBoard = 50;
    private const int MaxStateChars = 20_000;

    private static object ViewDto(BoardViewDoc v) => new
    {
        id = v.Key,
        name = v.Name,
        isDefault = v.IsDefault,
        state = JsonSerializer.Deserialize<JsonElement>(v.StateJson),
        updatedAt = v.UpdatedAt,
    };

    private async Task<List<BoardViewDoc>> MyViewsAsync(string boardId)
    {
        await EnsureAsync();
        return await _arango.QueryAsync<BoardViewDoc>(
            "FOR v IN @@c FILTER v.boardId == @b AND v.companyId == @co AND v.createdById == @u SORT v.name RETURN v",
            new Dictionary<string, object> { { "@c", ViewCollection }, { "b", Key(boardId) }, { "co", _user.CompanyId }, { "u", _user.UserId } });
    }

    /// <summary>The signed-in user's own views of this board. Other people's views are never listed.</summary>
    public async Task<object> ListViewsAsync(string boardId) =>
        new { views = (await MyViewsAsync(boardId)).Select(ViewDto).ToList() };

    /// <summary>Only the board state is kept: a page id, the filter values and the drill address. Anything else is dropped.</summary>
    public static string CleanState(JsonElement? state)
    {
        var o = new Dictionary<string, object?>();
        if (state is { ValueKind: JsonValueKind.Object } s)
        {
            if (s.TryGetProperty("page", out var p) && p.ValueKind == JsonValueKind.String && p.GetString() is { Length: > 0 and <= 100 } page) o["page"] = page;
            if (s.TryGetProperty("drill", out var d) && d.ValueKind == JsonValueKind.String && d.GetString() is { Length: > 0 } drill) o["drill"] = drill;
            if (s.TryGetProperty("filters", out var f) && f.ValueKind == JsonValueKind.Object)
            {
                var filters = new Dictionary<string, object>();
                foreach (var prop in f.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Array)
                        filters[prop.Name] = prop.Value.EnumerateArray().Where(x => x.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                            .Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : x.GetRawText()).Take(200).ToList();
                    else if (prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        var range = new Dictionary<string, object?>();
                        foreach (var k in new[] { "min", "max", "preset" })
                            if (prop.Value.TryGetProperty(k, out var rv) && rv.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                                range[k] = rv.ValueKind == JsonValueKind.String ? rv.GetString() : rv.GetDouble();
                        filters[prop.Name] = range;
                    }
                }
                o["filters"] = filters;
            }
        }
        var json = JsonSerializer.Serialize(o);
        if (json.Length > MaxStateChars) throw new DeliveryException(400, "This view is too large to save.");
        return json;
    }

    private static string CleanName(string? name, bool required)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0 && required) throw new DeliveryException(400, "Give the view a name.");
        if (n.Length > 60) throw new DeliveryException(400, "Use a name of 60 characters or fewer.");
        return n;
    }

    public async Task<object> SaveViewAsync(string boardId, string? key, BoardViewInput input)
    {
        await EnsureAsync();
        await BoardAsync(boardId);
        var mine = await MyViewsAsync(boardId);
        BoardViewDoc doc;
        if (key == null)
        {
            if (mine.Count >= MaxViewsPerBoard) throw new DeliveryException(400, $"You can keep up to {MaxViewsPerBoard} views per dashboard. Delete one first.");
            doc = new BoardViewDoc { Key = NewKey(), BoardId = Key(boardId), CompanyId = _user.CompanyId, CreatedById = _user.UserId };
        }
        else
            doc = mine.FirstOrDefault(v => v.Key == key) ?? throw new DeliveryException(404, "Not found.");
        if (key == null || input.Name != null)
        {
            var name = CleanName(input.Name, true);
            if (mine.Any(v => v.Key != doc.Key && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new DeliveryException(409, "You already have a view with this name.");
            doc.Name = name;
        }
        if (input.State != null || key == null) doc.StateJson = CleanState(input.State);
        if (input.IsDefault is bool def)
        {
            doc.IsDefault = def;
            if (def)
                foreach (var other in mine.Where(v => v.Key != doc.Key && v.IsDefault))
                {
                    other.IsDefault = false;
                    await _arango.UpsertVertexAsync(ViewCollection, other.Key, other);
                }
        }
        doc.UpdatedAt = DateTime.UtcNow;
        await _arango.UpsertVertexAsync(ViewCollection, doc.Key, doc);
        return ViewDto(doc);
    }

    /// <summary>The subscriptions and alerts that use this view (so deleting it can say what will fall back to the board default).</summary>
    public async Task<object> ViewUsageAsync(string boardId, string key)
    {
        await EnsureAsync();
        if ((await MyViewsAsync(boardId)).All(v => v.Key != key)) throw new DeliveryException(404, "Not found.");
        var vars = new Dictionary<string, object> { { "b", Key(boardId) }, { "v", key } };
        var subs = await _arango.QueryAsync<BoardSubscriptionDoc>("FOR s IN @@c FILTER s.boardId == @b AND s.viewId == @v RETURN s",
            new Dictionary<string, object>(vars) { { "@c", SubscriptionCollection } });
        var alerts = await _arango.QueryAsync<BoardAlertDoc>("FOR a IN @@c FILTER a.boardId == @b AND a.viewId == @v RETURN a",
            new Dictionary<string, object>(vars) { { "@c", AlertCollection } });
        return new
        {
            subscriptions = subs.Select(s => new { id = s.Key, name = string.IsNullOrWhiteSpace(s.Message) ? $"Subscription ({s.Frequency})" : s.Message }).ToList(),
            alerts = alerts.Select(a => new { id = a.Key, name = a.WidgetName ?? "Alert" }).ToList(),
        };
    }

    /// <summary>Deletes the view. Subscriptions and alerts that used it are kept and fall back to the board default state.</summary>
    public async Task DeleteViewAsync(string boardId, string key)
    {
        await EnsureAsync();
        // Already gone (deleted in another tab, or twice): nothing left to do. Only the creator's own views are ever matched.
        if ((await MyViewsAsync(boardId)).All(v => v.Key != key)) return;
        foreach (var c in new[] { SubscriptionCollection, AlertCollection })
            await _arango.QueryAsync<object>("FOR d IN @@c FILTER d.boardId == @b AND d.viewId == @v UPDATE d WITH { viewId: null } IN @@c OPTIONS { keepNull: true }",
                new Dictionary<string, object> { { "@c", c }, { "b", Key(boardId) }, { "v", key } });
        await _arango.QueryAsync<object>("REMOVE @k IN @@c", new Dictionary<string, object> { { "@c", ViewCollection }, { "k", key } });
    }

    /// <summary>A delivery may only point at one of the creator's own views of this board.</summary>
    private async Task<string?> CheckViewAsync(string boardId, string? viewId)
    {
        if (string.IsNullOrWhiteSpace(viewId)) return null;
        if ((await MyViewsAsync(boardId)).All(v => v.Key != viewId)) throw new DeliveryException(400, "That saved view isn't one of yours.");
        return viewId;
    }

    /// <summary>
    /// The filters of a delivery's view, in the form the board filter service takes. Resolved at send time: a view that is
    /// gone (or not the creator's) gives null, which means the board's default state.
    /// </summary>
    private async Task<Dictionary<string, List<string>>?> ViewFiltersAsync(string? viewId, long creatorId, string boardId)
    {
        if (string.IsNullOrEmpty(viewId)) return null;
        await EnsureAsync();
        var v = (await _arango.QueryAsync<BoardViewDoc>(
            "FOR v IN @@c FILTER v._key == @k AND v.boardId == @b AND v.createdById == @u RETURN v",
            new Dictionary<string, object> { { "@c", ViewCollection }, { "k", viewId }, { "b", Key(boardId) }, { "u", creatorId } })).FirstOrDefault();
        return v == null ? null : FiltersOf(v.StateJson);
    }

    /// <summary>Filter values as the board filter service takes them (a range becomes ">=min" and "&lt;=max").</summary>
    public static Dictionary<string, List<string>> FiltersOf(string stateJson)
    {
        var result = new Dictionary<string, List<string>>();
        using var doc = JsonDocument.Parse(stateJson);
        if (!doc.RootElement.TryGetProperty("filters", out var f) || f.ValueKind != JsonValueKind.Object) return result;
        foreach (var prop in f.EnumerateObject())
        {
            var list = new List<string>();
            if (prop.Value.ValueKind == JsonValueKind.Array)
                list.AddRange(prop.Value.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : x.GetRawText()).Where(x => x.Length > 0));
            else if (prop.Value.ValueKind == JsonValueKind.Object)
            {
                if (prop.Value.TryGetProperty("min", out var min) && Bound(min) is { } lo) list.Add($">={lo}");
                if (prop.Value.TryGetProperty("max", out var max) && Bound(max) is { } hi) list.Add($"<={hi}");
            }
            if (list.Count > 0) result[prop.Name] = list;
        }
        return result;
    }

    private static string? Bound(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String when !string.IsNullOrEmpty(e.GetString()) => e.GetString(),
        JsonValueKind.Number => e.GetDouble().ToString(CultureInfo.InvariantCulture),
        _ => null,
    };
}
