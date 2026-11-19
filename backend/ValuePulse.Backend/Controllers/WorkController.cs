using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>PulseIQ Work: a deck or report from the chat as a native file, downloaded or saved to WorkIQ.</summary>
[ApiController]
[Route("pulseiq/work")]
public class WorkController : ControllerBase
{
    public sealed class FileInput
    {
        public WorkDoc Doc { get; set; } = new();
        /// <summary>pptx | docx | xlsx</summary>
        public string Format { get; set; } = "pptx";
        public Guid? ParentId { get; set; }
    }

    private readonly WorkIqService _workiq;
    private readonly ICurrentUserContext _user;

    public WorkController(WorkIqService workiq, ICurrentUserContext user)
    {
        _workiq = workiq; _user = user;
    }

    private static (byte[] Bytes, string Type, string Ext) Build(WorkDoc d, string format) => format switch
    {
        "docx" => (WorkFiles.Docx(d), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "docx"),
        "xlsx" => (WorkFiles.Xlsx(d), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx"),
        _ => (WorkFiles.Pptx(d), "application/vnd.openxmlformats-officedocument.presentationml.presentation", "pptx"),
    };

    [HttpPost("file")]
    public ActionResult File([FromBody] FileInput input)
    {
        if (input.Format is not ("pptx" or "docx" or "xlsx")) return BadRequest(new { message = "Format must be pptx, docx or xlsx." });
        var (bytes, type, ext) = Build(input.Doc, input.Format);
        return File(bytes, type, WorkFiles.FileName(input.Doc, ext));
    }

    /// <summary>The file in the person's WorkIQ drive (My Drive, or the folder given), ready to edit and share.</summary>
    [WorkIqScope("workiqFileCreate")]
    [HttpPost("save")]
    public async Task<ActionResult> Save([FromBody] FileInput input, CancellationToken ct)
    {
        if (input.Format is not ("pptx" or "docx" or "xlsx")) return BadRequest(new { message = "Format must be pptx, docx or xlsx." });
        try
        {
            var (bytes, _, ext) = Build(input.Doc, input.Format);
            using var ms = new MemoryStream(bytes);
            return Ok(await _workiq.CreateFileAsync(_user.CompanyId, _user.UserId, input.ParentId, WorkFiles.FileName(input.Doc, ext).Replace('_', ' '), ms, ct));
        }
        catch (WorkIqException ex)
        {
            return StatusCode(ex.Status, new { message = ex.Message });
        }
    }
}
