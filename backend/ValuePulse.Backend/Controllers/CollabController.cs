using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>CollabIQ: schedule meetings, send invites (email + calendar), join video rooms.</summary>
[Route("collab")]
[ApiController]
[CollabScope("collabAccess")]
public class CollabController : ControllerBase
{
    private readonly CollabService _svc;
    private readonly CollabMailService _mail;
    private readonly CollabChatService _chat;
    private readonly CollabRecordingService _rec;
    private readonly ICurrentUserContext _user;
    private readonly CollabAgentService _agents;
    private readonly CollabHuddleService _huddles;
    private readonly ILogger<CollabController>? _log;

    public CollabController(CollabService svc, CollabMailService mail, CollabChatService chat, CollabRecordingService rec, ICurrentUserContext user, CollabAgentService agents, ILogger<CollabController>? log = null, CollabHuddleService? huddles = null)
    { _svc = svc; _mail = mail; _chat = chat; _rec = rec; _user = user; _agents = agents; _huddles = huddles!; _log = log; }

    private long C => _user.CompanyId;
    private long U => _user.UserId;

    private Task<ActionResult> Run<T>(Func<Task<T>> f) => Guard(async () => Ok(await f()));

    /// <summary><see cref="Run{T}"/> for the mail endpoints: a mail server that drops or breaks the connection is a
    /// plain 503. Only there, so an I/O error or timeout elsewhere isn't blamed on mail.</summary>
    private Task<ActionResult> Mail<T>(Func<Task<T>> f) => GuardMail(async () => Ok(await f()));

    private async Task<ActionResult> GuardMail(Func<Task<ActionResult>> f)
    {
        try { return await Guard(f); }
        catch (Exception ex) when (ex is MailKit.ProtocolException or MailKit.ServiceNotConnectedException or System.IO.IOException or TimeoutException)
        {
            _log?.LogWarning(ex, "Mail server failure");
            var problem = new ProblemDetails { Status = 503, Title = "Service Unavailable" };
            problem.Extensions["message"] = "The mail server isn't reachable.";
            return new ObjectResult(problem) { StatusCode = 503, ContentTypes = { "application/problem+json" } };
        }
    }

    private async Task<ActionResult> Guard(Func<Task<ActionResult>> f)
    {
        try { return await f(); }
        catch (CollabException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (MailKit.Security.AuthenticationException) { return StatusCode(502, new { message = "The mail server refused ValuePulse's sign-in." }); }
        catch (System.Net.Sockets.SocketException) { return StatusCode(502, new { message = "The mail server isn't reachable." }); }
        catch (MailKit.FolderNotFoundException) { return StatusCode(404, new { message = "That folder doesn't exist." }); }
    }

    /// <summary>Whether mail, calendar and video are reachable.</summary>
    [HttpGet("status")]
    public Task<ActionResult> Status(CancellationToken ct) => Run(() => _svc.StatusAsync(ct));

    [HttpGet("meetings")]
    public Task<ActionResult> List([FromQuery] string? view, CancellationToken ct) =>
        Run(() => _svc.ListAsync(_user.CompanyId, _user.UserId, view, ct));

    [HttpGet("meetings/{id:guid}")]
    public Task<ActionResult> Get(Guid id, CancellationToken ct) => Run(() => _svc.GetAsync(_user.CompanyId, _user.UserId, id, ct));

    /// <summary>Schedule a meeting (or, without a start, open an instant one) and send the invites.</summary>
    [HttpPost("meetings")]
    public Task<ActionResult> Create([FromBody] CollabMeetingInput input, CancellationToken ct) =>
        Run(() => _svc.CreateAsync(_user.CompanyId, _user.UserId, input, ct));

    [HttpPost("meetings/{id:guid}/cancel")]
    public Task<ActionResult> Cancel(Guid id, [FromQuery] string? scope, CancellationToken ct) => Run(() => _svc.CancelAsync(_user.CompanyId, _user.UserId, id, ct, scope));

    // ---- AI agents in meetings ----

    /// <summary>The company's AI agents for the guest picker (empty when the caller may not invite them).</summary>
    [HttpGet("agents")]
    public Task<ActionResult> Agents([FromQuery] Guid? meetingId, CancellationToken ct) => Run(() => _agents.ListAsync(C, U, meetingId, ct));

    /// <summary>Agents that accepted join the meeting (when it is about to start or running) and post their status.</summary>
    [HttpPost("meetings/{id:guid}/agents/join")]
    public Task<ActionResult> AgentsJoin(Guid id, CancellationToken ct) => Run(async () =>
    {
        await _svc.GetAsync(C, U, id, ct); // the caller must be able to see the meeting
        return await _agents.JoinForAsync(C, U, id, ct);
    });

    /// <summary>A question in the meeting chat; agents @mentioned answer in the chat.</summary>
    [HttpPost("meetings/{id:guid}/agents/ask")]
    public Task<ActionResult> AgentsAsk(Guid id, [FromBody] CollabPostInput p, CancellationToken ct) => Run(() => _agents.AskAsync(C, U, id, p.Body, ct));

    [HttpGet("calendar/people/{personId:long}")]
    public Task<ActionResult> PersonCalendar(long personId, [FromQuery] DateTime from, [FromQuery] DateTime to, CancellationToken ct) =>
        Run(() => _svc.PersonCalendarAsync(C, U, personId, from, to, ct));

    [HttpPut("meetings/{id:guid}")]
    public Task<ActionResult> UpdateMeeting(Guid id, [FromBody] CollabMeetingInput p, CancellationToken ct) => Run(() => _svc.UpdateAsync(C, U, id, p, ct));

    [HttpPost("meetings/{id:guid}/respond")]
    public Task<ActionResult> Respond(Guid id, [FromBody] CollabRespondInput p, CancellationToken ct) => Run(() => _svc.RespondAsync(C, U, id, p.Response, ct));

    [HttpGet("calendar")]
    public Task<ActionResult> Calendar([FromQuery] DateTime from, [FromQuery] DateTime to, CancellationToken ct) => Run(() => _svc.CalendarAsync(C, U, from, to, ct));

    /// <summary>Counts for the app launcher: unread mail and chat, next meeting, recordings.</summary>
    [HttpGet("overview")]
    public Task<ActionResult> Overview(CancellationToken ct) => Run(async () =>
    {
        int? unreadMail = null;
        var box = await _mail.AddressAsync(C, U, ct);
        if (box != null)
        {
            try { var f = await _mail.FoldersAsync(C, U, ct); unreadMail = ((dynamic)f).folders[0].unread; } catch { /* mail down: no count */ }
        }
        var upcoming = await _svc.ListAsync(C, U, "upcoming", ct);
        var recordings = await _rec.ListAsync(C, U, ct);
        return new { mailbox = box, unreadMail, unreadChat = await _chat.UnreadTotalAsync(C, U, ct), next = upcoming.FirstOrDefault(), upcoming = upcoming.Count, recordings = recordings.Count };
    });

    // ---- mail ----

    [HttpGet("mail/mailbox")]
    public Task<ActionResult> Mailbox(CancellationToken ct) => Mail(() => _mail.MailboxAsync(C, U, false, null, ct));

    [HttpPost("mail/mailbox")]
    public Task<ActionResult> CreateMailbox([FromBody] CollabMailboxInput p, CancellationToken ct) => Mail(() => _mail.MailboxAsync(C, U, true, p.Name, ct));

    [HttpGet("mail/folders")]
    public Task<ActionResult> Folders(CancellationToken ct) => Mail(() => _mail.FoldersAsync(C, U, ct));

    [HttpGet("mail/messages")]
    public Task<ActionResult> Messages([FromQuery] string? folder, [FromQuery] string? q, [FromQuery] int page, CancellationToken ct) =>
        Mail(() => _mail.MessagesAsync(C, U, folder, q, page, ct));

    [HttpGet("mail/message")]
    public Task<ActionResult> Message([FromQuery] string? folder, [FromQuery] uint uid, CancellationToken ct) => Mail(() => _mail.MessageAsync(C, U, folder, uid, ct));

    [HttpGet("mail/attachment")]
    public Task<ActionResult> Attachment([FromQuery] string? folder, [FromQuery] uint uid, [FromQuery] int index, CancellationToken ct) =>
        GuardMail(async () => { var (s, name, type) = await _mail.AttachmentAsync(C, U, folder, uid, index, ct); return File(s, type, name); });

    [HttpPost("mail/act")]
    public Task<ActionResult> Act([FromBody] CollabMailActInput p, CancellationToken ct) => Mail(() => _mail.ActAsync(C, U, p.Folder, p.Uids, p.Action, ct));

    [HttpGet("mail/conversation")]
    public Task<ActionResult> Conversation([FromQuery] string? folder, [FromQuery] uint uid, CancellationToken ct) => Mail(() => _mail.ConversationAsync(C, U, folder, uid, ct));

    [HttpGet("mail/snoozes")]
    public Task<ActionResult> Snoozes(CancellationToken ct) => Mail(() => _mail.SnoozesAsync(C, U, ct));

    // ---- PulseIQ briefs ----
    [HttpPost("mail/catchup")]
    public Task<ActionResult> MailCatchUp(CancellationToken ct) => Mail(() => _mail.CatchUpAsync(C, U, ct));

    [HttpGet("mail/replies")]
    public Task<ActionResult> ReplyIdeas([FromQuery] string? folder, [FromQuery] uint uid, CancellationToken ct) => Mail(async () => (object)await _mail.ReplyIdeasAsync(C, U, folder, uid, ct));

    [HttpPost("chat/channels/{id:guid}/catchup")]
    public Task<ActionResult> ChatCatchUp(Guid id, CancellationToken ct) => Run(() => _chat.CatchUpAsync(C, U, id, ct));

    [HttpPost("meetings/{id:guid}/brief")]
    public Task<ActionResult> MeetingBrief(Guid id, CancellationToken ct) => Run(() => _svc.BriefAsync(C, U, id, ct));

    [HttpGet("meetings/room/{room}")]
    public Task<ActionResult> ByRoom(string room, CancellationToken ct) => Run(async () => (object)(await _svc.ByRoomAsync(C, U, room, ct) ?? new { room, found = false, joinUrl = $"{_svc.MeetUrl}/{room}" }));

    [HttpPut("meetings/{id:guid}/notes")]
    public Task<ActionResult> NotesSettings(Guid id, [FromBody] CollabNotesSettings b, CancellationToken ct) =>
        Run(() => _svc.NotesSettingsAsync(C, U, id, b.AutoNotes, b.NotesTo, b.Language, b.Future, ct));

    [HttpPost("mail/draft")]
    public Task<ActionResult> Draft([FromBody] CollabDraftInput p, CancellationToken ct) => Mail(() => _mail.DraftAsync(C, U, p, ct));

    [HttpPost("mail/attachment/save")]
    public Task<ActionResult> SaveAttachment([FromQuery] string? folder, [FromQuery] uint uid, [FromQuery] int index, CancellationToken ct) =>
        Mail(() => _mail.SaveAttachmentAsync(C, U, folder, uid, index, ct));

    [HttpPost("mail/send")]
    [RequestSizeLimit(40L * 1024 * 1024)]
    public Task<ActionResult> Send([FromBody] CollabSendInput p, CancellationToken ct) => Mail(() => _mail.SendAsync(C, U, p, ct));

    // ---- chat ----

    [HttpGet("chat/people")]
    public Task<ActionResult> People(CancellationToken ct) => Run(() => _chat.PeopleAsync(C, ct));

    /// <summary>Org chart: active people and AI agents of the caller's company (id, name, kind, role, department, picture, reportsTo; agents also a description).</summary>
    [HttpGet("org")]
    public Task<ActionResult> Org([FromServices] CollabOrgService org, CancellationToken ct) => Run(() => org.OrgAsync(C, ct));

    [HttpGet("chat/agents")]
    public Task<ActionResult> Agents(CancellationToken ct) => Run(() => _chat.AgentsAsync(C, ct));

    [HttpGet("chat/channels")]
    public Task<ActionResult> Channels(CancellationToken ct) => Run(() => _chat.ChannelsAsync(C, U, ct));

    [HttpPost("chat/channels")]
    public Task<ActionResult> NewChannel([FromBody] CollabChannelInput p, CancellationToken ct) => Run(() => _chat.CreateChannelAsync(C, U, p, ct));

    [HttpPost("chat/direct")]
    public Task<ActionResult> Direct([FromBody] CollabDirectInput p, CancellationToken ct) => Run(() => _chat.DirectAsync(C, U, p.People, ct));

    [HttpPost("chat/meeting/{meetingId:guid}")]
    public Task<ActionResult> MeetingThread(Guid meetingId, CancellationToken ct) => Run(async () =>
    {
        await _svc.GetAsync(C, U, meetingId, ct);
        return new { id = await _chat.MeetingThreadAsync(C, meetingId, ct) };
    });

    [HttpGet("chat/channels/{id:guid}/messages")]
    public Task<ActionResult> ChatMessages(Guid id, [FromQuery] long? before, CancellationToken ct) => Run(() => _chat.MessagesAsync(C, U, id, before, ct));

    [HttpPost("chat/channels/{id:guid}/messages")]
    public Task<ActionResult> Post(Guid id, [FromBody] CollabPostInput p, CancellationToken ct) => Run(() => _chat.PostAsync(C, U, id, p, ct));

    // ---- huddles: a one-click call in a channel or direct message ----

    [HttpGet("chat/channels/{id:guid}/huddle")]
    public Task<ActionResult> HuddleOf(Guid id, CancellationToken ct) => Run(() => _huddles.ForChannelAsync(C, U, id, ct));

    /// <summary>Starts the conversation's huddle, or joins the one already running. 403 for people who can't open the conversation.</summary>
    [HttpPost("chat/channels/{id:guid}/huddle")]
    public Task<ActionResult> HuddleStart(Guid id, CancellationToken ct) => Run(() => _huddles.StartAsync(C, U, id, ct));

    [HttpGet("chat/huddles/{id:guid}")]
    public Task<ActionResult> HuddleGet(Guid id, CancellationToken ct) => Run(() => _huddles.GetAsync(C, U, id, ct));

    [HttpPost("chat/huddles/{id:guid}/join")]
    public Task<ActionResult> HuddleJoin(Guid id, CancellationToken ct) => Run(() => _huddles.JoinAsync(C, U, id, ct));

    [HttpPost("chat/huddles/{id:guid}/presence")]
    public Task<ActionResult> HuddlePresence(Guid id, CancellationToken ct) => Run(() => _huddles.PresenceAsync(C, U, id, ct));

    [HttpPost("chat/huddles/{id:guid}/leave")]
    public Task<ActionResult> HuddleLeave(Guid id, CancellationToken ct) => Run(() => _huddles.LeaveAsync(C, U, id, ct));

    [HttpPost("chat/huddles/{id:guid}/notes")]
    public Task<ActionResult> HuddleNotes(Guid id, [FromBody] CollabHuddleNotesInput p, CancellationToken ct) => Run(() => _huddles.NotesAsync(C, U, id, p.On, ct));

    [HttpPost("chat/channels/{id:guid}/read")]
    public Task<ActionResult> Read(Guid id, CancellationToken ct) => Run(() => _chat.ReadAsync(C, U, id, ct));

    [HttpGet("chat/messages/{id:long}/thread")]
    public Task<ActionResult> Thread(long id, CancellationToken ct) => Run(() => _chat.ThreadAsync(C, U, id, ct));

    [HttpPost("chat/messages/{id:long}/reactions")]
    public Task<ActionResult> React(long id, [FromBody] CollabReactInput p, CancellationToken ct) => Run(() => _chat.ReactAsync(C, U, id, p.Emoji, ct));

    [HttpPost("chat/messages/{id:long}/pin")]
    public Task<ActionResult> Pin(long id, CancellationToken ct) => Run(() => _chat.PinAsync(C, U, id, ct));

    [HttpGet("chat/channels/{id:guid}/pins")]
    public Task<ActionResult> Pins(Guid id, CancellationToken ct) => Run(() => _chat.PinsAsync(C, U, id, ct));

    [HttpGet("chat/channels/{id:guid}/files")]
    public Task<ActionResult> ChannelFiles(Guid id, CancellationToken ct) => Run(() => _chat.FilesAsync(C, U, id, ct));

    [HttpGet("chat/activity")]
    public Task<ActionResult> Activity(CancellationToken ct) => Run(() => _chat.ActivityAsync(C, U, ct));

    [HttpGet("chat/threads")]
    public Task<ActionResult> Threads(CancellationToken ct) => Run(() => _chat.ThreadsAsync(C, U, ct));

    [HttpGet("chat/search")]
    public Task<ActionResult> SearchChat([FromQuery] string q, CancellationToken ct) => Run(() => _chat.SearchAsync(C, U, q, ct));

    [HttpPost("chat/channels/{id:guid}/leave")]
    public Task<ActionResult> Leave(Guid id, CancellationToken ct) => Run(() => _chat.LeaveAsync(C, U, id, ct));

    [HttpPut("chat/channels/{id:guid}")]
    public Task<ActionResult> UpdateChannel(Guid id, [FromBody] CollabChannelInput p, CancellationToken ct) => Run(() => _chat.UpdateChannelAsync(C, U, id, p, ct));

    /// <summary>Files (and an optional message) posted to a conversation.</summary>
    [HttpPost("chat/channels/{id:guid}/files")]
    [RequestSizeLimit(10 * CollabChatService.MaxFileBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 10 * CollabChatService.MaxFileBytes + 1024 * 1024)]
    public Task<ActionResult> PostFiles(Guid id, [FromForm] string? body, [FromForm] long? parentId, [FromForm] List<IFormFile> files, CancellationToken ct) =>
        Run(() => _chat.PostFilesAsync(C, U, id, body, parentId, files, ct));

    [HttpGet("chat/files/{messageId:long}/{fileId:guid}")]
    public async Task<ActionResult> ChatFile(long messageId, Guid fileId, [FromQuery] bool download, CancellationToken ct)
    {
        try
        {
            var (s, name, type) = await _chat.FileAsync(C, U, messageId, fileId, ct);
            Response.Headers.CacheControl = "private, max-age=3600";
            return download ? File(s, type, name) : File(s, type, enableRangeProcessing: s.CanSeek);
        }
        catch (CollabException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpPut("chat/messages/{id:long}")]
    public Task<ActionResult> EditMessage(long id, [FromBody] CollabPostInput p, CancellationToken ct) => Run(() => _chat.EditAsync(C, U, id, p.Body, false, ct));

    [HttpDelete("chat/messages/{id:long}")]
    public Task<ActionResult> DeleteMessage(long id, CancellationToken ct) => Run(() => _chat.EditAsync(C, U, id, null, true, ct));

    // ---- recordings ----

    [HttpGet("recordings")]
    public Task<ActionResult> Recordings(CancellationToken ct) => Run(() => _rec.ListAsync(C, U, ct));

    /// <summary>Search titles, transcripts, notes and comments of the recordings the caller may see.</summary>
    [HttpGet("recordings/search")]
    public Task<ActionResult> SearchRecordings([FromQuery] string? q, CancellationToken ct) => Run(() => _rec.SearchAsync(C, U, q, ct));

    [HttpGet("recordings/{id:guid}/trims")]
    public Task<ActionResult> Trims(Guid id, CancellationToken ct) => Run(() => _rec.TrimsAsync(C, U, id, ct));

    [HttpPost("recordings/{id:guid}/trims")]
    public Task<ActionResult> AddTrim(Guid id, [FromBody] CollabTrimInput p, CancellationToken ct) => Run(() => _rec.AddTrimAsync(C, U, id, p.Start, p.End, ct));

    [HttpPost("recordings/{id:guid}/trims/undo")]
    public Task<ActionResult> UndoTrim(Guid id, CancellationToken ct) => Run(() => _rec.UndoTrimAsync(C, U, id, ct));

    [HttpPost("recordings/{id:guid}/trims/restore")]
    public Task<ActionResult> RestoreTrims(Guid id, CancellationToken ct) => Run(() => _rec.RestoreTrimsAsync(C, U, id, ct));

    /// <summary>Who in a conversation can and cannot play a clip of this recording (shown before posting).</summary>
    [HttpGet("recordings/{id:guid}/clip-audience")]
    public Task<ActionResult> ClipAudience(Guid id, [FromQuery] Guid channelId, CancellationToken ct) => Run(() => _rec.ClipAudienceAsync(C, U, id, channelId, ct));

    [HttpPost("recordings/{id:guid}/clips")]
    public Task<ActionResult> CreateClip(Guid id, [FromBody] CollabClipInput p, CancellationToken ct) => Run(() => _rec.CreateClipAsync(C, U, id, p.Start, p.End, p.ChannelId, p.Note, ct));

    /// <summary>A clip's range, title and transcript, only for people who may see its recording.</summary>
    [HttpGet("clips/{id:guid}")]
    public Task<ActionResult> Clip(Guid id, CancellationToken ct) => Run(() => _rec.GetClipAsync(C, U, id, ct));

    [HttpGet("recordings/{id:guid}")]
    public Task<ActionResult> Recording(Guid id, CancellationToken ct) => Run(() => _rec.GetAsync(C, U, id, ct));

    [HttpGet("recordings/{id:guid}/video")]
    public async Task<ActionResult> Video(Guid id, CancellationToken ct)
    {
        try { var (s, type) = await _rec.VideoAsync(C, U, id, ct); return File(s, type, enableRangeProcessing: true); }
        catch (CollabException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    /// <summary>A recording made in the CollabIQ page (the browser's screen/tab sharing).</summary>
    [HttpPost("recordings")]
    [RequestSizeLimit(CollabRecordingService.MaxVideoBytes + 300L * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = CollabRecordingService.MaxVideoBytes + 300L * 1024 * 1024)]
    public Task<ActionResult> Upload([FromForm] CollabUploadForm f, CancellationToken ct) =>
        Run(() => _rec.UploadAsync(C, U, f.Title, f.StartedAt, f.DurationSeconds, "browser", f.Source,
            // meeting notes from the call are audio only: the audio is the recording
            f.Video ?? f.Audio ?? throw new CollabException(400, "The recording is empty."), f.Video == null ? null : f.Audio,
            f.MeetingId, ct, f.Thumb, f.Camera, f.NotesTo, f.Language));

    [HttpGet("recordings/{id:guid}/camera")]
    public async Task<ActionResult> Camera(Guid id, CancellationToken ct)
    {
        try { var (s, type) = await _rec.CameraAsync(C, U, id, ct); return File(s, type, enableRangeProcessing: true); }
        catch (CollabException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpGet("recordings/{id:guid}/thumb")]
    public async Task<ActionResult> Thumb(Guid id, CancellationToken ct)
    {
        try { var (s, type) = await _rec.ThumbAsync(C, U, id, ct); Response.Headers.CacheControl = "private, max-age=86400"; return File(s, type); }
        catch (CollabException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpPost("recordings/{id:guid}/comments")]
    public Task<ActionResult> Comment(Guid id, [FromBody] CollabCommentInput p, CancellationToken ct) => Run(() => _rec.CommentAsync(C, U, id, p.At, p.Body, p.Emoji, ct));

    [HttpDelete("recordings/{id:guid}/comments/{commentId:long}")]
    public Task<ActionResult> DeleteComment(Guid id, long commentId, CancellationToken ct) => Run(() => _rec.DeleteCommentAsync(C, U, id, commentId, ct));

    [HttpPost("recordings/{id:guid}/view")]
    public Task<ActionResult> View(Guid id, [FromBody] CollabViewInput p, CancellationToken ct) => Run(() => _rec.ViewAsync(C, U, id, p.Watched, ct));

    [HttpPut("recordings/{id:guid}")]
    public Task<ActionResult> UpdateRecording(Guid id, [FromBody] CollabRecordingUpdate p, CancellationToken ct) => Run(() => _rec.UpdateAsync(C, U, id, p.Title, p.Visibility, ct));

    [HttpPost("recordings/{id:guid}/ask")]
    public Task<ActionResult> Ask(Guid id, [FromBody] CollabAskInput p, CancellationToken ct) => Run(() => _rec.AskAsync(C, U, id, p.Question, ct));

    [HttpPost("recordings/{id:guid}/retry")]
    public Task<ActionResult> Retry(Guid id, CancellationToken ct) => Run(() => _rec.RetryAsync(C, U, id, ct));

    [HttpDelete("recordings/{id:guid}")]
    public Task<ActionResult> DeleteRecording(Guid id, CancellationToken ct) => Run(async () => { await _rec.DeleteAsync(C, U, id, ct); return new { ok = true }; });

    [HttpGet("companion/keys")]
    public Task<ActionResult> Keys(CancellationToken ct) => Run(() => _rec.KeysAsync(C, U, ct));

    [HttpPost("companion/keys")]
    public Task<ActionResult> NewKey(CancellationToken ct) => Run(() => _rec.NewKeyAsync(C, U, ct));

    [HttpDelete("companion/keys/{id:long}")]
    public Task<ActionResult> RevokeKey(long id, CancellationToken ct) => Run(async () => { await _rec.RevokeKeyAsync(C, U, id, ct); return new { ok = true }; });
}

public sealed class CollabRespondInput { public string Response { get; set; } = ""; }
public sealed class CollabMailboxInput { public string? Name { get; set; } }
public sealed class CollabMailActInput { public string? Folder { get; set; } public List<uint> Uids { get; set; } = new(); public string Action { get; set; } = ""; }
public sealed class CollabDirectInput { public List<long> People { get; set; } = new(); }
public sealed class CollabUploadForm
{
    public string? Title { get; set; }
    public DateTime? StartedAt { get; set; }
    public int DurationSeconds { get; set; }
    public string? Source { get; set; }
    public Guid? MeetingId { get; set; }
    public IFormFile? Video { get; set; }
    public IFormFile? Audio { get; set; }
    public IFormFile? Thumb { get; set; }
    public IFormFile? Camera { get; set; }
    /// <summary>Meeting notes: who gets them (me, host, everyone) and the meeting's language</summary>
    public string? NotesTo { get; set; }
    public string? Language { get; set; }
}
public sealed class CollabNotesSettings { public bool AutoNotes { get; set; } public string? NotesTo { get; set; } public string? Language { get; set; } public bool Future { get; set; } }
public sealed class CollabCommentInput { public double At { get; set; } public string? Body { get; set; } public string? Emoji { get; set; } }
public sealed class CollabViewInput { public double Watched { get; set; } }
public sealed class CollabRecordingUpdate { public string? Title { get; set; } public string? Visibility { get; set; } }
public sealed class CollabTrimInput { public double Start { get; set; } public double End { get; set; } }
public sealed class CollabClipInput { public double Start { get; set; } public double End { get; set; } public Guid ChannelId { get; set; } public string? Note { get; set; } }
public sealed class CollabAskInput { public string Question { get; set; } = ""; }

/// <summary>The CollabIQ Companion (browser extension) signs in with a personal key, not the app's session cookie.</summary>
[Route("collab/companion")]
[ApiController]
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class CollabCompanionController : ControllerBase
{
    private readonly CollabRecordingService _rec;
    public CollabCompanionController(CollabRecordingService rec) { _rec = rec; }

    private Task<(long CompanyId, long UserId, string Name)?> WhoAsync(CancellationToken ct) => _rec.CheckKeyAsync(Request.Headers["X-Collab-Companion"].FirstOrDefault(), ct);

    [HttpGet("hello")]
    public async Task<ActionResult> Hello(CancellationToken ct) =>
        await WhoAsync(ct) is { } who ? Ok(new { name = who.Name }) : Unauthorized(new { message = "That key isn't valid." });

    [HttpPost("recordings")]
    [RequestSizeLimit(CollabRecordingService.MaxVideoBytes + 300L * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = CollabRecordingService.MaxVideoBytes + 300L * 1024 * 1024)]
    public async Task<ActionResult> Upload([FromForm] CollabUploadForm f, CancellationToken ct)
    {
        if (await WhoAsync(ct) is not { } who) return Unauthorized(new { message = "That key isn't valid." });
        if (f.Video == null) return BadRequest(new { message = "No video was uploaded." });
        try
        {
            var r = await _rec.UploadAsync(who.CompanyId, who.UserId, f.Title, f.StartedAt, f.DurationSeconds, "companion", f.Source, f.Video, f.Audio, f.MeetingId, ct, f.Thumb, f.Camera);
            return Ok(new { recording = r, appUrl = Request.Headers["X-Collab-App"].FirstOrDefault() });
        }
        catch (CollabException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }
}
