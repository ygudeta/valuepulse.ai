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
                ("base_version", "integer", "The version you read; refused if the drawing changed since", false))),
        ("comment_drawing", "Comment on a drawing (you need comment access).",
            Schema(("drawing_id", "string", "Drawing id", true), ("text", "string", "The comment", true), ("reply_to", "string", "Thread id to reply to", false))),
        ("export_drawing", "The PNG or SVG picture of a drawing's current version. Not available until the drawing has been drawn in WorkIQ.",
            Schema(("drawing_id", "string", "Drawing id", true), ("format", "string", "png (default) or svg", false))),
    };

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

        var services = HttpContext.RequestServices;
        var drawings = services.GetRequiredService<WorkIqDrawings>();
        var (company, user) = (_user.CompanyId, _user.UserId);
        try
        {
            Need("workiqAccess");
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
                    await drawings.GetAsync(company, user, id, ct);   // drawings only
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
        catch (WorkIqException e) { return Result(new { error = e.Message }, true); }
        catch (UnauthorizedAccessException e) { return Result(new { error = e.Message }, true); }
    }
}
