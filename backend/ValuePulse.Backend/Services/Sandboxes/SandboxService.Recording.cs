using Microsoft.EntityFrameworkCore;

namespace ValuePulse.Backend.API.Services.Sandboxes;

/// <summary>
/// The sandbox's virtual screen and its recorder. Whatever the agent's headless browser shows on display :99 is
/// recorded. One recording runs per host at a time; the next one waits its turn.
/// </summary>
public sealed partial class SandboxService
{
    public const string Recording = "Recording";
    public const string Waiting = "Waiting";
    private const int RecordingCap = 64 * 1_048_576;
    private const string RecordingFolder = "/tmp/recordings";

    /// <summary>A sandbox is only Ready when its browser and recorder work.</summary>
    private static async Task StartScreenAsync(ISandboxProvider provider, string container, CancellationToken ct)
    {
        await provider.StartProcessAsync(container, "exec Xvfb :99 -screen 0 1280x720x24 -nolisten tcp > /tmp/xvfb.log 2>&1", ct);
        var check = await provider.ExecAsync(container,
            "for i in $(seq 1 20); do ffmpeg -nostdin -loglevel error -f x11grab -video_size 1280x720 -i :99 -frames:v 1 -f null - 2>/dev/null && break; sleep 0.5; done; "
            + "ffmpeg -nostdin -loglevel error -f x11grab -video_size 1280x720 -i :99 -frames:v 1 -f null - && "
            + "chromium --headless --no-sandbox --disable-gpu --screenshot=/tmp/vp-check.png about:blank >/dev/null 2>&1 && test -s /tmp/vp-check.png",
            TimeSpan.FromMinutes(1), 4096, null, ct);
        if (check.ExitCode != 0)
            throw new SandboxException(409, "The headless browser or the screen recorder does not work. Build the image from the sandbox base image (deploy/sandbox).");
    }

    private async Task BeginRecordingAsync(ISandboxProvider provider, SandboxDb sandbox, CancellationToken ct)
    {
        await provider.StartProcessAsync(sandbox.ContainerId!,
            $"mkdir -p {RecordingFolder} && rm -f {RecordingFolder}/current.webm && echo $$ > {RecordingFolder}/pid && "
            + $"exec ffmpeg -nostdin -loglevel error -y -f x11grab -framerate 10 -video_size 1280x720 -i :99 -c:v libvpx -deadline realtime -b:v 600k -fs 60M {RecordingFolder}/current.webm > {RecordingFolder}/ffmpeg.log 2>&1", ct);
        var running = await provider.ExecAsync(sandbox.ContainerId!, $"sleep 1; kill -0 $(cat {RecordingFolder}/pid)", TimeSpan.FromSeconds(30), 256, null, ct);
        if (running.ExitCode != 0) throw new SandboxException(409, "The screen recorder did not start.");
        sandbox.RecordingState = Recording;
    }

    /// <summary>Ends the running recording and keeps the video. Null when there is nothing to keep.</summary>
    private async Task<SandboxFileDb?> FinishRecordingAsync(ISandboxProvider provider, SandboxDb sandbox, CancellationToken ct)
    {
        var stopped = await provider.ExecAsync(sandbox.ContainerId!,
            $"p=$(cat {RecordingFolder}/pid); kill -INT $p 2>/dev/null; for i in $(seq 1 100); do kill -0 $p 2>/dev/null || break; sleep 0.2; done; test -s {RecordingFolder}/current.webm",
            TimeSpan.FromMinutes(1), 256, null, ct);
        if (stopped.ExitCode != 0) return null;
        var video = await provider.ExecAsync(sandbox.ContainerId!, $"cat {RecordingFolder}/current.webm", TimeSpan.FromMinutes(5), RecordingCap, null, ct);
        if (video.ExitCode != 0 || video.Truncated) throw new SandboxException(409, "The recording could not be read from the sandbox.");
        var count = await _db.SandboxFiles.CountAsync(f => f.SandboxId == sandbox.Id && f.Kind == "recording", ct);
        var file = new SandboxFileDb
        {
            SandboxId = sandbox.Id, CompanyId = sandbox.CompanyId, Kind = "recording", Path = $"recording-{count + 1}.webm",
            Content = video.Output, Size = video.Output.Length,
        };
        _db.SandboxFiles.Add(file);
        return file;
    }

    public async Task<string> StartRecordingAsync(SandboxCaller me, Guid id, CancellationToken ct)
    {
        var sandbox = await ReadyAsync(me, id, ct);
        var provider = await ProviderOfAsync(sandbox.HostId, ct);
        var state = await LockedAsync(async () =>
        {
            if (sandbox.RecordingState != null) return sandbox.RecordingState;
            var busy = await _db.Sandboxes.AnyAsync(s => s.HostId == sandbox.HostId && s.Id != id && s.RecordingState == Recording && SandboxStates.Live.Contains(s.State), ct);
            if (busy) sandbox.RecordingState = Waiting;
            else await BeginRecordingAsync(provider, sandbox, ct);
            sandbox.RecordingAskedAt = DateTime.UtcNow;
            await TouchAsync(sandbox);
            return sandbox.RecordingState!;
        }, ct);
        await AuditAsync(me.CompanyId, id.ToString(), me.UserId, "sandbox.recording.start", true, $"task {sandbox.TaskKey}: {state}");
        return state;
    }

    public async Task StopRecordingAsync(SandboxCaller me, Guid id, CancellationToken ct)
    {
        var sandbox = await ReadyAsync(me, id, ct);
        if (sandbox.RecordingState == null) throw new SandboxException(409, "No recording is running or waiting.");
        SandboxFileDb? file = null;
        if (sandbox.RecordingState == Recording) file = await FinishRecordingAsync(await ProviderOfAsync(sandbox.HostId, ct), sandbox, ct);
        sandbox.RecordingState = null;
        await TouchAsync(sandbox);
        await AuditAsync(me.CompanyId, id.ToString(), me.UserId, "sandbox.recording.stop", true,
            $"task {sandbox.TaskKey}: {(file == null ? "nothing recorded" : $"{file.Path} ({file.Size} bytes)")}");
        await NextRecordingAsync(sandbox.HostId, ct);
    }

    /// <summary>Starts the longest waiting recording of a host, when none is running there.</summary>
    private async Task NextRecordingAsync(Guid host, CancellationToken ct)
    {
        var started = await LockedAsync(async () =>
        {
            var live = _db.Sandboxes.Where(s => s.HostId == host && SandboxStates.Live.Contains(s.State));
            if (await live.AnyAsync(s => s.RecordingState == Recording, ct)) return null;
            var next = await live.Where(s => s.State == SandboxStates.Ready && s.RecordingState == Waiting).OrderBy(s => s.RecordingAskedAt).FirstOrDefaultAsync(ct);
            if (next == null) return null;
            try { await BeginRecordingAsync(await ProviderOfAsync(host, ct), next, ct); }
            catch (SandboxException e)
            {
                _log.LogWarning("Recording of sandbox {Id} did not start: {Message}", next.Id, e.Message);
                next.RecordingState = null;
            }
            await _db.SaveChangesAsync(ct);
            return next.RecordingState == null ? null : next;
        }, ct);
        if (started != null)
            await AuditAsync(started.CompanyId, started.Id.ToString(), started.AgentId, "sandbox.recording.start", true, $"task {started.TaskKey}: {Recording}");
    }

    /// <summary>A kept file leaves the company's records: that is on record before any of it is handed over.</summary>
    public async Task<SandboxFileDb> KeptFileAsync(SandboxCaller me, Guid id, Guid fileId, CancellationToken ct)
    {
        var sandbox = await VisibleAsync(me, id, ct);
        var file = await _db.SandboxFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fileId && f.SandboxId == id, ct)
            ?? throw new SandboxException(404, "Not found.");
        await _audit.WriteRequiredAsync(me.CompanyId, "sandbox", id.ToString(), me.UserId, "sandbox.file.download", true,
            SandboxMask.Apply($"task {sandbox.TaskKey}, agent {sandbox.AgentName}: {file.Kind} {file.Path} ({file.Size} bytes)"), ct);
        return file;
    }

    /// <summary>
    /// Quota, memory and recording-turn decisions are taken one at a time, across every instance of the server
    /// (a database lock held until the decision is saved).
    /// </summary>
    private async Task<T> LockedAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await _shared.Reserve.WaitAsync(ct);
        try
        {
            if (!_db.Database.IsRelational()) return await action();
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('sandbox-reserve', 0))", ct);
            var result = await action();
            await tx.CommitAsync(ct);
            return result;
        }
        finally { _shared.Reserve.Release(); }
    }
}
