using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.VectorDB;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>A numbered source of an answer: its link, site, page title and preview image.</summary>
    public sealed class AnswerSource
    {
        public int N { get; set; }
        public string Url { get; set; } = "";
        public string Host { get; set; } = "";
        public string? Site { get; set; }
        public string? Title { get; set; }
        public string? Image { get; set; }
        public string? Age { get; set; }
    }

    /// <summary>
    /// One composed answer from web findings (and the citation look shared with connector answers): a title, a line
    /// with the date and sources, a direct lead, the content with inline citation pills after each claim, story
    /// thumbnails and category tags for lists, and an expandable stack of every source.
    /// </summary>
    public sealed class AnswerComposer
    {
        private static readonly HttpClient Http = CreateHttp();
        private readonly OpenAIService _ai;
        private readonly ICurrentUserContext _user;
        private readonly ILogger<AnswerComposer> _log;

        public AnswerComposer(OpenAIService ai, ICurrentUserContext user, ILogger<AnswerComposer> log)
        {
            _ai = ai; _user = user; _log = log;
        }

        private static HttpClient CreateHttp()
        {
            var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(4) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; ValuePulsePreview/1.0)");
            h.DefaultRequestHeaders.Accept.ParseAdd("text/html");
            return h;
        }

        private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        private static string Plain(string? html) => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html ?? "", "<[^>]+>", " ")), @"\s+", " ").Trim();

        /// <summary>the pages' titles, site names and preview images (og:image), fetched in parallel with a short timeout</summary>
        public static async Task EnrichAsync(List<AnswerSource> sources, CancellationToken ct)
        {
            using var gate = new SemaphoreSlim(8);
            await Task.WhenAll(sources.Take(16).Select(async s =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    // up to two redirects, each hop checked again (a public page can't send the fetch inside)
                    var url = s.Url;
                    HttpResponseMessage? res = null;
                    for (var hop = 0; hop < 3; hop++)
                    {
                        if (!await IsPublicHttpsAsync(url, ct)) { res?.Dispose(); return; }
                        res?.Dispose();
                        res = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                        if ((int)res.StatusCode is >= 300 and < 400 && res.Headers.Location is { } loc)
                        {
                            url = new Uri(new Uri(url), loc).ToString();
                            continue;
                        }
                        break;
                    }
                    using var _ = res;
                    if (res == null) return;
                    if (!res.IsSuccessStatusCode || res.Content.Headers.ContentType?.MediaType?.Contains("html") != true) return;
                    await using var stream = await res.Content.ReadAsStreamAsync(ct);
                    var buf = new byte[200_000];
                    int read = 0, n;
                    while (read < buf.Length && (n = await stream.ReadAsync(buf.AsMemory(read), ct)) > 0) read += n;
                    var html = Encoding.UTF8.GetString(buf, 0, read);
                    string? Meta(string prop) => Regex.Match(html, $@"<meta[^>]+(?:property|name)=[""']{Regex.Escape(prop)}[""'][^>]*content=[""']([^""']+)[""']", RegexOptions.IgnoreCase) is { Success: true } m1 ? m1.Groups[1].Value
                        : Regex.Match(html, $@"<meta[^>]+content=[""']([^""']+)[""'][^>]*(?:property|name)=[""']{Regex.Escape(prop)}[""']", RegexOptions.IgnoreCase) is { Success: true } m2 ? m2.Groups[1].Value : null;
                    s.Title ??= WebUtility.HtmlDecode(Meta("og:title") ?? Regex.Match(html, @"<title[^>]*>([^<]{3,300})</title>", RegexOptions.IgnoreCase).Groups[1].Value).Trim();
                    s.Site ??= WebUtility.HtmlDecode(Meta("og:site_name") ?? "").Trim();
                    var img = Meta("og:image") ?? Meta("twitter:image") ?? Meta("og:image:url");
                    if (!string.IsNullOrEmpty(img) && Uri.TryCreate(res.RequestMessage?.RequestUri ?? new Uri(s.Url), WebUtility.HtmlDecode(img), out var abs) && abs.Scheme == "https")
                        s.Image = abs.ToString();
                }
                catch { /* a page that can't be previewed keeps its link */ }
                finally { gate.Release(); }
            }));
            foreach (var s in sources)
            {
                if (string.IsNullOrWhiteSpace(s.Site)) s.Site = NiceSite(s.Host);
                if (string.IsNullOrWhiteSpace(s.Title)) s.Title = s.Site;
            }
        }

        /// <summary>only public https hosts are previewed (never localhost, private networks or cloud metadata)</summary>
        private static async Task<bool> IsPublicHttpsAsync(string url, CancellationToken ct)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https" || u.IsLoopback || u.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6)
                return false;
            try
            {
                var addrs = await System.Net.Dns.GetHostAddressesAsync(u.DnsSafeHost, ct);
                return addrs.Length > 0 && addrs.All(a =>
                {
                    if (System.Net.IPAddress.IsLoopback(a) || a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || a.IsIPv6UniqueLocal) return false;
                    var b = a.MapToIPv4().GetAddressBytes();
                    return a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork
                        || !(b[0] == 10 || b[0] == 127 || b[0] == 0 || (b[0] == 169 && b[1] == 254) || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127));
                });
            }
            catch { return false; }
        }

        /// <summary>"news.yahoo.com" → "Yahoo", "apnews.com" → "AP News"</summary>
        public static string NiceSite(string host)
        {
            var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["apnews.com"] = "AP News", ["reuters.com"] = "Reuters", ["cnbc.com"] = "CNBC", ["nbcnews.com"] = "NBC News", ["cbsnews.com"] = "CBS News",
                ["aljazeera.com"] = "Al Jazeera", ["bbc.com"] = "BBC", ["bbc.co.uk"] = "BBC", ["nytimes.com"] = "New York Times", ["wsj.com"] = "WSJ",
                ["bloomberg.com"] = "Bloomberg", ["ft.com"] = "Financial Times", ["theguardian.com"] = "The Guardian", ["cnn.com"] = "CNN",
                ["foxnews.com"] = "Fox News", ["washingtonpost.com"] = "Washington Post", ["github.com"] = "GitHub", ["mail.google.com"] = "Gmail",
                ["drive.google.com"] = "Google Drive", ["docs.google.com"] = "Google Docs", ["calendar.google.com"] = "Google Calendar",
                ["iata.org"] = "IATA", ["icao.int"] = "ICAO", ["faa.gov"] = "FAA", ["imf.org"] = "IMF", ["oecd.org"] = "OECD", ["who.int"] = "WHO",
                ["worldbank.org"] = "World Bank", ["economist.com"] = "The Economist", ["forbes.com"] = "Forbes", ["mckinsey.com"] = "McKinsey",
                ["gartner.com"] = "Gartner", ["statista.com"] = "Statista", ["investing.com"] = "Investing.com", ["yahoo.com"] = "Yahoo",
                ["marketwatch.com"] = "MarketWatch", ["businessinsider.com"] = "Business Insider", ["techcrunch.com"] = "TechCrunch",
                ["theverge.com"] = "The Verge", ["axios.com"] = "Axios", ["politico.com"] = "Politico", ["npr.org"] = "NPR", ["wikipedia.org"] = "Wikipedia",
            };
            var h = host.StartsWith("www.") ? host[4..] : host;
            // work apps by their product name, not their host ("Office365", "Netorgft17801773")
            if (h.EndsWith("-my.sharepoint.com") || h.EndsWith("onedrive.live.com") || h == "1drv.ms") return "OneDrive";
            if (h.EndsWith(".sharepoint.com")) return "SharePoint";
            if (h.StartsWith("outlook.") || h.EndsWith(".outlook.com")) return "Outlook";
            if (h.StartsWith("teams.") && (h.EndsWith("microsoft.com") || h.EndsWith("live.com") || h.EndsWith("cloud.microsoft"))) return "Teams";
            if (h.EndsWith("slack.com")) return "Slack";
            if (h == "docs.google.com" || h == "sheets.google.com" || h == "slides.google.com") return "Google Docs";
            foreach (var k in known) if (h == k.Key || h.EndsWith("." + k.Key)) return k.Value;
            var parts = h.Split('.');
            // "bbc.co.uk", "abc.net.au": the name is before the second-level part
            var core = parts.Length >= 3 && parts[^2] is "co" or "com" or "net" or "org" or "gov" or "ac" or "edu" ? parts[^3] : parts.Length >= 2 ? parts[^2] : h;
            return core.Length <= 3 ? core.ToUpperInvariant() : char.ToUpperInvariant(core[0]) + core[1..];
        }

        /// <summary>the site's icon; a workspace subdomain (acme.slack.com, acme.atlassian.net) has none, so its app's is used</summary>
        public static string Favicon(string host)
        {
            var parts = host.Split('.');
            var root = parts.Length > 2 && host.EndsWith(".slack.com") || host.EndsWith(".atlassian.net") || host.EndsWith(".zendesk.com")
                || host.EndsWith(".sharepoint.com") || host.EndsWith(".salesforce.com") || host.EndsWith(".force.com") || host.EndsWith(".hubspot.com") || host.EndsWith(".monday.com")
                ? string.Join('.', parts.TakeLast(2)) : host;
            return $"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(root)}&sz=64";
        }

        /// <summary>
        /// Turns the model's markdown into the answer body: [n] markers become citation pills (site icon + name, "+k"
        /// for more), [[Tag]] becomes a category tag, numbered items that cite a source with a preview image get its
        /// thumbnail. Any HTML the model (or a web page) wrote is escaped first.
        /// </summary>
        public static string Render(string markdown, IReadOnlyList<AnswerSource> sources)
        {
            var byN = sources.ToDictionary(s => s.N);
            var text = markdown.Replace("<", "&lt;");
            // runs of markers: [1][3] or [1, 3] or [1,3]
            text = Regex.Replace(text, @"(?:\s*\[(\d+(?:\s*,\s*\d+)*)\])+", m =>
            {
                var ns = Regex.Matches(m.Value, @"\d+").Select(x => int.Parse(x.Value)).Distinct().Where(byN.ContainsKey).ToList();
                if (ns.Count == 0) return "";
                var first = byN[ns[0]];
                var more = ns.Count > 1 ? $"<span>+{ns.Count - 1}</span>" : "";
                var tip = string.Join(" · ", ns.Select(n => byN[n].Title ?? byN[n].Host));
                return $" <a data-cite href=\"{E(first.Url)}\" target=\"_blank\" rel=\"noopener\" title=\"{E(tip)}\" data-n=\"{string.Join(",", ns)}\"><img src=\"{E(Favicon(first.Host))}\" alt=\"\" loading=\"lazy\">{E(first.Site ?? first.Host)}{more}</a>";
            });
            // a pill goes after the sentence's punctuation ("results. [GitHub]", not "results [GitHub] .")
            text = Regex.Replace(text, @"\s*((?:<a data-cite[^>]*>.*?</a>\s*)+)([.,;:!?])", m => $"{m.Groups[2].Value} {m.Groups[1].Value.Trim()}");
            text = Regex.Replace(text, @"\[\[([^\]\n]{2,30})\]\]", m => $"<span data-tag>{E(m.Groups[1].Value.Trim())}</span>");
            // a numbered story that cites a source with a picture shows it
            var used = new HashSet<string>();
            text = Regex.Replace(text, @"^(\s*\d+\.\s+)(.+)$", m =>
            {
                var ns = Regex.Matches(m.Groups[2].Value, @"data-n=""([\d,]+)""").SelectMany(x => x.Groups[1].Value.Split(',')).Select(int.Parse);
                var img = ns.Select(n => byN.GetValueOrDefault(n)?.Image).FirstOrDefault(i => i != null && !used.Contains(i));
                if (img == null) return m.Value;
                used.Add(img);
                return $"{m.Groups[1].Value}&#8203;<img data-thumb src=\"{E(img)}\" alt=\"\" loading=\"lazy\" referrerpolicy=\"no-referrer\">{m.Groups[2].Value}";
            }, RegexOptions.Multiline);
            return text;
        }

        /// <summary>The header: the title, the date and where it came from, and the expandable list of sources.</summary>
        public static string Header(string? title, IReadOnlyList<AnswerSource> sources, string kind, double seconds)
        {
            var sb = new StringBuilder("<header data-answer-head>");
            if (!string.IsNullOrWhiteSpace(title)) sb.Append($"<h2>{E(title)}</h2>");
            // the sites, unless the kind already names them ("Read Slack" needs no "· Slack")
            var sites = sources.Select(s => s.Site ?? s.Host).Distinct().Where(site => !kind.Contains(site, StringComparison.OrdinalIgnoreCase)).ToList();
            var by = sites.Count == 0 ? "" : " · " + string.Join(", ", sites.Take(2)) + (sites.Count > 2 ? $" and {sites.Count - 2} more" : "");
            sb.Append($"<p>{E(DateTime.Now.ToString("dddd, MMMM d, yyyy"))} · {E(kind)}{E(by)} · {seconds:0}s</p>");
            if (sources.Count > 0)
            {
                sb.Append("<details data-sources><summary><span data-fav-stack>");
                foreach (var s in sources.DistinctBy(s => s.Host).Take(4)) sb.Append($"<img src=\"{E(Favicon(s.Host))}\" alt=\"\" loading=\"lazy\">");
                sb.Append($"</span>{sources.Count} source{(sources.Count == 1 ? "" : "s")}</summary><ol>");
                foreach (var s in sources)
                    sb.Append($"<li><a href=\"{E(s.Url)}\" target=\"_blank\" rel=\"noopener\"><img src=\"{E(Favicon(s.Host))}\" alt=\"\" loading=\"lazy\"><span><b>{E(s.Title)}</b><small>{E(s.Site)} · {E(s.Host)}</small></span></a></li>");
                sb.Append("</ol></details>");
            }
            return sb.Append("</header>").ToString();
        }

        /// <summary>Web findings → one composed answer with citations. Null when the model can't be reached.</summary>
        public async Task<(string? Title, string Body, List<AnswerSource> Sources)?> ComposeWebAsync(string question, List<UniversalSearchDocument> docs, CancellationToken ct)
        {
            var sources = new List<AnswerSource>();
            var findings = new StringBuilder();
            var k = 0;
            foreach (var d in docs)
            {
                var refs = new List<int>();
                if (d.AdditionalPayload.TryGetValue("source_urls", out var urls) && urls is JsonElement arr && arr.ValueKind == JsonValueKind.Array)
                    foreach (var u in arr.EnumerateArray())
                    {
                        if (!Uri.TryCreate(u.ToString(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) continue;
                        var existing = sources.FirstOrDefault(s => s.Url == uri.ToString());
                        if (existing == null) sources.Add(existing = new AnswerSource { N = sources.Count + 1, Url = uri.ToString(), Host = uri.Host.Replace("www.", "") });
                        refs.Add(existing.N);
                    }
                var body = d.AdditionalPayload.TryGetValue("full_analysis", out var fa) ? Plain(fa?.ToString()) : Plain(d.Description);
                findings.AppendLine($"Finding {++k}: {d.Name} (sources {string.Join(", ", refs.Select(r => $"[{r}]"))})");
                findings.AppendLine(body.Length > 3000 ? body[..3000] : body);
                findings.AppendLine();
            }
            if (sources.Count > 20) sources = sources.Take(20).ToList();
            return await ComposeAsync(question, findings.ToString(), sources, ct);
        }

        /// <summary>The web search as it came back (the search model's findings and every page it read) → one cited answer.</summary>
        public async Task<(string? Title, string Body, List<AnswerSource> Sources)?> ComposeRawAsync(string question, List<ValuePulse.Backend.Models.API.Search.SourceReference> raw, CancellationToken ct)
        {
            var sources = new List<AnswerSource>();
            foreach (var r in raw.Where(r => !string.IsNullOrWhiteSpace(r.Url)))
            {
                if (!Uri.TryCreate(r.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || sources.Any(s => s.Url == uri.ToString())) continue;
                sources.Add(new AnswerSource { N = sources.Count + 1, Url = uri.ToString(), Host = uri.Host.Replace("www.", ""), Title = string.IsNullOrWhiteSpace(r.Title) ? null : r.Title.Trim(), Age = r.Age });
                if (sources.Count == 20) break;
            }
            if (sources.Count == 0) return null;
            var findings = string.Join("\n\n", raw.Where(r => string.IsNullOrWhiteSpace(r.Url)).Select(r => r.Snippet));
            return await ComposeAsync(question, findings, sources, ct);
        }

        private async Task<(string? Title, string Body, List<AnswerSource> Sources)?> ComposeAsync(string question, string findings, List<AnswerSource> sources, CancellationToken ct)
        {
            var enrich = EnrichAsync(sources, ct);
            var prompt = new StringBuilder();
            prompt.AppendLine("Write ONE answer to the question from the research notes and sources below, for a business reader.");
            prompt.AppendLine($"Today is {DateTime.Now:dddd, MMMM d, yyyy}.");
            prompt.AppendLine("Format (markdown):");
            prompt.AppendLine("- First line: '# ' and a short title (e.g. \"Today's top news\", \"Delta's latest earnings\").");
            prompt.AppendLine("- Then one or two sentences that answer directly.");
            prompt.AppendLine("- For several items (news, options, companies): a numbered list of 4-7 items, most important first; each item starts with the category in double brackets, then the headline in bold, then 1-2 sentences, e.g. `1. [[World]] **Trump, Xi and Putin meet in China.** The leaders ... [2][5]`.");
            prompt.AppendLine("- Otherwise short paragraphs or bullets with bold lead-ins. Up to ~300 words. No 'At a glance', no source list, no closing summary.");
            prompt.AppendLine("- Cite every fact right after its sentence with the source numbers, like [3] or [2][7]. Match each fact to the source whose title it comes from. Use only those numbers. Never invent facts, numbers or dates.");
            prompt.AppendLine("- Present current news as current. Do NOT add a date caveat to each item. Only if the newest sources are clearly older than the question asks (e.g. days old for 'today'), say so once in the opening sentence.");
            prompt.AppendLine("- If sources disagree on a fact, say so in one short clause.");
            // PulseIQ's readers are the company's staff at work, not travellers or shoppers
            prompt.AppendLine("- The reader works at a company and asks for work: no consumer advice (never \"check your airline app\", \"before you travel\", \"contact your provider\"). For a benchmark, lead with the latest figure, its period and the authoritative source.");
            prompt.AppendLine();
            prompt.AppendLine($"Question: {question}");
            prompt.AppendLine();
            if (!string.IsNullOrWhiteSpace(findings))
            {
                prompt.AppendLine("Research notes:");
                prompt.AppendLine(findings.Length > 12000 ? findings[..12000] : findings);
                prompt.AppendLine();
            }
            await enrich;
            prompt.AppendLine("Sources:");
            foreach (var src in sources) prompt.AppendLine($"[{src.N}] {src.Site} — {src.Title}{(src.Age != null ? $" ({src.Age})" : "")}");
            try
            {
                var md = await _ai.GetChatCompletionAsync(prompt.ToString(), new AiModelRequestContext
                {
                    CompanyId = _user.CompanyId, UserId = _user.UserId, SessionId = "compose-" + Guid.NewGuid().ToString("N")[..10],
                    ComponentId = "pulseiq-answer-composer", ComponentName = "PulseIQ Answer Composer", TierKey = "tier2",
                }, ct);
                if (string.IsNullOrWhiteSpace(md)) return null;
                md = md.Trim();
                string? title = null;
                var first = Regex.Match(md, @"^#\s+(.+)$", RegexOptions.Multiline);
                if (first.Success && first.Index < 5)
                {
                    title = first.Groups[1].Value.Trim();
                    md = md[(first.Index + first.Length)..].Trim();
                }
                return (title, Render(md, sources), sources);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Answer composition failed");
                return null;
            }
        }
    }
}
