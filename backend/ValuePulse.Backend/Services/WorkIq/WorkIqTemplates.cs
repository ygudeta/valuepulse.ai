namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>Blank files for New and starter templates (embedded resources under Resources/WorkIq).</summary>
public static class WorkIqTemplates
{
    public sealed record Template(string Id, string Kind, string Name, string Description, string File);

    public static readonly IReadOnlyList<Template> All = new[]
    {
        new Template("report", "document", "Report", "Summary, findings and recommendations", "report.docx"),
        new Template("meeting-notes", "document", "Meeting notes", "Agenda, decisions and action items", "meeting-notes.docx"),
        new Template("project-brief", "document", "Project brief", "Goal, scope, timeline and success measures", "project-brief.docx"),
        new Template("budget", "spreadsheet", "Budget", "Budget vs actual with variance", "budget.xlsx"),
        new Template("project-tracker", "spreadsheet", "Project tracker", "Tasks, owners, status and dates", "project-tracker.xlsx"),
        new Template("kpi-scorecard", "spreadsheet", "KPI scorecard", "Targets, monthly values and status", "kpi-scorecard.xlsx"),
        new Template("business-review", "presentation", "Business review", "Highlights, metrics, risks and next quarter", "business-review.pptx"),
        new Template("project-update", "presentation", "Project update", "Status, decisions needed and next steps", "project-update.pptx"),
        new Template("pitch", "presentation", "Pitch", "Problem, solution, why now and the ask", "pitch.pptx"),
    };

    public static Stream Open(string ext) => Resource("blank" + ext);

    public static Stream OpenTemplate(Template t) => Resource("templates." + t.File);

    private static Stream Resource(string suffix)
    {
        var asm = typeof(WorkIqTemplates).Assembly;
        var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                   ?? throw new WorkIqException(500, $"Missing template {suffix}.");
        return asm.GetManifestResourceStream(name)!;
    }
}
