using System.Text.Json;
using System.Text.Json.Nodes;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Wiki move and copy between spaces over MCP: the screen's own service methods, with the caller's rights on both spaces.</summary>
public sealed partial class OntologyMcpController
{
    private static readonly (string Name, string Description, JsonObject Schema)[] WikiOrganiseTools =
    {
        ("move_wiki_page", "Move a wiki page and its pages below it to another space you can edit (you need edit rights on both spaces). If who can read the pages changes, nothing is moved until you call again with confirm=true; ask the person first.",
            Schema(("page_id", "integer", "Wiki page number", true), ("space_id", "integer", "Target wiki space number", true),
                ("parent_id", "integer", "Page in the target space to put it under (default: top level)", false),
                ("confirm", "boolean", "true once the person has accepted the audience change", false))),
        ("copy_wiki_page", "Copy a wiki page (and by default its pages below it) into another space you can edit. The copy carries no comments, verification or history. If who can read the pages changes, nothing is copied until you call again with confirm=true.",
            Schema(("page_id", "integer", "Wiki page number", true), ("space_id", "integer", "Target wiki space number", true),
                ("parent_id", "integer", "Page in the target space to put it under (default: top level)", false),
                ("with_children", "boolean", "Copy the pages below it too (default true)", false),
                ("confirm", "boolean", "true once the person has accepted the audience change", false))),
    };

    private static bool IsWikiOrganiseTool(string? name) => name is "move_wiki_page" or "copy_wiki_page";

    private static void WikiOrganiseIds(JsonElement args)
    {
        foreach (var key in new[] { "page_id", "space_id" })
        {
            var ok = args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var v)
                     && (v.ValueKind == JsonValueKind.Number ? v.TryGetInt64(out _) : v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out _));
            if (!ok) throw new McpError(-32602, $"{key} must be a number.");
        }
    }

    private async Task<JsonObject> CallWikiOrganiseAsync(string name, JsonElement args, CancellationToken ct)
    {
        string? Text(string key) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null
            ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : null;
        long Num(string key) => long.TryParse(Text(key), out var n) ? n : throw new McpError(-32602, $"{key} must be a number.");
        try
        {
            var wiki = HttpContext.RequestServices.GetService<WikiService>() ?? throw new McpError(-32603, "The wiki is not available.");
            var (company, user) = (_user.CompanyId, _user.UserId);
            var (pageId, spaceId) = (Num("page_id"), Num("space_id"));
            long? parent = long.TryParse(Text("parent_id"), out var pr) && pr > 0 ? pr : null;
            var confirm = string.Equals(Text("confirm"), "true", StringComparison.OrdinalIgnoreCase);
            var copy = name == "copy_wiki_page";
            var children = !copy || !string.Equals(Text("with_children"), "false", StringComparison.OrdinalIgnoreCase);
            // the same preview the screen shows; rights on both spaces are checked here and again inside the move/copy
            var pv = await wiki.PreviewAsync(company, user, false, pageId, spaceId, parent, copy, children, ct);
            if (pv.AudienceChanges && !confirm)
                throw new WorkIqException(409, "Who can read these pages changes. Ask the person, then call again with confirm=true. Nothing was changed.");
            if (copy)
            {
                var r = await wiki.CopyToSpaceAsync(company, user, false, pageId, spaceId, parent, children, confirm, ct);
                return Result(new { copied = r.Pages, space = r.SpaceName, pageId = r.PageId });
            }
            var m = await wiki.MoveToSpaceAsync(company, user, false, pageId, spaceId, parent, confirm, ct);
            return Result(new { moved = m.Pages, space = m.SpaceName, pageId = m.PageId });
        }
        // the audit row says what happened: a refusal is never recorded as a success
        catch (WorkIqException e) { return Refused(e.Message, e.Status == 403 ? "denied" : "failed"); }
        catch (UnauthorizedAccessException e) { return Refused(e.Message, "denied"); }
    }
}
