using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Services.CodeMaps;

public sealed record RepoFile(string Path, string Sha, long Size, string? Text);
public sealed record RepoCommit(string Sha, string Subject, List<string> Files);
public sealed record RepoSnapshot(string Commit, List<RepoFile> Files, List<RepoCommit> History);

/// <summary>
/// Reads a Git repository without ever running anything in it. It speaks Git's HTTPS protocol itself (the server image
/// needs no Git program): a shallow download of one branch into memory, then plain object reads. Addresses must be
/// HTTPS on a public host, connected only to the addresses that were checked, with no redirects and no proxy. In
/// Development only, a folder under the configured demo folder is also allowed; the local Git program serves it over
/// the same protocol.
/// </summary>
public sealed class GitRepo
{
    private const long MaxCloneBytes = 200L * 1024 * 1024;
    private const int MaxFiles = 3000, MaxReadBytes = 200_000, MaxTotalText = 25_000_000;
    private const int Depth = 50, MaxChangedPerCommit = 3000;
    private const string Unreachable = "The repository could not be reached. Check the address and that it still exists.";
    private const string TooLarge = "The repository is larger than the 200 MB a code map can read.";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);
    private readonly string? _demo;

    public GitRepo(IConfiguration config, IWebHostEnvironment env)
    {
        if (env.IsDevelopment())
            _demo = Path.GetFullPath(config["CodeMaps:DemoFolder"] ?? Path.Combine(Path.GetTempPath(), "valuepulse-codemap-demo"));
    }

    /// <summary>The Git program that serves a demo folder (Development only).</summary>
    public string Executable { get; init; } = "git";

    /// <summary>Replaces the network connection, for tests.</summary>
    public Func<HttpMessageHandler>? Handler { get; init; }

    private sealed record Target(string Url, IPAddress[] Addresses, bool Demo);

    private bool UnderDemo(string url) =>
        _demo != null && Path.IsPathFullyQualified(url) && Path.GetFullPath(url).StartsWith(_demo + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>Throws a readable 400 when the address is not allowed.</summary>
    public async Task CheckAsync(string url, CancellationToken ct) => await TargetAsync(url, ct);

    private async Task<Target> TargetAsync(string url, CancellationToken ct)
    {
        if (UnderDemo(url))
        {
            var full = Path.GetFullPath(url);
            return new DirectoryInfo(full) is { Exists: true, LinkTarget: null } ? new Target(full, [], true) : throw new WorkIqException(400, Unreachable);
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
            throw new WorkIqException(400, "Use the repository's https:// address.");
        if (u.UserInfo.Length > 0) throw new WorkIqException(400, "Leave the sign-in out of the address and put the token in the token box.");
        IPAddress[] ips;
        try { ips = await Dns.GetHostAddressesAsync(u.IdnHost, ct); }
        catch (SocketException) { throw new WorkIqException(400, $"The host {u.Host} could not be found."); }
        if (ips.Length == 0 || ips.Any(ip => !IsPublic(ip)))
            throw new WorkIqException(400, "That address points to a local or private network. Use a public https:// address.");
        return new Target(u.GetLeftPart(UriPartial.Path).TrimEnd('/'), ips, false);
    }

    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return false;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
            return !(b[0] is 0 or 10 or 127 || b[0] >= 224 || (b[0] == 100 && b[1] is >= 64 and < 128) || (b[0] == 169 && b[1] == 254)
                     || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 192 && b[1] == 0)
                     || (b[0] == 198 && b[1] is 18 or 19));
        // only global unicast IPv6, without the forms that carry an IPv4 address inside
        return (b[0] & 0xE0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x02) && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0);
    }

    /// <summary>The branch's newest commit.</summary>
    public Task<string> HeadAsync(string url, string branch, string? token, CancellationToken ct) =>
        SessionAsync(url, token, (session, limit) => session.HeadAsync(branch, limit), ct);

    public Task<RepoSnapshot> ReadAsync(string url, string branch, string? token, Func<string, bool> wantText, CancellationToken ct) =>
        SessionAsync(url, token, async (session, limit) =>
        {
            var head = await session.HeadAsync(branch, limit);
            var (pack, shallow) = await session.FetchAsync(head, limit);
            return Snapshot(GitPack.Read(pack, MaxCloneBytes, limit), head, shallow, wantText);
        }, ct);

    /// <summary>One time limit for the whole exchange, and every failure turned into a reason a person can read.</summary>
    private async Task<T> SessionAsync<T>(string url, string? token, Func<Session, CancellationToken, Task<T>> work, CancellationToken ct)
    {
        var target = await TargetAsync(url, ct);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        using var session = new Session(this, target, token);
        try { return await work(session, limit.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new WorkIqException(400, "The repository took too long to answer."); }
        catch (PackTooLargeException) { throw new WorkIqException(400, TooLarge); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or ArgumentException
                                       or IndexOutOfRangeException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {
            throw new WorkIqException(400, Unreachable);
        }
    }

    private static RepoSnapshot Snapshot(GitPack pack, string head, HashSet<string> shallow, Func<string, bool> wantText)
    {
        var top = pack.ReadCommit(head);
        var files = new List<RepoFile>();
        var read = 0L; // the source text held in memory is capped as a whole
        foreach (var e in pack.Files(top.Tree))
        {
            // regular files only: no links, no submodules
            if (e.Mode is "120000" or "160000") continue;
            var data = pack.Get(e.Sha, GitPack.Blob).Data;
            string? text = null;
            if (data.Length <= MaxReadBytes && read + data.Length <= MaxTotalText && wantText(e.Path))
            {
                text = Encoding.UTF8.GetString(data).TrimStart('﻿');
                read += data.Length;
            }
            files.Add(new RepoFile(e.Path, e.Sha, data.Length, text));
            if (files.Count >= MaxFiles) break;
        }

        // newest first, like "git log": each commit with the files it changed against its first parent
        var history = new List<RepoCommit>();
        var seen = new HashSet<string> { head };
        var queue = new PriorityQueue<(string Sha, GitPack.CommitInfo Info), long>();
        queue.Enqueue((head, top), -top.Time);
        while (queue.TryDequeue(out var next, out _))
        {
            var (sha, info) = next;
            var changed = new List<string>();
            var parent = info.Parents.Count > 0 ? info.Parents[0] : null;
            // a merge lists nothing, and neither does the oldest commit downloaded: what it changed is not known
            if (info.Parents.Count < 2 && !shallow.Contains(sha) && (parent == null || pack.Has(parent)))
                pack.Changed(parent == null ? null : pack.ReadCommit(parent).Tree, info.Tree, changed, MaxChangedPerCommit);
            history.Add(new RepoCommit(sha, info.Subject, changed));
            if (shallow.Contains(sha)) continue;
            foreach (var p in info.Parents)
                if (pack.Has(p) && seen.Add(p))
                {
                    var c = pack.ReadCommit(p);
                    queue.Enqueue((p, c), -c.Time);
                }
        }
        return new RepoSnapshot(head, files, history);
    }

    // ---- the protocol ----

    private static byte[] Packet(string line) => Encoding.UTF8.GetBytes((Encoding.UTF8.GetByteCount(line) + 4).ToString("x4") + line);

    /// <summary>The next packet, or null for the separator that carries no data.</summary>
    private static byte[]? NextPacket(byte[] data, ref int at)
    {
        var length = Convert.ToInt32(Encoding.ASCII.GetString(data, at, 4), 16);
        if (length == 0) { at += 4; return null; }
        if (length < 4 || at + length > data.Length) throw new InvalidDataException("Bad packet.");
        var packet = data[(at + 4)..(at + length)];
        at += length;
        return packet;
    }

    private sealed class Session : IDisposable
    {
        private readonly GitRepo _repo;
        private readonly Target _target;
        private readonly HttpClient? _http;

        public Session(GitRepo repo, Target target, string? token)
        {
            (_repo, _target) = (repo, target);
            if (target.Demo) return;
            _http = new HttpClient(repo.Handler?.Invoke() ?? Pinned(target.Addresses)) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("git/2.40 ValuePulse-CodeMap");
            if (!string.IsNullOrEmpty(token))
                _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token)));
        }

        public void Dispose() => _http?.Dispose();

        /// <summary>Connects only to the addresses that were checked, so the name cannot be pointed elsewhere in between.</summary>
        private static SocketsHttpHandler Pinned(IPAddress[] addresses) => new()
        {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false,
            ConnectCallback = async (context, ct) =>
            {
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch { socket.Dispose(); throw; }
            },
        };

        public async Task<string> HeadAsync(string branch, CancellationToken ct)
        {
            var data = _http == null
                ? await _repo.LocalAsync(_target.Url, null, ct, "--advertise-refs")
                : await SendAsync(new HttpRequestMessage(HttpMethod.Get, _target.Url + "/info/refs?service=git-upload-pack"), ct);
            if (data.Length == 0) throw new InvalidDataException("Not a Git server.");
            var wanted = "refs/heads/" + branch;
            var at = 0;
            while (at < data.Length)
            {
                if (NextPacket(data, ref at) is not { } packet) continue;
                var line = Encoding.UTF8.GetString(packet).Split('\0', 2)[0].TrimEnd('\n');
                if (line.StartsWith('#')) continue;
                var parts = line.Split(' ', 2);
                if (parts.Length != 2 || parts[0].Length != 40 || !parts[0].All(char.IsAsciiHexDigitLower)) throw new InvalidDataException("Not a ref list.");
                if (parts[1] == wanted) return parts[0];
            }
            throw new WorkIqException(400, $"The repository has no branch named {branch}.");
        }

        /// <summary>The branch's last commits as one pack, and the commits whose parents were left out.</summary>
        public async Task<(byte[] Pack, HashSet<string> Shallow)> FetchAsync(string head, CancellationToken ct)
        {
            var body = new MemoryStream();
            body.Write(Packet($"want {head} side-band-64k ofs-delta no-progress\n"));
            body.Write(Packet($"deepen {Depth}\n"));
            body.Write("0000"u8);
            body.Write(Packet("done\n"));
            byte[] data;
            if (_http == null) data = await _repo.LocalAsync(_target.Url, body.ToArray(), ct);
            else
            {
                var request = new HttpRequestMessage(HttpMethod.Post, _target.Url + "/git-upload-pack") { Content = new ByteArrayContent(body.ToArray()) };
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-git-upload-pack-request");
                data = await SendAsync(request, ct);
            }
            var shallow = new HashSet<string>();
            var pack = new MemoryStream();
            var at = 0;
            while (at < data.Length)
            {
                if (NextPacket(data, ref at) is not { Length: > 0 } packet) continue;
                if (packet[0] == 1) pack.Write(packet, 1, packet.Length - 1);
                else if (packet[0] == 3) throw new InvalidDataException("The server reported an error.");
                else if (packet[0] != 2)
                {
                    var line = Encoding.UTF8.GetString(packet).TrimEnd('\n');
                    if (line.StartsWith("shallow ", StringComparison.Ordinal)) shallow.Add(line[8..]);
                }
            }
            return (pack.ToArray(), shallow);
        }

        private async Task<byte[]> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var response = await _http!.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new WorkIqException(400, "The repository refused the sign-in. Check the read token.");
            if (!response.IsSuccessStatusCode) throw new WorkIqException(400, Unreachable); // a redirect is not followed
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            return await ReadAllAsync(stream, ct);
        }
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken ct)
    {
        var all = new MemoryStream();
        var chunk = new byte[81920];
        int n;
        while ((n = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (all.Length + n > MaxCloneBytes) throw new WorkIqException(400, TooLarge);
            all.Write(chunk, 0, n);
        }
        return all.ToArray();
    }

    /// <summary>A demo folder, served by the local Git program as a server would.</summary>
    private async Task<byte[]> LocalAsync(string folder, byte[]? request, CancellationToken ct, params string[] options)
    {
        var psi = new ProcessStartInfo(Executable) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-c", "core.hooksPath=/dev/null", "upload-pack", "--stateless-rpc" }.Concat(options).Append(folder)) psi.ArgumentList.Add(a);
        psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        psi.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        psi.Environment.Remove("GIT_PROTOCOL");
        Process? started;
        try { started = Process.Start(psi); }
        catch (Win32Exception) { throw new WorkIqException(500, "Git is not installed on the server, so the demo folder cannot be read."); }
        using var process = started ?? throw new WorkIqException(500, "Git could not be started.");
        try
        {
            var output = ReadAllAsync(process.StandardOutput.BaseStream, ct);
            var error = process.StandardError.ReadToEndAsync(ct);
            if (request != null) await process.StandardInput.BaseStream.WriteAsync(request, ct);
            process.StandardInput.Close();
            var data = await output;
            await error;
            await process.WaitForExitAsync(ct);
            return process.ExitCode == 0 ? data : throw new WorkIqException(400, Unreachable);
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }
}
