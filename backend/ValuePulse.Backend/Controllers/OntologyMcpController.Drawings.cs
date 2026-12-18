using System.Text.Json;
using System.Text.Json.Nodes;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>WorkIQ drawings over MCP: the same service, permissions and audit as the REST routes.</summary>
public sealed partial class OntologyMcpController
{
    private const string DrawingSource =
        "Send either 'mermaid' (flowchart, sequence or class diagram text; it is drawn when someone with edit access first opens the drawing) or 'excalidraw' (Excalidraw JSON with an elements array).";

    private static readonly (string Name, string Description, JsonObject Schema)[] DrawingTools =
    {
        ("create_drawing", "Create a drawing (flow or architecture diagram) in your WorkIQ, private to you until shared. " + DrawingSource,
            Schema(("name", "string", "Drawing name", true), ("mermaid", "string", "Mermaid text", false), ("excalidraw", "object", "Excalidraw JSON", false))),
        ("get_drawing", "A drawing's Excalidraw JSON, Mermaid text, description in words, version and your role on it.",
            Schema(("drawing_id", "string", "Drawing id", true))),
        ("update_drawing", "Save a new version of a drawing you can edit. " + DrawingSource + " New Mermaid text keeps the shapes people placed until it is redrawn.",
            Schema(("drawing_id", "string", "Drawing id", true), ("mermaid", "string", "Mermaid text", false), ("excalidraw", "object", "Excalidraw JSON", false),
                ("base_version", "integer", "The version you read (send it: the save is refused if the drawing changed since)", false))),
        ("comment_drawing", "Comment on a drawing (you need comment access).",
            Schema(("drawing_id", "string", "Drawing id", true), ("text", "string", "The comment", true), ("reply_to", "string", "Thread id to reply to", false))),
        ("export_drawing", "The PNG or SVG picture of a drawing's current version. Not available until the drawing has been drawn in WorkIQ.",
            Schema(("drawing_id", "string", "Drawing id", true), ("format", "string", "png (default) or svg", false))),
    };

    /// <summary>What the audit log keeps of a drawing call: which drawing and how, never its content or comment text.</summary>
    private static string DrawingAuditArguments(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object) return "";
        var kept = new JsonObject();
        foreach (var p in args.EnumerateObject())
            kept[p.Name] = p.Name is "drawing_id" or "name" or "format" or "base_version" or "reply_to"
                ? JsonNode.Parse(p.Value.GetRawText())
                : "(not logged)";
        return kept.ToJsonString();
    }

    private async Task<JsonObject> CallDrawingAsync(string name, JsonElement args, CancellationToken ct)
    {
        void Need(string permission)
        {
            if (!JwtScopeClaims.HasScope(User, "workiq", permission)) throw new UnauthorizedAccessException("Your role doesn't allow this in WorkIQ.");
        }
        bool Has(string key, out JsonElement value)
        {
            value = default;
            return args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out value) && value.ValueKind != JsonValueKind.Null;
        }
        string? Text(string key) => Has(key, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : null;
        Guid Id() => Guid.TryParse(Text("drawing_id"), out var g) ? g : throw new McpError(-32602, "drawing_id is required.");
        WorkIqDrawingPayload Payload() => new()
        {
            Name = Text("name"), Mermaid = Text("mermaid"),
            Excalidraw = Has("excalidraw", out var scene) ? scene : null,
            BaseVersion = int.TryParse(Text("base_version"), out var v) ? v : null,
        };

        // a call missing what every such call needs is malformed, whoever sends it
        if (name != "create_drawing") Id();
        else if (!Has("mermaid", out _) && !Has("excalidraw", out _)) throw new McpError(-32602, "Send 'mermaid' or 'excalidraw'.");
        try
        {
            // permission first: a caller without WorkIQ access gets the refusal, nothing else is looked at
            Need("workiqAccess");
            var services = HttpContext.RequestServices;
            var drawings = services.GetRequiredService<WorkIqDrawings>();
            var (company, user) = (_user.CompanyId, _user.UserId);
            switch (name)
            {
                case "create_drawing":
                    Need("workiqFileCreate");
                    return Result(await drawings.CreateAsync(company, user, Payload(), ct));
                case "get_drawing":
                    return Result(await drawings.GetAsync(company, user, Id(), ct));
                case "update_drawing":
                    return Result(await drawings.UpdateAsync(company, user, Id(), Payload(), ct));
                case "comment_drawing":
                {
                    var id = Id();
                    // drawings only, and the caller's role on this drawing is checked here, at the entry point:
                    // viewing is not commenting
                    var drawing = await drawings.GetAsync(company, user, id, ct);
                    if (WorkIqService.Rank(drawing.Role) < WorkIqService.Commenter)
                        throw new WorkIqException(403, "You need comment access on this drawing to comment on it.");
                    var input = new WorkIqComments.CreateInput { Text = Text("text") ?? "", ParentId = Guid.TryParse(Text("reply_to"), out var p) ? p : null };
                    var made = await services.GetRequiredService<WorkIqComments>().CreateAsync(company, user, id, input, ct);
                    return Result(made.Thread);
                }
                default:   // export_drawing
                {
                    var (bytes, file, type) = await drawings.ExportAsync(company, user, Id(), Text("format"), ct);
                    JsonObject content = type == "image/png"
                        ? new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(bytes), ["mimeType"] = type }
                        : new JsonObject { ["type"] = "text", ["text"] = System.Text.Encoding.UTF8.GetString(bytes) };
                    return new JsonObject { ["content"] = new JsonArray(content), ["isError"] = false };
                }
            }
        }
        // the audit row says what happened: a refusal is never recorded as a success
        catch (WorkIqException e) { return Refused(e.Message, e.Status == 403 ? "denied" : "failed"); }
        catch (UnauthorizedAccessException e) { return Refused(e.Message, "denied"); }
    }
}
