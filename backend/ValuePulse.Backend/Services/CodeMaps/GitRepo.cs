using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Services.CodeMaps;

public sealed record RepoFile(string Path, string Sha, long Size, string? Text);
public sealed record RepoCommit(string Sha, string Subject, List<string> Files);
public sealed record RepoSnapshot(string Commit, List<RepoFile> Files, List<RepoCommit> History);

/// <summary>
/// Reads a Git repository without ever running anything in it: a shallow bare clone, then plain object reads.
/// Addresses must be HTTPS on a public host, pinned to the address that was checked, with no redirects. In Development
/// only, a folder under the configured demo folder is also allowed.
/// </summary>
public sealed class GitRepo
{
    private const long MaxCloneBytes = 200L * 1024 * 1024;
    private const int MaxFiles = 3000, MaxReadBytes = 200_000, MaxTotalText = 25_000_000;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);
    private readonly string? _demo;

    public GitRepo(IConfiguration config, IWebHostEnvironment env)
    {
        if (env.IsDevelopment())
            _demo = Path.GetFullPath(config["CodeMaps:DemoFolder"] ?? Path.Combine(Path.GetTempPath(), "valuepulse-codemap-demo"));
    }

    private sealed record Target(string Url, List<string> Config);

    private bool IsDemo(string url)
    {
        if (_demo == null || !Path.IsPathFullyQualified(url)) return false;
        var full = Path.GetFullPath(url);
        return full.StartsWith(_demo + Path.DirectorySeparatorChar, StringComparison.Ordinal)
               && new DirectoryInfo(full) is { Exists: true, LinkTarget: null };
    }

    /// <summary>Throws a readable 400 when the address is not allowed.</summary>
    public async Task CheckAsync(string url, CancellationToken ct) => await TargetAsync(url, ct);

    private async Task<Target> TargetAsync(string url, CancellationToken ct)
    {
        if (IsDemo(url)) return new Target(Path.GetFullPath(url), new() { "protocol.file.allow=always" });
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
            throw new WorkIqException(400, "Use the repository's https:// address.");
        if (u.UserInfo.Length > 0) throw new WorkIqException(400, "Leave the sign-in out of the address and put the token in the token box.");
        IPAddress[] ips;
        try { ips = await Dns.GetHostAddressesAsync(u.DnsSafeHost, ct); }
        catch (SocketException) { throw new WorkIqException(400, $"The host {u.Host} could not be found."); }
        if (ips.Length == 0 || ips.Any(ip => !IsPublic(ip)))
            throw new WorkIqException(400, "That address points to a local or private network. Use a public https:// address.");
        var pinned = ips[0].AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ips[0]}]" : ips[0].ToString();
        return new Target(u.AbsoluteUri, new()
        {
            "protocol.https.allow=always", "http.followRedirects=false",
            $"http.curloptResolve={u.DnsSafeHost}:{u.Port}:{pinned}",
        });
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
    public async Task<string> HeadAsync(string url, string branch, string? token, CancellationToken ct)
    {
        var t = await TargetAsync(url, ct);
        var output = await RunAsync(t, token, null, ct, "ls-remote", "--", t.Url, $"refs/heads/{branch}");
        var sha = output.Split('\t', 2)[0].Trim();
        return sha.Length >= 40 ? sha : throw new WorkIqException(400, $"The repository has no branch named {branch}.");
    }

    public async Task<RepoSnapshot> ReadAsync(string url, string branch, string? token, Func<string, bool> wantText, CancellationToken ct)
    {
        var t = await TargetAsync(url, ct);
        var dir = Path.Combine(Path.GetTempPath(), "vp-codemap-" + Guid.NewGuid().ToString("N"));
        try
        {
            var source = IsDemo(url) ? "file://" + t.Url : t.Url;
            await RunAsync(t, token, dir, ct, "clone", "--bare", "--depth", "50", "--single-branch", "--no-tags", "--branch", branch, "--", source, dir);
            var head = (await RunAsync(t, null, null, ct, "--git-dir", dir, "rev-parse", "HEAD")).Trim();
            var tree = await RunAsync(t, null, null, ct, "--git-dir", dir, "ls-tree", "-r", "-l", "-z", "HEAD");
            var files = new List<RepoFile>();
            var read = 0L; // the source text held in memory is capped as a whole
            foreach (var line in tree.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var tab = line.IndexOf('\t');
                var meta = line[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                // regular files only: no links, no submodules
                if (meta[1] != "blob" || meta[0] == "120000" || !long.TryParse(meta[3], out var size)) continue;
                var path = line[(tab + 1)..];
                string? text = null;
                if (size <= MaxReadBytes && read + size <= MaxTotalText && wantText(path))
                {
                    text = await RunAsync(t, null, null, ct, "--git-dir", dir, "cat-file", "blob", meta[2]);
                    read += size;
                }
                files.Add(new RepoFile(path, meta[2], size, text));
                if (files.Count >= MaxFiles) break;
            }
            var log = await RunAsync(t, null, null, ct, "--git-dir", dir, "-c", "core.quotePath=false", "log", "--no-renames", "--name-only", "--format=%x01%H%x02%s", "HEAD");
            var history = log.Split('\u0001', StringSplitOptions.RemoveEmptyEntries).Select(block =>
            {
                var lines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                var first = lines[0].Split('\u0002', 2);
                return new RepoCommit(first[0], first.Length > 1 ? first[1] : "", lines.Skip(1).ToList());
            }).ToList();
            return new RepoSnapshot(head, files, history);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The Git program to run.</summary>
    public string Executable { get; init; } = "git";

    private async Task<string> RunAsync(Target target, string? token, string? watchDir, CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo(Executable){ RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var c in new[] { "protocol.allow=never", "credential.helper=", "core.hooksPath=/dev/null" }.Concat(target.Config)) { psi.ArgumentList.Add("-c"); psi.ArgumentList.Add(c); }
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        psi.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        if (!string.IsNullOrEmpty(token))
        {
            // in the environment, so the token never shows in the process list
            psi.Environment["GIT_CONFIG_COUNT"] = "1";
            psi.Environment["GIT_CONFIG_KEY_0"] = "http.extraHeader";
            psi.Environment["GIT_CONFIG_VALUE_0"] = "Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token));
        }
        Process? started;
        try { started = Process.Start(psi); }
        catch (Win32Exception) { throw new WorkIqException(500, "Git is not installed on the server, so repositories cannot be read. Ask an administrator to add it."); }
        using var process = started ?? throw new WorkIqException(500, "Git could not be started.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        var stdout = process.StandardOutput.ReadToEndAsync(limit.Token);
        var stderr = process.StandardError.ReadToEndAsync(limit.Token);
        try
        {
            while (!process.HasExited)
            {
                await Task.WhenAny(process.WaitForExitAsync(limit.Token), Task.Delay(500, limit.Token));
                limit.Token.ThrowIfCancellationRequested();
                if (watchDir != null && Directory.Exists(watchDir) && SizeOf(watchDir) > MaxCloneBytes)
                    throw new WorkIqException(400, "The repository is larger than the 200 MB a code map can read.");
            }
            var output = await stdout;
            var error = await stderr;
            if (process.ExitCode != 0)
                throw new WorkIqException(400, error.Contains("Authentication", StringComparison.OrdinalIgnoreCase) || error.Contains("403") || error.Contains("could not read Username")
                    ? "The repository refused the sign-in. Check the read token."
                    : error.Contains("Remote branch") ? "The repository has no branch with that name."
                    : "The repository could not be reached. Check the address and that it still exists.");
            return output;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new WorkIqException(400, "The repository took too long to answer.");
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    private static long SizeOf(string dir)
    {
        try { return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); }
        catch (IOException) { return 0; }
    }
}
