/**
 * Help & docs: the user guide shipped with this build (public/guide/, written by guide.plugin.ts from ../guide).
 * Pure helpers (navigation, link rewriting, Markdown rendering, search, route → page) so they can be unit-tested.
 */
import { Marked, type Tokens } from "marked";

export type HelpGroup = { group: string; pages: Array<string> };
export type HelpTab = { tab: string; groups: Array<HelpGroup> };
export type HelpIndex = {
    missing?: boolean;
    name?: string;
    version?: string;
    tabs: Array<HelpTab>;
    pages: Record<string, { title: string; description: string }>;
};
export type HelpHeading = { id: string; text: string; level: 2 | 3 };
export type HelpHit = { id: string; title: string; group: string; snippet: string };
type SearchRow = { id: string; title: string; description: string; headings: string; text: string };

export const HELP_ROOT = "/help";
const ASSETS = "/guide";

/** "pulseiq/index" etc., in navigation order, with the tab and group each sits in */
export const flatNav = (index: HelpIndex) =>
    index.tabs.flatMap((t) => t.groups.flatMap((g) => g.pages.map((id) => ({ id, tab: t.tab, group: g.group }))));

export const helpHref = (id: string, hash = "") => `${HELP_ROOT}/${id}${hash ? `#${hash}` : ""}`;

/** GitHub-style heading slug, so in-page links like (#promoting-code) keep working */
export const slugify = (text: string) =>
    text
        .toLowerCase()
        .replace(/<[^>]+>/g, "")
        .replace(/&[a-z]+;|&#\d+;/g, "")
        .replace(/[^\p{L}\p{N}\s-]/gu, "")
        .trim()
        .replace(/\s/g, "-");

/** Normalises a/b/../c → a/c; an empty or folder path means that folder's index page */
const normalise = (path: string) => {
    const out: Array<string> = [];
    for (const part of path.split("/")) {
        if (part == "..") out.pop();
        else if (part && part != ".") out.push(part);
    }
    return out.join("/");
};

export type HelpLink =
    | { kind: "page"; id: string; hash: string }
    | { kind: "anchor"; hash: string }
    | { kind: "external"; href: string }
    | { kind: "app"; href: string };

/**
 * Where a link in page `from` goes. Relative (`../admin/index.md`, `ask-a-question.md`) and root (`/pulseiq/x`) guide
 * links become Help pages; http(s)/mailto open outside; a root path that isn't a guide page is an app route.
 */
export const resolveLink = (href: string, from: string, known?: (id: string) => boolean): HelpLink => {
    const raw = href.trim();
    if (/^(https?:|mailto:|tel:)/i.test(raw) || raw.startsWith("//")) return { kind: "external", href: raw };
    if (raw.startsWith("#")) return { kind: "anchor", hash: raw.slice(1) };
    const [pathPart, hash = ""] = raw.split("#") as [string, string?];
    const isRoot = pathPart.startsWith("/");
    const folder = from.includes("/") ? from.slice(0, from.lastIndexOf("/")) : "";
    const trailing = pathPart.endsWith("/") || pathPart == "" || /(^|\/)\.\.?$/.test(pathPart);
    let id = normalise(isRoot ? pathPart : `${folder}/${pathPart}`).replace(/\.mdx?$/i, "");
    if (trailing || !id) id = id ? `${id}/index` : "index";
    if (known) {
        if (!known(id) && known(`${id}/index`)) id = `${id}/index`;
        if (isRoot && !known(id)) return { kind: "app", href: raw };
    }
    return { kind: "page", id, hash };
};

/** Image paths are relative to the page's file (../images/x.png) or the guide root (/images/x.png) */
export const resolveAsset = (src: string, from: string) => {
    if (/^(https?:|data:)/i.test(src) || src.startsWith("//")) return src;
    const folder = from.includes("/") ? from.slice(0, from.lastIndexOf("/")) : "";
    return `${ASSETS}/${normalise(src.startsWith("/") ? src : `${folder}/${src}`)}`;
};

const escapeHtml = (s: string) =>
    s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");

/** Heading text for "On this page" is drawn as text, so marked's entities (&#39; …) must be decoded */
const decodeEntities = (s: string) =>
    s
        .replace(/&#(\d+);/g, (_, n) => String.fromCharCode(Number(n)))
        .replace(/&quot;/g, '"')
        .replace(/&lt;/g, "<")
        .replace(/&gt;/g, ">")
        .replace(/&amp;/g, "&");

/** Front matter + `[//]: # "…"` comments (screenshot notes) out; title and description back */
export const parsePage = (md: string) => {
    const fm = /^---\r?\n([\s\S]*?)\r?\n---\r?\n?/.exec(md);
    const value = (key: string) =>
        (new RegExp(`^${key}:\\s*(.*)$`, "m").exec(fm?.[1] ?? "")?.[1]?.trim() ?? "")
            .replace(/^(["'])(.*)\1$/, "$2")
            .replace(/\\"/g, '"');
    const body = (fm ? md.slice(fm[0].length) : md).replace(/^\[\/\/\]: #.*$/gm, "");
    return { title: value("title"), description: value("description"), body };
};

/** Renders a page: anchored h2/h3 (for "On this page"), rewritten links and images, raw HTML shown as text */
export const renderPage = (md: string, from: string, known?: (id: string) => boolean) => {
    const page = parsePage(md);
    const headings: Array<HelpHeading> = [];
    const used = new Map<string, number>();
    const marked = new Marked({
        gfm: true,
        async: false,
        renderer: {
            heading(this: any, { tokens, depth }: Tokens.Heading) {
                const inner = this.parser.parseInline(tokens) as string;
                const base = slugify(inner) || "section";
                const n = used.get(base) ?? 0;
                used.set(base, n + 1);
                const id = n ? `${base}-${n}` : base;
                if (depth == 2 || depth == 3)
                    headings.push({ id, text: decodeEntities(inner.replace(/<[^>]+>/g, "")), level: depth });
                return `<h${depth} id="${id}">${inner}</h${depth}>\n`;
            },
            link(this: any, { href, title, tokens }: Tokens.Link) {
                const inner = this.parser.parseInline(tokens) as string,
                    t = title ? ` title="${escapeHtml(title)}"` : "";
                if (/^\s*(javascript|vbscript|data):/i.test(href)) return inner;
                const to = resolveLink(href, from, known);
                if (to.kind == "external")
                    return `<a href="${escapeHtml(to.href)}"${t} target="_blank" rel="noopener noreferrer">${inner}</a>`;
                if (to.kind == "anchor") return `<a href="#${escapeHtml(to.hash)}"${t} data-help-anchor>${inner}</a>`;
                if (to.kind == "app") return `<a href="${escapeHtml(to.href)}"${t} data-help-app>${inner}</a>`;
                return `<a href="${escapeHtml(helpHref(to.id, to.hash))}"${t} data-help-page>${inner}</a>`;
            },
            image({ href, title, text }: Tokens.Image) {
                const t = title ? ` title="${escapeHtml(title)}"` : "";
                return `<img src="${escapeHtml(resolveAsset(href, from))}" alt="${escapeHtml(text)}"${t} loading="lazy">`;
            },
            // the guide has no intended raw HTML; placeholders such as <cloud> must show, and nothing may run
            html({ text }: Tokens.HTML | Tokens.Tag) {
                return escapeHtml(text);
            },
        },
    });
    const html = marked.parse(page.body) as string;
    return { ...page, html, headings };
};

/** Which guide page explains the page you're on (the Help & docs menu item opens it) */
export const helpPageFor = (path: string): string => {
    const p = path.split(/[?#]/)[0]!.replace(/\/+$/, "") || "/";
    const at = (prefix: string) => p == prefix || p.startsWith(`${prefix}/`);
    if (at(HELP_ROOT)) return p.slice(HELP_ROOT.length + 1) || "index";
    if (at("/workiq/wiki")) return "workiq/create-a-wiki-space";
    if (at("/workiq")) return "workiq/index";
    if (at("/collab")) {
        const app = p.split("/")[2];
        return (
            {
                mail: "collabiq/read-and-organize-mail",
                calendar: "collabiq/create-a-calendar-event",
                chat: "collabiq/chat-in-channels-and-direct-messages",
                meetings: "collabiq/join-a-video-meeting",
                recordings: "collabiq/watch-a-recording",
            }[app ?? ""] ?? "collabiq/index"
        );
    }
    if (p.startsWith("/bi/")) return "pulsebi/explore-a-dashboard";
    if (at("/bi")) return "pulsebi/index";
    if (at("/products")) return "data-products/index";
    if (at("/explorer")) return "data-products/query-data-in-explorer";
    if (at("/repositories")) return "data-products/browse-and-profile-tables";
    if (at("/connections")) return "data-products/connect-a-data-source";
    if (at("/decisioniq")) return "decisioniq/index";
    if (at("/access")) {
        const section = p.split("/")[2];
        return (
            {
                users: "admin/add-a-user",
                teams: "admin/create-a-team",
                roles: "admin/create-a-role",
                risk: "admin/review-access-risk",
                audit: "admin/read-the-audit-log",
                support: "admin/support-access",
                integrations: "admin/create-an-integration",
                security: "admin/require-two-step-verification",
                domains: "admin/manage-domains",
                departments: "admin/manage-domains",
                requests: "admin/handle-access-requests",
                data: "admin/grant-data-access",
            }[section ?? ""] ?? "admin/index"
        );
    }
    if (at("/users")) return "admin/add-a-user";
    if (at("/roles")) return "admin/create-a-role";
    if (at("/governance")) return "admin/read-the-audit-log";
    if (at("/aimodels")) return "admin/configure-ai-models";
    if (at("/company")) return "admin/company-settings";
    if (at("/jobs") || at("/workflows")) return "admin/jobs-and-workflows";
    if (at("/bo")) return "admin/index";
    if (at("/threads")) return "pulseiq/review-all-company-threads";
    if (p == "/") return "pulseiq/index";
    return "index";
};

// ---------- loading (fetched once per session; the version busts caches across upgrades) ----------
let indexPromise: Promise<HelpIndex> | null = null;
let searchPromise: Promise<Array<SearchRow>> | null = null;
const pageCache = new Map<string, Promise<string | null>>();

export const loadIndex = () =>
    (indexPromise ??= fetch(`${ASSETS}/index.json`, { cache: "no-cache" })
        .then((r) => (r.ok ? (r.json() as Promise<HelpIndex>) : Promise.reject(r.status)))
        .catch(() => {
            indexPromise = null;
            return { missing: true, tabs: [], pages: {} } as HelpIndex;
        }));

export const loadPage = async (id: string) => {
    const index = await loadIndex();
    if (!index.pages[id]) return null;
    if (!pageCache.has(id))
        pageCache.set(
            id,
            fetch(`${ASSETS}/${id}.md?v=${index.version ?? ""}`)
                .then((r) => (r.ok ? r.text() : null))
                .catch(() => null),
        );
    const md = await pageCache.get(id)!;
    if (md == null) pageCache.delete(id);
    return md;
};

const loadSearch = () =>
    (searchPromise ??= loadIndex().then((index) =>
        index.missing
            ? []
            : fetch(`${ASSETS}/search.json?v=${index.version ?? ""}`)
                  .then((r) => (r.ok ? (r.json() as Promise<Array<SearchRow>>) : []))
                  .catch(() => {
                      searchPromise = null;
                      return [];
                  }),
    ));

/** Every word must appear somewhere; titles count most, then headings, the description, and the text */
export const rankDocs = (rows: Array<SearchRow>, index: HelpIndex, query: string, limit = 20): Array<HelpHit> => {
    const words = query.toLowerCase().split(/\s+/).filter((w) => w.length > 1 || /\d/.test(w));
    if (!words.length) return [];
    const groupOf = new Map(flatNav(index).map((x) => [x.id, x.group]));
    return rows
        .map((r) => {
            const title = r.title.toLowerCase(),
                heads = r.headings.toLowerCase(),
                desc = r.description.toLowerCase(),
                text = r.text.toLowerCase();
            let score = 0;
            for (const w of words) {
                const s =
                    (title.includes(w) ? 10 : 0) + (heads.includes(w) ? 4 : 0) + (desc.includes(w) ? 3 : 0) + (text.includes(w) ? 1 : 0);
                if (!s) return null;
                score += s;
            }
            if (title.includes(query.toLowerCase().trim())) score += 10;
            const at = text.indexOf(words[0]!);
            const snippet =
                at < 0
                    ? r.description
                    : `${at > 60 ? "…" : ""}${r.text.slice(Math.max(0, at - 60), at + 100).trim()}${at + 100 < r.text.length ? "…" : ""}`;
            return { id: r.id, title: r.title, group: groupOf.get(r.id) ?? "", snippet, score };
        })
        .filter((x): x is HelpHit & { score: number } => !!x)
        .sort((a, b) => b.score - a.score)
        .slice(0, limit)
        .map(({ score: _score, ...hit }) => hit);
};

export const searchDocs = async (query: string, limit = 20) => {
    const [index, rows] = await Promise.all([loadIndex(), loadSearch()]);
    return rankDocs(rows, index, query, limit);
};
