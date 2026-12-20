import m from "mithril";
import { insertText, mic, voiceBar } from "./CollabVoice";

const tx = (s: string) => s;
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import type { Collab } from "./collab";
import { collabApi, collabLive, clock, dayKey, duration, face, hue, initials, shortDate } from "./collab";
import { newRecording } from "./CollabRecordings";
import { ClipCard } from "./CollabClip";
import { HuddleButton, HuddleCard, HuddleHost } from "./CollabHuddle";
import { LaterPanel, MoreActions, ScheduledPanel, SendLater, follow } from "./CollabFollowUps";
import {
    ChannelMenu,
    StatusButton,
    StatusDialog,
    UnreadsPanel,
    focus,
    unreadChannels,
    type Section,
} from "./CollabFocus";
import { MessageWork, WorkItemHost } from "./CollabWorkItems";
import { OrgChatCard, openProfile } from "./CollabOrg";
import { AgentReceipts } from "@elements/AgentReceipts";

const QUICK = ["👍", "❤️", "😂", "🎉", "👀", "✅"];
const EMOJI = [
    "😀",
    "😄",
    "😂",
    "🙂",
    "😉",
    "😍",
    "🤔",
    "😅",
    "😎",
    "🥳",
    "😮",
    "😢",
    "🙏",
    "👍",
    "👎",
    "👏",
    "🙌",
    "💪",
    "👀",
    "🔥",
    "🎉",
    "✅",
    "❌",
    "⚠️",
    "💡",
    "📈",
    "📉",
    "📊",
    "🚀",
    "⏰",
    "📌",
    "✈️",
    "💯",
    "❤️",
    "💙",
    "🤝",
    "☕",
    "🍕",
    "🧠",
    "🐛",
];
const MENTION = /@\[([^\]]+)\]\((user|product):(\d+)\)/g;
const myId = () => Number(($V.user.me as any)?.id ?? 0);
/** does this message @mention me (or everyone)? Worked out here: live messages arrive shaped for the sender */
const mentionsMe = (msg: Collab.ChatMessage) =>
    msg.userId != myId() &&
    (msg.body.includes(`](user:${myId()})`) || /(^|\s)@(channel|here|everyone)\b/.test(msg.body));
const isImage = (l: Collab.Link) =>
    l.kind == "upload" && /^image\/(png|jpe?g|gif|webp|svg\+xml)$/i.test(l.contentType ?? "");
const size = (n?: number | null) =>
    !n ? "" : n < 1024 ? `${n} B` : n < 1048576 ? `${Math.round(n / 1024)} KB` : `${(n / 1048576).toFixed(1)} MB`;

// ---- data product cards: live numbers from the product (rows, freshness, accuracy, SLA) ----

type Card = {
    name: string;
    kit: string;
    note?: string;
    rows?: number;
    metrics: Array<[string, string]>;
    denied?: boolean;
};
const cards = new Map<string, Promise<Card>>();
const cardData = new Map<string, Card>();
const loadCard = (id: string) => {
    if (!cards.has(id))
        cards.set(
            id,
            (async () => {
                try {
                    const [p, ins] = await Promise.all([
                        $U.http.query<any>({ method: "GET", url: `/products/${id}`, background: true } as any),
                        $U.http
                            .query<any>({ method: "GET", url: `/products/${id}/insights`, background: true } as any)
                            .catch(() => null),
                    ]);
                    const d = p?.data ?? p;
                    const assets: Array<any> = d.kit == "asset" ? [d] : (d.assets ?? []);
                    const rows = assets.reduce((n, a) => n + (Number(a?.repository?.figure?.value) || 0), 0);
                    const i = ins?.data ?? ins;
                    const pick = (label: string) => (i?.metrics ?? []).find((x: any) => x.label == label)?.value;
                    const metrics: Array<[string, string]> = [];
                    if (pick("Data Freshness")) metrics.push([$L.l2329, String(pick("Data Freshness"))]);
                    if (pick("Data Accuracy")) metrics.push([$L.l3351, String(pick("Data Accuracy"))]);
                    if (i?.sla) metrics.push(["SLA", `${Number(i.sla).toFixed(1)}%`]);
                    const card: Card = { name: d.name, kit: d.kit, note: d.note, rows: rows || undefined, metrics };
                    cardData.set(id, card);
                    return card;
                } catch {
                    const card: Card = { name: "", kit: "", metrics: [], denied: true };
                    cardData.set(id, card);
                    return card;
                }
            })().finally(() => m.redraw()),
        );
    return cardData.get(id);
};

const ProductCard = (id: string, label: string) => {
    const c = loadCard(id);
    return (
        <a
            data-product-card
            key={`p${id}`}
            href={`/products/${id}`}
            onclick={(e: MouseEvent) => (e.preventDefault(), m.route.set(`/products/${id}`))}
        >
            <i class="vp:i-[solar--database-bold-duotone]" />
            <div>
                <b>{c?.name || label}</b>
                {c?.kit && <small data-kit>{c.kit == "360" ? $L.l3352 : $L.l3040}</small>}
                {!c ? (
                    <small>{$L.l2811}</small>
                ) : c.denied ? (
                    <small>{$L.l3353}</small>
                ) : (
                    <ul>
                        {c.rows != null && (
                            <li>
                                <strong>{c.rows.toLocaleString()}</strong>
                                <span>{$L.l2719}</span>
                            </li>
                        )}
                        {c.metrics.map(([k, v]) => (
                            <li>
                                <strong>{v}</strong>
                                <span>{k}</span>
                            </li>
                        ))}
                    </ul>
                )}
            </div>
        </a>
    );
};

/** **bold**, _italic_, ~strike~, `code`, links, @mentions on one line; everything else is text. */
const inline = (text: string) => {
    const out: Array<m.Children> = [];
    const re =
        /(@\[[^\]]+\]\((?:user|product):\d+\)|(?:^|(?<=\s))@(?:channel|here|everyone)\b|\*\*[^*]+\*\*|_[^_\s][^_]*_|~[^~\s][^~]*~|`[^`]+`|https?:\/\/[^\s<]+)/g;
    let last = 0,
        hit: RegExpExecArray | null;
    while ((hit = re.exec(text))) {
        if (hit.index > last) out.push(text.slice(last, hit.index));
        const t = hit[0];
        const mm = /^@\[([^\]]+)\]\((user|product):(\d+)\)$/.exec(t);
        if (mm) {
            if (mm[2] == "user")
                out.push(
                    <span data-mention data-me={Number(mm[3]) == myId()}>
                        @{mm[1]}
                    </span>,
                );
            else
                out.push(
                    <a
                        data-mention
                        data-product
                        href={`/products/${mm[3]}`}
                        onclick={(e: MouseEvent) => (e.preventDefault(), m.route.set(`/products/${mm[3]}`))}
                    >
                        <i class="vp:i-[solar--database-linear]" />
                        {mm[1]}
                    </a>,
                );
        } else if (t.startsWith("@"))
            out.push(
                <span data-mention data-me>
                    {t}
                </span>,
            );
        else if (t.startsWith("**")) out.push(<b>{t.slice(2, -2)}</b>);
        else if (t.startsWith("_")) out.push(<i>{t.slice(1, -1)}</i>);
        else if (t.startsWith("~")) out.push(<s>{t.slice(1, -1)}</s>);
        else if (t.startsWith("`")) out.push(<code>{t.slice(1, -1)}</code>);
        else if (internal(t))
            out.push(
                <a
                    href={internal(t)!.href}
                    data-internal
                    onclick={(e: MouseEvent) => (e.preventDefault(), m.route.set(internal(t)!.href))}
                >
                    <i class={internal(t)!.icon} />
                    {internal(t)!.label}
                </a>,
            );
        else
            out.push(
                <a href={t} target="_blank" rel="noopener">
                    {t}
                </a>,
            );
        last = hit.index + t.length;
    }
    if (last < text.length) out.push(text.slice(last));
    return out;
};

/** Lines: "> quote", "- item" / "• item", the rest as text with line breaks. */
const rich = (text: string) => {
    const out: Array<m.Children> = [];
    const lines = text.split("\n");
    for (let i = 0; i < lines.length; i++) {
        const l = lines[i]!;
        if (l.startsWith("> ")) out.push(<blockquote>{inline(l.slice(2))}</blockquote>);
        else if (/^[-•*] /.test(l)) {
            const items: Array<string> = [];
            while (i < lines.length && /^[-•*] /.test(lines[i]!)) items.push(lines[i++]!.slice(2));
            i--;
            out.push(
                <ul data-list>
                    {items.map((x) => (
                        <li>{inline(x)}</li>
                    ))}
                </ul>,
            );
        } else
            out.push(
                <span>{inline(l)}</span>,
                i < lines.length - 1 && !lines[i + 1]!.startsWith("> ") && !/^[-•*] /.test(lines[i + 1]!) ? (
                    <br />
                ) : null,
            );
    }
    return out;
};

/** Links into ValuePulse (recordings, files, data products, dashboards) show as names, with a card under the message. */
type Internal = {
    kind: "recording" | "file" | "product" | "board";
    id: string;
    href: string;
    label: string;
    icon: string;
};
const internal = (url: string): Internal | null => {
    let u: URL;
    try {
        u = new URL(url);
    } catch {
        return null;
    }
    if (u.origin != location.origin) return null;
    const rec = u.pathname == "/collab/recordings" && u.searchParams.get("r");
    if (rec)
        return {
            kind: "recording",
            id: rec,
            href: `/collab/recordings?r=${rec}`,
            label: $L.l3319,
            icon: "vp:i-[solar--videocamera-record-linear]",
        };
    let mm = /^\/workiq\/file\/([0-9a-f-]{36})/.exec(u.pathname);
    if (mm)
        return {
            kind: "file",
            id: mm[1]!,
            href: `/workiq/file/${mm[1]}`,
            label: $L.l3015,
            icon: "vp:i-[solar--document-text-linear]",
        };
    mm = /^\/products\/(\d+)/.exec(u.pathname);
    if (mm)
        return {
            kind: "product",
            id: mm[1]!,
            href: `/products/${mm[1]}`,
            label: $L.l2825,
            icon: "vp:i-[solar--database-linear]",
        };
    mm = /^\/bi\/([^/?#]+)/.exec(u.pathname);
    if (mm)
        return {
            kind: "board",
            id: mm[1]!,
            href: u.pathname,
            label: $L.l2460,
            icon: "vp:i-[solar--chart-square-linear]",
        };
    return null;
};
const unfurlCache = new Map<string, any>();
const fetchOnce = (key: string, f: () => Promise<any>) => {
    if (!unfurlCache.has(key)) {
        unfurlCache.set(key, null);
        f().then(
            (v) => (unfurlCache.set(key, v ?? { failed: true }), m.redraw()),
            () => (unfurlCache.set(key, { failed: true }), m.redraw()),
        );
    }
    return unfurlCache.get(key);
};
const unfurls = (text: string) => {
    const urls = [...new Set(text.match(/https?:\/\/[^\s<]+/g) ?? [])].map(internal).filter(Boolean) as Array<Internal>;
    if (!urls.length) return null;
    return (
        <div data-unfurls>
            {urls.slice(0, 3).map((x) => {
                if (x.kind == "product") return ProductCard(x.id, x.label);
                if (x.kind == "recording") {
                    const d = fetchOnce(`r${x.id}`, () => collabApi.recording(x.id));
                    const r = d?.recording;
                    return (
                        <a
                            data-unfurl
                            data-kind="recording"
                            key={`r${x.id}`}
                            href={x.href}
                            onclick={(e: MouseEvent) => (e.preventDefault(), m.route.set(x.href))}
                        >
                            <span data-thumb style={`--h:${hue(r?.title ?? x.id)}`}>
                                {r?.hasThumb ? (
                                    <img src={collabApi.thumbUrl(x.id)} alt="" loading="lazy" />
                                ) : (
                                    <b>{initials(r?.title ?? "▶")}</b>
                                )}
                                {r && <em>{duration(r.durationSeconds)}</em>}
                                <span data-play>
                                    <i class="vp:i-[solar--play-bold]" />
                                </span>
                            </span>
                            <span>
                                <b>{d?.failed ? $L.l3535 : (r?.title ?? $L.l2811)}</b>
                                {r && (
                                    <small>
                                        {d.owner} · {shortDate(r.startedAt)}
                                        {r.summary ? ` · ${r.summary.slice(0, 90)}…` : ""}
                                    </small>
                                )}
                            </span>
                        </a>
                    );
                }
                if (x.kind == "file") {
                    const f = fetchOnce(`f${x.id}`, () =>
                        $U.http.query<any>({ method: "GET", url: `/workiq/files/${x.id}`, background: true } as any),
                    );
                    return (
                        <a
                            data-unfurl
                            data-kind="file"
                            key={`f${x.id}`}
                            href={x.href}
                            onclick={(e: MouseEvent) => (e.preventDefault(), m.route.set(x.href))}
                        >
                            <i class="vp:i-[solar--document-text-bold-duotone]" />
                            <span>
                                <b>{f?.failed ? $L.l3536 : (f?.name ?? $L.l2811)}</b>
                                <small>WorkIQ{f?.kind ? ` · ${f.kind}` : ""}</small>
                            </span>
                        </a>
                    );
                }
                return (
                    <a
                        data-unfurl
                        data-kind="board"
                        key={`b${x.id}`}
                        href={x.href}
                        onclick={(e: MouseEvent) => (e.preventDefault(), m.route.set(x.href))}
                    >
                        <i class="vp:i-[solar--chart-square-bold-duotone]" />
                        <span>
                            <b>{$L.l3537}</b>
                            <small>{x.href}</small>
                        </span>
                    </a>
                );
            })}
        </div>
    );
};

const products = (text: string) =>
    [...text.matchAll(MENTION)].filter((x) => x[2] == "product").map((x) => [x[3]!, x[1]!] as const);
const plain = (text: string) => text.replace(MENTION, (_, name) => `@${name}`);

// ---- desktop notifications ----

const notify = (title: string, body: string, href: string, onOpen?: () => void) => {
    if (!("Notification" in window) || Notification.permission != "granted") return;
    const n = new Notification(title, { body: body.slice(0, 180), icon: "/favicon.ico", tag: href });
    // on the chat page already, a route change to the same page would not switch the conversation: open it directly
    n.onclick = () => (window.focus(), onOpen ? (onOpen(), m.redraw()) : m.route.set(href), n.close());
};

// ---- composer: text, @mentions, emoji, files ----

type Suggest = { kind: "user" | "product" | "all"; id: string; name: string; sub?: string; online?: boolean };

interface ComposerAttrs {
    channelId: string;
    parentId?: number;
    placeholder: string;
    people: Array<Collab.Person>;
    onSent: (msg: Collab.ChatMessage) => void;
    autofocus?: boolean;
}

const Composer: m.ClosureComponent<ComposerAttrs> = () => {
    const s = {
        draft: "",
        picked: new Map<string, string>(), // "@Name" → "@[Name](user:2)"
        files: [] as Array<File>,
        sending: false,
        suggest: [] as Array<Suggest>,
        active: 0,
        query: null as null | { start: number; text: string },
        emoji: false,
        dragging: false,
        draftApplied: false,
        reason: null as string | null,
    };
    let area: HTMLTextAreaElement | null = null,
        saveTimer: number | undefined,
        lastTyping = 0,
        productList: Array<Collab.Product> = [],
        attrs: ComposerAttrs;
    collabApi.products().then((p) => (productList = p));

    const grow = () => {
        if (!area) return;
        area.style.height = "auto";
        area.style.height = `${Math.min(area.scrollHeight, 220)}px`;
    };
    /** a draft kept on the server (another browser, or a scheduled message that could not be sent) fills the empty box once */
    const applyDraft = () => {
        if (s.draftApplied || attrs.parentId || !area || !follow.loaded) return;
        s.draftApplied = true;
        const d = follow.drafts.get(attrs.channelId);
        if (!d || s.draft) return;
        s.draft = d.body;
        s.reason = d.reason ?? null;
        area.value = d.body;
        grow();
    };
    const keepDraft = () => {
        if (attrs.parentId) return;
        clearTimeout(saveTimer);
        const body = s.draft;
        const channel = attrs.channelId;
        saveTimer = window.setTimeout(() => follow.saveDraft(channel, body), 500);
    };
    const findQuery = () => {
        if (!area) return null;
        const upto = s.draft.slice(0, area.selectionStart ?? s.draft.length);
        const hit = /(^|\s)@([^\s@]{0,30})$/.exec(upto);
        return hit ? { start: upto.length - hit[2]!.length - 1, text: hit[2]!.toLowerCase() } : null;
    };
    const refreshSuggest = () => {
        s.query = findQuery();
        if (!s.query) return (s.suggest = []);
        const t = s.query.text;
        const people: Array<Suggest> = attrs.people
            .filter((p) => p.id != myId() && (p.name + " " + p.email).toLowerCase().replace(/\s+/g, "").includes(t))
            .slice(0, 6)
            .map((p) => ({
                kind: "user",
                id: String(p.id),
                name: p.name,
                sub: p.mailbox ?? p.email,
                online: p.online,
            }));
        const all: Array<Suggest> = ["channel", "here"]
            .filter((x) => x.startsWith(t))
            .map((x) => ({ kind: "all", id: x, name: x, sub: x == "channel" ? $L.l3354 : $L.l3355 }));
        const prods: Array<Suggest> = t.length
            ? productList
                  .filter((p) => p.name.toLowerCase().replace(/\s+/g, "").includes(t))
                  .slice(0, 5)
                  .map((p) => ({ kind: "product", id: p.id, name: p.name, sub: p.kit == "360" ? $L.l3356 : $L.l3040 }))
            : [];
        s.suggest = [...people, ...all, ...prods];
        s.active = 0;
    };
    const choose = (x: Suggest) => {
        if (!s.query || !area) return;
        const display = `@${x.name}`;
        if (x.kind != "all") s.picked.set(display, `@[${x.name}](${x.kind}:${x.id})`);
        const end = area.selectionStart ?? s.draft.length;
        s.draft = s.draft.slice(0, s.query.start) + display + " " + s.draft.slice(end);
        const caret = s.query.start + display.length + 1;
        s.suggest = [];
        s.query = null;
        // write the text back now, not on the next frame: frames pause in background tabs and typing goes on
        area.value = s.draft;
        area.focus();
        area.setSelectionRange(caret, caret);
        grow();
    };
    /** "@Name" in the text → "@[Name](user:2)", longest names first */
    const encode = (text: string) =>
        [...s.picked.entries()]
            .sort((a, b) => b[0].length - a[0].length)
            .reduce((t, [d, tok]) => t.split(d).join(tok), text);
    const addFiles = (list: FileList | Array<File> | null) => {
        if (!list) return;
        for (const f of Array.from(list)) {
            if (f.size > 100 * 1048576) $U.toast.open({ type: "error", message: `${f.name}: ${$L.l3357}` });
            else if (s.files.length < 10) s.files.push(f);
        }
        m.redraw();
    };
    const send = async () => {
        const body = encode(s.draft.trim());
        if ((!body && !s.files.length) || s.sending) return;
        s.sending = true;
        try {
            const msg = s.files.length
                ? await collabApi.postFiles(attrs.channelId, s.files, body, attrs.parentId)
                : attrs.parentId
                  ? await collabApi.postReply(attrs.channelId, body, attrs.parentId)
                  : await collabApi.post(attrs.channelId, body);
            s.draft = "";
            s.reason = null;
            s.files = [];
            s.picked.clear();
            if (area) ((area.value = ""), grow());
            if (!attrs.parentId) (clearTimeout(saveTimer), follow.saveDraft(attrs.channelId, ""));
            attrs.onSent(msg);
        } catch (e: any) {
            if (e?.message) $U.toast.open({ type: "error", message: e.message });
        } finally {
            s.sending = false;
            m.redraw();
        }
    };
    /** wrap the selection in markdown (**, _, ~, `) or prefix the lines ("> ", "- ") */
    const wrap = (before: string, after = before, lines = false) => {
        if (!area) return;
        const a0 = area.selectionStart ?? s.draft.length,
            b0 = area.selectionEnd ?? a0;
        const sel = s.draft.slice(a0, b0);
        const text = lines
            ? (sel || "")
                  .split("\n")
                  .map((l) => before + l)
                  .join("\n") || before
            : before + (sel || "") + after;
        s.draft = s.draft.slice(0, a0) + text + s.draft.slice(b0);
        area.value = s.draft;
        area.focus();
        const caret = sel ? a0 + text.length : a0 + before.length;
        area.setSelectionRange(caret, caret);
        grow();
    };
    const recordVideo = () =>
        newRecording(async (r) => {
            // people in the conversation can watch it (company-visible), then it's posted with a preview card
            await collabApi.updateRecording(r.id, { visibility: "company" }).catch(() => {});
            const msg = await collabApi.post(
                attrs.channelId,
                `🎥 ${$L.l3538}: ${location.origin}/collab/recordings?r=${r.id}`,
            );
            attrs.onSent(msg);
        });
    const insertEmoji = (x: string) => {
        const at = area?.selectionStart ?? s.draft.length;
        s.draft = s.draft.slice(0, at) + x + s.draft.slice(at);
        s.emoji = false;
        if (area) {
            area.value = s.draft;
            area.focus();
            area.setSelectionRange(at + x.length, at + x.length);
        }
    };
    return {
        view: ({ attrs: a }) => {
            attrs = a;
            applyDraft();
            return (
                <footer
                    data-chat-compose
                    data-dragging={s.dragging}
                    ondragover={(e: DragEvent) => (e.preventDefault(), (s.dragging = true))}
                    ondragleave={() => (s.dragging = false)}
                    ondrop={(e: DragEvent) => (
                        e.preventDefault(),
                        (s.dragging = false),
                        addFiles(e.dataTransfer?.files ?? null)
                    )}
                >
                    {s.suggest.length > 0 && (
                        <ul data-suggest>
                            {s.suggest.map((x, i) => (
                                <li>
                                    <button
                                        type="button"
                                        data-active={i == s.active}
                                        onmousedown={(e: Event) => (e.preventDefault(), choose(x))}
                                        onmouseenter={() => (s.active = i)}
                                    >
                                        {x.kind == "user" ? (
                                            <span data-avatar data-small style={`--h:${hue(x.sub ?? x.name)}`}>
                                                {initials(x.name)}
                                            </span>
                                        ) : x.kind == "product" ? (
                                            <i class="vp:i-[solar--database-bold-duotone]" data-product />
                                        ) : (
                                            <i class="vp:i-[solar--bell-bing-bold-duotone]" />
                                        )}
                                        <b>{x.kind == "all" ? `@${x.name}` : x.name}</b>
                                        {x.kind == "user" && focus.badge(Number(x.id))}
                                        {x.online && <i data-online />}
                                        <small>{x.sub}</small>
                                    </button>
                                </li>
                            ))}
                        </ul>
                    )}
                    {s.files.length > 0 && (
                        <ul data-pending-files>
                            {s.files.map((f, i) => (
                                <li>
                                    <i
                                        class={
                                            f.type.startsWith("image/")
                                                ? "vp:i-[solar--gallery-linear]"
                                                : "vp:i-[solar--file-text-linear]"
                                        }
                                    />
                                    <span>{f.name}</span>
                                    <button type="button" aria-label={$L.l2838} onclick={() => s.files.splice(i, 1)}>
                                        <i class="vp:i-[solar--close-circle-linear]" />
                                    </button>
                                </li>
                            ))}
                        </ul>
                    )}
                    {s.reason && s.draft && (
                        <p role="status" data-draft-reason class="vp:px-3 vp:py-1 vp:text-sm vp:text-warning">
                            <i class="vp:i-[solar--danger-triangle-linear]" /> {s.reason}
                        </p>
                    )}
                    {voiceBar(`chat-${a.channelId}-${a.parentId ?? "main"}|`)}
                    <div data-format-bar>
                        {(
                            [
                                [$L.l2190, () => wrap("**"), <b>B</b>],
                                [$L.l2191, () => wrap("_"), <i>I</i>],
                                [$L.l2193, () => wrap("~"), <s>S</s>],
                                [$L.l3539, () => wrap("`"), <i class="vp:i-[solar--code-linear]" />],
                                [$L.l3540, () => wrap("> ", "", true), <i class="vp:i-[lucide--quote]" />],
                                [$L.l2206, () => wrap("- ", "", true), <i class="vp:i-[solar--list-linear]" />],
                            ] as Array<[string, () => void, m.Children]>
                        ).map(([title, f, icon]) => (
                            <button type="button" title={title} onmousedown={(e: Event) => (e.preventDefault(), f())}>
                                {icon}
                            </button>
                        ))}
                    </div>
                    <div data-compose-row>
                        <label data-attach title={$L.l3358}>
                            <i class="vp:i-[solar--paperclip-linear]" />
                            <input
                                type="file"
                                multiple
                                onchange={(e: Event) => {
                                    const el = e.target as HTMLInputElement;
                                    addFiles(el.files);
                                    el.value = "";
                                }}
                            />
                        </label>
                        <textarea
                            rows={1}
                            placeholder={a.placeholder}
                            oncreate={({ dom }) => {
                                area = dom as HTMLTextAreaElement;
                                if (a.autofocus) area.focus();
                                applyDraft();
                            }}
                            oninput={(e: Event) => {
                                s.draft = (e.target as HTMLTextAreaElement).value;
                                s.draftApplied = true;
                                grow();
                                keepDraft();
                                refreshSuggest();
                                if (Date.now() - lastTyping > 2500) {
                                    lastTyping = Date.now();
                                    collabLive.typing(a.channelId, a.parentId);
                                }
                            }}
                            onclick={refreshSuggest}
                            onblur={() => setTimeout(() => ((s.suggest = []), m.redraw()), 150)}
                            onpaste={(e: ClipboardEvent) => {
                                const files = [...(e.clipboardData?.files ?? [])];
                                if (files.length) (e.preventDefault(), addFiles(files));
                            }}
                            onkeydown={(e: KeyboardEvent) => {
                                if (s.suggest.length) {
                                    if (e.key == "ArrowDown")
                                        return (e.preventDefault(), (s.active = (s.active + 1) % s.suggest.length));
                                    if (e.key == "ArrowUp")
                                        return (
                                            e.preventDefault(),
                                            (s.active = (s.active + s.suggest.length - 1) % s.suggest.length)
                                        );
                                    if (e.key == "Enter" || e.key == "Tab")
                                        return (e.preventDefault(), choose(s.suggest[s.active]!));
                                    if (e.key == "Escape") return (e.preventDefault(), (s.suggest = []));
                                }
                                if (e.key == "Enter" && !e.shiftKey && !e.isComposing) (e.preventDefault(), send());
                            }}
                        />
                        <button
                            type="button"
                            data-plain
                            title={$L.l3541}
                            onmousedown={(e: Event) => (e.preventDefault(), wrap(" @", ""), refreshSuggest())}
                        >
                            <i class="vp:i-[solar--mention-circle-linear]" />
                        </button>
                        {mic(`chat-${a.channelId}-${a.parentId ?? "main"}|`, (text) => {
                            s.draft = insertText(area, s.draft, text);
                            grow();
                        })}
                        <button type="button" data-plain data-record title={$L.l3542} onclick={recordVideo}>
                            <i class="vp:i-[solar--videocamera-record-linear]" />
                        </button>
                        <div data-emoji-wrap>
                            <button type="button" data-plain title={$L.l3359} onclick={() => (s.emoji = !s.emoji)}>
                                <i class="vp:i-[solar--smile-circle-linear]" />
                            </button>
                            {s.emoji && (
                                <div data-emoji-picker>
                                    {EMOJI.map((x) => (
                                        <button
                                            type="button"
                                            onmousedown={(e: Event) => (e.preventDefault(), insertEmoji(x))}
                                        >
                                            {x}
                                        </button>
                                    ))}
                                </div>
                            )}
                        </div>
                        {!a.parentId &&
                            m(SendLater, {
                                channelId: a.channelId,
                                disabled: !s.draft.trim() || s.sending,
                                getBody: () => encode(s.draft.trim()),
                                onScheduled: () => {
                                    s.draft = "";
                                    s.reason = null;
                                    s.picked.clear();
                                    if (area) ((area.value = ""), grow());
                                    clearTimeout(saveTimer);
                                    follow.saveDraft(a.channelId, "");
                                },
                            })}
                        <button
                            type="button"
                            data-primary
                            aria-label={$L.l1817}
                            disabled={(!s.draft.trim() && !s.files.length) || s.sending}
                            onclick={send}
                        >
                            <i class="vp:i-[solar--plain-2-bold]" />
                        </button>
                    </div>
                </footer>
            );
        },
    };
};

// ---- dialogs: new channel, new direct message ----

interface PickAttrs extends VPTypeApp.DialogAttributes {
    mode: "channel" | "dm";
    people: Array<Collab.Person>;
    done: (id: string | null) => void;
}

const NewConversation: m.ClosureComponent<PickAttrs> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "small";
    const f = { name: "", topic: "", priv: false, filter: "", picked: new Set<number>() };
    let answered = false,
        busy = false,
        agents: Array<Collab.Agent> = [];
    // AI agents are only offered for a new message, never added to channels
    if (attrs.mode == "dm")
        collabApi
            .agents()
            .then((a) => ((agents = a), m.redraw()))
            .catch(() => {});
    const messagePerson = async (id: number) => {
        try {
            finish((await collabApi.direct([id])).id);
        } catch {
            m.redraw();
        }
    };
    const finish = (id: string | null) => {
        if (answered) return;
        answered = true;
        attrs.done(id);
        $U.dialog.close(attrs);
    };
    const ok = async () => {
        busy = true;
        try {
            const out =
                attrs.mode == "channel"
                    ? await collabApi.newChannel({
                          name: f.name,
                          topic: f.topic || null,
                          private: f.priv,
                          members: [...f.picked],
                      })
                    : await collabApi.direct([...f.picked]);
            finish(out.id);
        } catch {
            busy = false;
            m.redraw();
        }
    };
    return {
        onremove: () => answered || ((answered = true), attrs.done(null)),
        view: () => {
            const others = attrs.people.filter(
                (p) => p.id != myId() && (p.name + p.email).toLowerCase().includes(f.filter.toLowerCase()),
            );
            const valid = attrs.mode == "channel" ? f.name.trim().length > 0 : f.picked.size > 0;
            const bots = agents.filter((a) => a.name.toLowerCase().includes(f.filter.toLowerCase()));
            return (
                <article data-collab-new role="dialog" aria-modal="true" aria-labelledby="collab-new-conv-title">
                    <h3 id="collab-new-conv-title">{attrs.mode == "channel" ? $L.l3297 : $L.l3261}</h3>
                    {attrs.mode == "channel" && (
                        <>
                            <label>
                                <span>{$L.l1964}</span>
                                <input
                                    type="text"
                                    value={f.name}
                                    placeholder={$L.l3298}
                                    oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                                    oninput={(e: Event) => (f.name = (e.target as HTMLInputElement).value)}
                                />
                            </label>
                            <label>
                                <span>{$L.l3299}</span>
                                <input
                                    type="text"
                                    value={f.topic}
                                    oninput={(e: Event) => (f.topic = (e.target as HTMLInputElement).value)}
                                />
                            </label>
                            <label data-check>
                                <input
                                    type="checkbox"
                                    checked={f.priv}
                                    onchange={(e: Event) => (f.priv = (e.target as HTMLInputElement).checked)}
                                />
                                {$L.l3300}
                            </label>
                        </>
                    )}
                    <label>
                        <span>{attrs.mode == "channel" ? $L.l3301 : $L.l1230}</span>
                        <input
                            type="search"
                            placeholder={$L.l3302}
                            value={f.filter}
                            oncreate={({ dom }) => attrs.mode == "dm" && (dom as HTMLInputElement).focus()}
                            oninput={(e: Event) => (f.filter = (e.target as HTMLInputElement).value)}
                        />
                    </label>
                    <ul data-people-pick>
                        {others.map((p) => (
                            <li>
                                <label>
                                    <input
                                        type="checkbox"
                                        checked={f.picked.has(p.id)}
                                        onchange={(e: Event) =>
                                            (e.target as HTMLInputElement).checked
                                                ? f.picked.add(p.id)
                                                : f.picked.delete(p.id)
                                        }
                                    />
                                    <span data-avatar style={`--h:${hue(p.email)}`} data-presence={!!p.online}>
                                        {initials(p.name)}
                                    </span>
                                    <span>
                                        {p.name}
                                        <small>{p.mailbox ?? p.email}</small>
                                    </span>
                                </label>
                            </li>
                        ))}
                        {bots.map((a) => (
                            <li data-agent-pick={a.id}>
                                <label>
                                    <input
                                        type="checkbox"
                                        checked={f.picked.has(a.id)}
                                        onchange={(e: Event) =>
                                            (e.target as HTMLInputElement).checked
                                                ? f.picked.add(a.id)
                                                : f.picked.delete(a.id)
                                        }
                                    />
                                    <span data-avatar style={`--h:${hue(a.name)}`}>
                                        {initials(a.name)}
                                    </span>
                                    <span>
                                        {a.name}
                                        <small data-agent-label>{$L.l6855}</small>
                                    </span>
                                </label>
                                {(f.filter || f.picked.has(a.id)) && (
                                    <div data-agent-card>
                                        <dl>
                                            <dt>{$L.l6805}</dt>
                                            <dd>{a.team}</dd>
                                            <dt>{$L.l6807}</dt>
                                            <dd>{a.responsibilities || $L.l6823}</dd>
                                            <dt>{$L.l6806}</dt>
                                            <dd>{a.responsible?.name ?? $L.l6829}</dd>
                                        </dl>
                                        {a.responsible && a.responsible.id != myId() && (
                                            <button type="button" onclick={() => messagePerson(a.responsible!.id)}>
                                                {$L.l6856.replace("%name%", a.responsible.name)}
                                            </button>
                                        )}
                                    </div>
                                )}
                            </li>
                        ))}
                        {others.length == 0 && bots.length == 0 && <li data-none>{$L.l3303}</li>}
                    </ul>
                    <div data-ask-actions>
                        <button type="button" onclick={() => finish(null)}>
                            {$L.l2733}
                        </button>
                        <button type="button" data-primary disabled={!valid || busy} onclick={ok}>
                            {attrs.mode == "channel" ? $L.l2431 : $L.l3073}
                        </button>
                    </div>
                </article>
            );
        },
    };
};

// ---- the app ----

type Convo = Awaited<ReturnType<typeof collabApi.chat>> & { lastReadAt?: string | null };

export const CollabChat: m.ClosureComponent = () => {
    const s = {
        channels: null as Array<Collab.Channel> | null,
        people: [] as Array<Collab.Person>,
        current: (m.route.param("c") as string) || "",
        sideOpen: false, // phones: the channel list slides over the conversation
        recap: null as
            | null
            | "loading"
            | {
                  summary: string;
                  points?: Array<string>;
                  forYou?: Array<string>;
                  decisions?: Array<string>;
                  count: number;
                  fresh: number;
              },
        convo: null as null | Convo,
        thread: null as null | { parent: Collab.ChatMessage; replies: Array<Collab.ChatMessage>; channelId: string },
        threadId: Number(m.route.param("t")) || 0,
        focus: Number(m.route.param("m")) || 0,
        editing: 0,
        editText: "",
        reacting: 0,
        search: "",
        results: null as null | Awaited<ReturnType<typeof collabApi.searchChat>>,
        typing: new Map<string, Map<number, { name: string; until: number }>>(), // "channel|parent" → people
        notifyAsk: "Notification" in window && Notification.permission == "default",
        tab: "messages" as "messages" | "files" | "pins",
        files: null as null | Awaited<ReturnType<typeof collabApi.channelFiles>>,
        pins: null as null | Array<Collab.ChatMessage>,
        panel: ((m.route.param("v") as string) || "chat") as
            "chat" | "threads" | "activity" | "later" | "scheduled" | "unreads",
        threadList: null as null | Awaited<ReturnType<typeof collabApi.threads>>,
        activity: null as null | Awaited<ReturnType<typeof collabApi.activity>>,
        activitySeen: (() => {
            try {
                return Number(localStorage.getItem("vp.collab.activitySeen") ?? 0);
            } catch {
                return 0;
            }
        })(),
        unreadsOnly: false,
        newBelow: 0,
    };
    let starsCollapsed = false;
    let scroller: HTMLElement | null = null;
    const toBottom = () => requestAnimationFrame(() => scroller && (scroller.scrollTop = scroller.scrollHeight));
    const online = (id: number) => s.people.find((p) => p.id == id)?.online ?? false;

    const loadChannels = async () => {
        try {
            s.channels = await collabApi.channels();
            // a link to a conversation (?c=…, e.g. a meeting's chat) opens it; otherwise #general
            if (s.current && !s.convo && s.panel == "chat") {
                const t = Number(m.route.param("t") || 0);
                open(s.current, !!t).then(() => void (t && openThread(t)));
            } else if (!s.current && s.channels.length && s.panel == "chat")
                open(s.channels.find((c) => c.name == "general")?.id ?? s.channels[0]!.id);
        } catch {
            s.channels = [];
        }
        m.redraw();
    };
    const setUrl = () => {
        const q = new URLSearchParams({ c: s.current });
        if (s.threadId) q.set("t", String(s.threadId));
        history.replaceState(null, "", `/collab/chat?${q}`);
    };
    const openThread = async (id: number) => {
        s.threadId = id;
        s.thread = null;
        setUrl();
        try {
            s.thread = await collabApi.thread(id);
        } catch {
            s.threadId = 0;
        }
        m.redraw();
    };
    const open = async (id: string, keepThread = false) => {
        s.current = id;
        s.sideOpen = false;
        s.recap = null;
        s.convo = null;
        s.editing = 0;
        s.results = null;
        s.panel = "chat";
        s.tab = "messages";
        s.files = s.pins = null;
        s.newBelow = 0;
        if (!keepThread) ((s.thread = null), (s.threadId = 0));
        setUrl();
        void follow.refresh(); // drafts, saved marks and anything that came due (never holds up the conversation)
        try {
            s.convo = (await collabApi.chat(id)) as Convo;
            if (s.focus) {
                const f = s.focus;
                requestAnimationFrame(() =>
                    document.querySelector(`[data-msg-id="${f}"]`)?.scrollIntoView({ block: "center" }),
                );
                setTimeout(() => ((s.focus = 0), m.redraw()), 3000);
            } else toBottom();
            collabApi.read(id);
            const c = s.channels?.find((x) => x.id == id);
            if (c) ((c.unread = 0), (c.mentions = 0), (c.member = true));
            if (s.threadId) openThread(s.threadId);
        } catch {
            s.current = "";
        }
        m.redraw();
    };
    const older = async () => {
        if (!s.convo?.items.length) return;
        const h = scroller?.scrollHeight ?? 0;
        const out = await collabApi.chat(s.current, s.convo.items[0]!.id);
        s.convo.items = [...out.items, ...s.convo.items];
        s.convo.more = out.more;
        m.redraw.sync();
        if (scroller) scroller.scrollTop = scroller.scrollHeight - h;
    };
    const replace = (msg: Collab.ChatMessage) => {
        const swap = (list?: Array<Collab.ChatMessage>) => list?.forEach((x, i) => x.id == msg.id && (list[i] = msg));
        swap(s.convo?.items);
        swap(s.thread?.replies);
        if (s.thread?.parent.id == msg.id) s.thread.parent = msg;
    };
    const react = async (msg: Collab.ChatMessage, emoji: string) => {
        s.reacting = 0;
        replace(await collabApi.react(msg.id, emoji));
    };
    const saveEdit = async (msg: Collab.ChatMessage) => {
        try {
            replace(await collabApi.editMessage(msg.id, s.editText));
            s.editing = 0;
        } catch (e: any) {
            if (e?.message) $U.toast.open({ type: "error", message: e.message }); // the edit box stays open with the text
        }
    };
    const remove = async (msg: Collab.ChatMessage) => {
        if (!confirm($L.l3304)) return;
        await collabApi.deleteMessage(msg.id);
        if (s.convo) s.convo.items = s.convo.items.filter((x) => x.id != msg.id);
        if (s.thread) {
            if (s.thread.parent.id == msg.id) ((s.thread = null), (s.threadId = 0));
            else s.thread.replies = s.thread.replies.filter((x) => x.id != msg.id);
        }
    };
    const start = (mode: "channel" | "dm") =>
        new Promise<string | null>((done) =>
            $U.dialog.open(NewConversation, { mode, people: s.people, done } as PickAttrs),
        ).then(async (id) => {
            if (id) (await loadChannels(), open(id));
        });
    const runSearch = async () => {
        if (s.search.trim().length < 2) return void (s.results = null);
        s.results = await collabApi.searchChat(s.search.trim()).catch(() => []);
        m.redraw();
    };
    const goto = (r: { message: Collab.ChatMessage; channelId: string }) => {
        s.focus = r.message.parentId ?? r.message.id;
        s.threadId = r.message.parentId ?? 0;
        open(r.channelId, !!r.message.parentId);
    };

    // live: messages, typing, presence
    const offs = [
        collabLive.on((e) => {
            const msg = e.message;
            if (e.parent) replace(e.parent);
            if (e.changed) {
                if (msg.deleted) {
                    if (s.convo) s.convo.items = s.convo.items.filter((x) => x.id != msg.id);
                    if (s.thread) s.thread.replies = s.thread.replies.filter((x) => x.id != msg.id);
                } else replace(msg);
                return;
            }
            // the typer sent it: stop showing "…is typing"
            s.typing.get(`${e.channelId}|${msg.parentId ?? ""}`)?.delete(msg.userId);
            const here = e.channelId == s.current;
            if (msg.parentId) {
                if (s.thread?.parent.id == msg.parentId && !s.thread.replies.some((x) => x.id == msg.id))
                    s.thread.replies.push(msg);
            } else if (here && s.convo && !s.convo.items.some((x) => x.id == msg.id)) {
                const near = scroller ? scroller.scrollHeight - scroller.scrollTop - scroller.clientHeight < 140 : true;
                s.convo.items.push(msg);
                if (near) toBottom();
                else if (msg.userId != myId()) s.newBelow++;
            }
            if (here && !document.hidden) collabApi.read(s.current);
            const c = s.channels?.find((x) => x.id == e.channelId);
            if (!c) return void loadChannels();
            if (msg.userId == myId()) return;
            if (!here && !msg.parentId) c.unread++;
            if (!here && (mentionsMe(msg) || c.kind == "dm")) c.mentions++;
            c.lastMessageAt = msg.createdAt;
            // Do not disturb, Muted and Mentions only decide here (one rule, the server's too); a mention stays marked above either way
            if (
                (mentionsMe(msg) || c.kind == "dm") &&
                !msg.links?.some((l) => l.kind == "huddle") && // a huddle has its own notification below
                (document.hidden || !here) &&
                !focus.silent(
                    e.channelId,
                    mentionsMe(msg) || (c.kind == "dm" && focus.level(e.channelId) == "mentions"),
                )
            )
                notify(
                    c.kind == "dm" ? msg.author : `${msg.author} in #${c.name}`,
                    plain(msg.body) || $L.l3360,
                    `/collab/chat?c=${e.channelId}`,
                    () => void open(e.channelId),
                );
        }),
        collabLive.listen(
            "collabTyping",
            (e: { channelId: string; parentId?: number | null; userId: number; name: string }) => {
                const k = `${e.channelId}|${e.parentId ?? ""}`;
                if (!s.typing.has(k)) s.typing.set(k, new Map());
                s.typing.get(k)!.set(e.userId, { name: e.name, until: Date.now() + 5000 });
                setTimeout(() => m.redraw(), 5100);
            },
        ),
        // a reminder came due (or a scheduled message was sent or kept as a draft): refresh the lists and say so
        collabLive.listen("collabFollowUp", () => {
            $U.toast.open({ type: "info", message: tx("A reminder is due. Open Later to see it.") } as any);
            follow.refresh();
        }),
        // a huddle started in a direct message: the browser notification follows the conversation's mute and Do not disturb
        collabLive.listen(
            "collabHuddle",
            (e: { channelId: string; notify: boolean; huddle: { startedBy: number; startedByName?: string | null } }) => {
                if (!e.notify || e.huddle.startedBy == myId()) return;
                const c = s.channels?.find((x) => x.id == e.channelId);
                if (!c || c.kind != "dm" || focus.silent(e.channelId, false)) return;
                notify(
                    `${e.huddle.startedByName ?? tx("Someone")} ${tx("started a huddle")}`,
                    tx("Join the huddle from the conversation"),
                    `/collab/chat?c=${e.channelId}`,
                    () => void open(e.channelId),
                );
            },
        ),
        // someone's status or Do not disturb changed (maybe this person's own, in another browser)
        collabLive.listen("collabStatus", () => void focus.refresh()),
        collabLive.listen("collabPresence", (e: { userId: number; online: boolean }) => {
            const p = s.people.find((x) => x.id == e.userId);
            if (p) p.online = e.online;
            s.convo?.members.forEach((x: any) => x.id == e.userId && (x.online = e.online));
        }),
    ];

    const typingLine = (channelId: string, parentId?: number) => {
        const now = Date.now();
        const who = [...(s.typing.get(`${channelId}|${parentId ?? ""}`)?.values() ?? [])]
            .filter((x) => x.until > now)
            .map((x) => x.name.split(" ")[0]);
        return (
            <div data-typing>
                {who.length > 0 && (
                    <>
                        <span data-dots>
                            <i />
                            <i />
                            <i />
                        </span>
                        {who.length == 1 ? `${who[0]} ${$L.l3361}` : `${who.join(", ")} ${$L.l3362}`}
                    </>
                )}
            </div>
        );
    };

    const linkChip = (msg: Collab.ChatMessage, l: Collab.Link) => {
        if (l.kind == "clip") return m(ClipCard, { key: `clip${l.id}`, id: l.id });
        if (l.kind == "huddle") {
            const ch = s.channels?.find((x) => x.id == s.current);
            return m(HuddleCard, {
                key: `huddle${l.id}`,
                id: l.id,
                channelId: s.current,
                title: ch ? (ch.kind == "channel" ? `#${ch.name}` : ch.name) : "",
            });
        }
        if (l.kind == "upload")
            return isImage(l) ? (
                <a
                    data-chat-image
                    href={collabApi.fileUrl(msg.id, l.id)}
                    target="_blank"
                    rel="noopener"
                    title={l.title}
                >
                    <img src={collabApi.fileUrl(msg.id, l.id)} alt={l.title} loading="lazy" />
                </a>
            ) : (
                <a data-chat-file href={collabApi.fileUrl(msg.id, l.id, true)} download={l.title}>
                    <i class="vp:i-[solar--file-download-bold-duotone]" />
                    <span>
                        <b>{l.title}</b>
                        <small>{size(l.size)}</small>
                    </span>
                </a>
            );
        const href =
            l.kind == "recording"
                ? `/collab/recordings?r=${l.id}`
                : l.kind == "wiki_page"
                  ? `/workiq/wiki/page/${l.id}`
                  : `/workiq/file/${l.id}`;
        return (
            <a data-chat-link href={href} onclick={(e: Event) => (e.preventDefault(), m.route.set(href))}>
                <i
                    role="img"
                    aria-label={l.kind == "recording" ? "Recording" : l.kind == "wiki_page" ? "Wiki page" : "File"}
                    title={l.kind == "recording" ? "Recording" : l.kind == "wiki_page" ? "Wiki page" : "File"}
                    class={
                        l.kind == "recording"
                            ? "vp:i-[solar--videocamera-record-bold-duotone]"
                            : l.kind == "wiki_page"
                              ? "vp:i-[solar--notebook-bold-duotone]"
                              : "vp:i-[solar--document-text-bold-duotone]"
                    }
                />
                {l.title}
            </a>
        );
    };

    const message = (msg: Collab.ChatMessage, grouped: boolean, inThread: boolean) => {
        const at = new Date(msg.createdAt);
        const mine = msg.userId == myId();
        const prods = products(msg.body);
        return (
            <li
                key={msg.id}
                data-msg
                data-msg-id={msg.id}
                data-grouped={grouped}
                data-system={msg.userId == 0}
                data-focus={s.focus == msg.id}
                data-mentions-me={mentionsMe(msg)}
            >
                {grouped ? (
                    <time data-side>{clock(at)}</time>
                ) : msg.userId == 0 ? (
                    <span data-avatar data-bot>
                        <i class="vp:i-[solar--users-group-two-rounded-bold]" />
                    </span>
                ) : (
                    <button
                        type="button"
                        data-profile-trigger
                        aria-label={msg.author}
                        onclick={(e: Event) => openProfile(msg.userId, e.currentTarget as Element)}
                    >
                        <span data-avatar style={`--h:${hue(msg.author)}`} data-presence={online(msg.userId)}>
                            {face(msg.author, msg.image)}
                        </span>
                    </button>
                )}
                <div>
                    {follow.isSaved(msg.id) && (
                        <small data-saved-mark>
                            <i class="vp:i-[solar--bookmark-bold]" /> {tx("Saved for later")}
                        </small>
                    )}
                    {msg.pinned && (
                        <small data-pinned>
                            <i class="vp:i-[solar--pin-bold]" /> {$L.l2890}
                        </small>
                    )}
                    {!grouped && (
                        <div data-msg-head>
                            <button
                                type="button"
                                data-profile-trigger
                                onclick={(e: Event) => openProfile(msg.userId, e.currentTarget as Element)}
                            >
                                <b>{msg.author}</b>
                            </button>
                            {focus.badge(msg.userId)}
                            <time title={at.toLocaleString()}>{clock(at)}</time>
                        </div>
                    )}
                    {s.editing == msg.id ? (
                        <div data-msg-edit>
                            <textarea
                                value={s.editText}
                                oncreate={({ dom }) => (dom as HTMLTextAreaElement).focus()}
                                oninput={(e: Event) => (s.editText = (e.target as HTMLTextAreaElement).value)}
                                onkeydown={(e: KeyboardEvent) => {
                                    if (e.key == "Enter" && !e.shiftKey) (e.preventDefault(), saveEdit(msg));
                                    if (e.key == "Escape") s.editing = 0;
                                }}
                            />
                            <small>{$L.l3305}</small>
                        </div>
                    ) : (
                        msg.body &&
                        (msg.body.trim() == "/orgchart" ? (
                            m(OrgChatCard)
                        ) : (
                            <p>
                                {rich(msg.body)}
                                {msg.editedAt && <small data-edited>{$L.l3306}</small>}
                            </p>
                        ))
                    )}
                    {prods.length > 0 && (
                        <div data-product-cards>{prods.map(([id, name]) => ProductCard(id, name))}</div>
                    )}
                    {/* only a mention or one's own message (a direct message) can have woken an agent */}
                    {(mine || msg.body.includes("(user:")) && m(AgentReceipts, { kind: "chat", refId: String(msg.id) })}
                    {unfurls(msg.body)}
                    {msg.userId != 0 && m(MessageWork, { channelId: s.current, msg })}
                    {msg.links && msg.links.length > 0 && (
                        <div data-msg-links>{msg.links.map((l) => linkChip(msg, l))}</div>
                    )}
                    {msg.reactions.length > 0 && (
                        <div data-reactions>
                            {msg.reactions.map((r) => (
                                <button
                                    type="button"
                                    data-mine={r.mine}
                                    title={r.names.join(", ")}
                                    onclick={() => react(msg, r.emoji)}
                                >
                                    {r.emoji} <b>{r.count}</b>
                                </button>
                            ))}
                            <button
                                type="button"
                                data-add
                                title={$L.l3363}
                                onclick={() => (s.reacting = s.reacting == msg.id ? 0 : msg.id)}
                            >
                                <i class="vp:i-[solar--smile-circle-linear]" />
                            </button>
                        </div>
                    )}
                    {!inThread && msg.replyCount > 0 && (
                        <button type="button" data-thread-link onclick={() => openThread(msg.id)}>
                            <span data-repliers>
                                {(msg.replyUsers ?? []).slice(0, 3).map((n) => (
                                    <span data-avatar data-small style={`--h:${hue(n)}`}>
                                        {initials(n)}
                                    </span>
                                ))}
                            </span>
                            <b>
                                {msg.replyCount} {msg.replyCount == 1 ? $L.l3364 : $L.l3365}
                            </b>
                            {msg.lastReplyAt && <small>{`${$L.l3366} ${clock(new Date(msg.lastReplyAt))}`}</small>}
                        </button>
                    )}
                    {s.reacting == msg.id && (
                        <div data-react-picker>
                            {EMOJI.map((x) => (
                                <button type="button" onclick={() => react(msg, x)}>
                                    {x}
                                </button>
                            ))}
                        </div>
                    )}
                </div>
                {s.editing != msg.id && (
                    <div data-msg-tools role="toolbar" aria-label={tx("Message tools")}>
                        <button
                            type="button"
                            title={msg.pinned ? $L.l2891 : $L.l3543}
                            data-on={msg.pinned}
                            onclick={async () => {
                                replace(await collabApi.pin(msg.id));
                                s.pins = null;
                            }}
                        >
                            <i class="vp:i-[solar--pin-linear]" />
                        </button>
                        <button
                            type="button"
                            title={$L.l3544}
                            onclick={() =>
                                navigator.clipboard
                                    .writeText(
                                        `${location.origin}/collab/chat?c=${s.current}&m=${msg.parentId ?? msg.id}${msg.parentId ? `&t=${msg.parentId}` : ""}`,
                                    )
                                    .then(() => $U.toast.open({ type: "success", message: $L.l2001 }))
                            }
                        >
                            <i class="vp:i-[solar--link-linear]" />
                        </button>
                        {QUICK.slice(0, 3).map((x) => (
                            <button type="button" title={`${$L.l3367} ${x}`} onclick={() => react(msg, x)}>
                                {x}
                            </button>
                        ))}
                        <button
                            type="button"
                            title={$L.l3368}
                            onclick={() => (s.reacting = s.reacting == msg.id ? 0 : msg.id)}
                        >
                            <i class="vp:i-[solar--smile-circle-linear]" />
                        </button>
                        {!inThread && (
                            <button type="button" title={$L.l3369} onclick={() => openThread(msg.id)}>
                                <i class="vp:i-[solar--chat-round-line-linear]" />
                            </button>
                        )}
                        {mine && (
                            <>
                                <button
                                    type="button"
                                    title={$L.l2227}
                                    onclick={() => ((s.editing = msg.id), (s.editText = msg.body))}
                                >
                                    <i class="vp:i-[solar--pen-linear]" />
                                </button>
                                <button type="button" title={$L.l2810} onclick={() => remove(msg)}>
                                    <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                                </button>
                            </>
                        )}
                        {msg.userId != 0 &&
                            m(MoreActions, {
                                msg,
                                channelId: s.current,
                                onUnread: (r: { channelId: string; unread: number; lastReadAt: string }) => {
                                    const c = s.channels?.find((x) => x.id == r.channelId);
                                    if (c) c.unread = r.unread;
                                    if (s.convo && s.convo.channel.id == r.channelId) s.convo.lastReadAt = r.lastReadAt;
                                    m.redraw();
                                },
                            })}
                    </div>
                )}
            </li>
        );
    };

    const messages = () => {
        const items = s.convo!.items;
        const rows: Array<m.Vnode> = [];
        const lastRead = s.convo!.lastReadAt ? new Date(s.convo!.lastReadAt).getTime() : 0;
        let lastDay = "",
            lastAuthor = -1,
            lastAt = 0,
            dividerShown = false;
        for (const msg of items) {
            const at = new Date(msg.createdAt);
            const day = dayKey(at);
            if (day != lastDay) {
                rows.push(
                    <li data-day key={`d${day}`}>
                        <span>
                            {day == dayKey(new Date())
                                ? $L.l1983
                                : at.toLocaleDateString([], { weekday: "long", month: "long", day: "numeric" })}
                        </span>
                    </li>,
                );
                lastDay = day;
                lastAuthor = -1;
            }
            if (!dividerShown && lastRead && +at > lastRead && msg.userId != myId()) {
                rows.push(
                    <li data-new-divider key="new">
                        <span>{$L.l2077}</span>
                    </li>,
                );
                dividerShown = true;
                lastAuthor = -1;
            }
            const grouped = msg.userId == lastAuthor && +at - lastAt < 5 * 60000;
            lastAuthor = msg.replyCount ? -1 : msg.userId;
            lastAt = +at;
            rows.push(message(msg, grouped, false));
        }
        return rows;
    };

    const threadPanel = () => {
        const t = s.thread;
        return (
            <aside data-thread>
                <header>
                    <h3>{$L.l3370}</h3>
                    <button
                        type="button"
                        data-plain
                        aria-label={$L.l2918}
                        onclick={() => ((s.thread = null), (s.threadId = 0), setUrl())}
                    >
                        <i class="vp:i-[solar--close-circle-linear]" />
                    </button>
                </header>
                {!t ? (
                    <p data-collab-empty>{$L.l2811}</p>
                ) : (
                    <>
                        <ul data-chat-messages>
                            {[
                                message(t.parent, false, true),
                                <li data-replies-count key="count">
                                    <span>
                                        {t.replies.length} {t.replies.length == 1 ? $L.l3364 : $L.l3365}
                                    </span>
                                </li>,
                                ...t.replies.map((r, i) =>
                                    message(r, i > 0 && t.replies[i - 1]!.userId == r.userId, true),
                                ),
                            ]}
                        </ul>
                        {typingLine(t.channelId, t.parent.id)}
                        {[
                            m(Composer, {
                                key: `t${t.parent.id}`,
                                channelId: t.channelId,
                                parentId: t.parent.id,
                                placeholder: $L.l3371,
                                people: s.people,
                                autofocus: true,
                                onSent: (msg: Collab.ChatMessage) => {
                                    if (s.thread && !s.thread.replies.some((x) => x.id == msg.id))
                                        s.thread.replies.push(msg);
                                },
                            }),
                        ]}
                    </>
                )}
            </aside>
        );
    };

    const searchResults = () => (
        <main data-chat-main>
            <header>
                <div>
                    <h3>
                        <i class="vp:i-[solar--magnifer-linear]" /> {$L.l3372} “{s.search}”
                    </h3>
                    <small>{s.results!.length ? `${s.results!.length} ${$L.l3373}` : $L.l3275}</small>
                </div>
                <button type="button" onclick={() => ((s.results = null), (s.search = ""))}>
                    {$L.l2918}
                </button>
            </header>
            <ul data-search-results>
                {s.results!.map((r) => (
                    <li>
                        <button type="button" onclick={() => goto(r)}>
                            <span data-avatar style={`--h:${hue(r.message.author)}`}>
                                {initials(r.message.author)}
                            </span>
                            <div>
                                <div data-msg-head>
                                    <b>{r.message.author}</b>
                                    <small>
                                        {r.channelKind == "channel" ? `#${r.channelName}` : r.channelName}
                                        {r.message.parentId ? ` · ${$L.l3374}` : ""} ·{" "}
                                        {new Date(r.message.createdAt).toLocaleDateString([], {
                                            month: "short",
                                            day: "numeric",
                                        })}
                                    </small>
                                </div>
                                <p>{rich(r.message.body)}</p>
                            </div>
                        </button>
                    </li>
                ))}
            </ul>
        </main>
    );

    // what the sidebar marks for a conversation: a muted or mentions-only one shows only mentions
    const marks = (c: Collab.Channel) => {
        const l = focus.level(c.id);
        return { unread: l == "all" ? c.unread : 0, mentions: c.mentions, level: l };
    };
    const placed = (c: Collab.Channel) => focus.isStarred(c.id) || !!focus.sectionOf(c.id);
    const side = (
        title: string,
        kind: Collab.Channel["kind"],
        add?: () => void,
        group?: { pick: (c: Collab.Channel) => boolean; section?: Section; key: string },
    ) => {
        const items = (s.channels ?? []).filter(
            (c) =>
                (group ? group.pick(c) : c.kind == kind && !placed(c)) &&
                (!s.unreadsOnly || c.unread > 0 || c.mentions > 0 || c.id == s.current),
        );
        if (group ? items.length == 0 && !group.section : kind == "meeting" && !items.length) return null;
        const collapsed = group ? (group.section ? group.section.collapsed : starsCollapsed) : false;
        const head = items.reduce((n, c) => n + marks(c).mentions + marks(c).unread, 0);
        return (
            <section data-side-section={group?.key ?? kind}>
                <h4>
                    {group ? (
                        <button
                            type="button"
                            data-section-toggle
                            aria-expanded={String(!collapsed)}
                            onclick={() =>
                                group.section
                                    ? focus.collapse(group.section, !collapsed)
                                    : ((starsCollapsed = !starsCollapsed), m.redraw())
                            }
                        >
                            {collapsed ? "▸" : "▾"} {title}
                            {collapsed && head > 0 && <b data-section-unread>{head}</b>}
                        </button>
                    ) : (
                        title
                    )}
                    {group?.section && (
                        <button
                            type="button"
                            data-section-delete
                            title={tx("Remove this section (its conversations go back to the lists)")}
                            onclick={() =>
                                confirm(`${tx("Remove section")} ${group.section!.name}?`) &&
                                focus.removeSection(group.section!)
                            }
                        >
                            ×
                        </button>
                    )}
                    {add && (
                        <button type="button" title={kind == "channel" ? $L.l3297 : $L.l3261} onclick={add}>
                            <i class="vp:i-[solar--add-circle-linear]" />
                        </button>
                    )}
                </h4>
                <ul hidden={collapsed}>
                    {items.map((c) => (
                        <li>
                            <button
                                type="button"
                                data-active={s.current == c.id && !s.results && s.panel == "chat"}
                                data-unread={marks(c).unread > 0 || marks(c).mentions > 0}
                                data-level={marks(c).level}
                                class={marks(c).level == "muted" ? "vp:opacity-60" : undefined}
                                onclick={() => open(c.id)}
                            >
                                {c.kind == "channel" ? (
                                    <i
                                        class={
                                            c.private
                                                ? "vp:i-[solar--lock-keyhole-minimalistic-linear]"
                                                : "vp:i-[solar--hashtag-linear]"
                                        }
                                    />
                                ) : c.kind == "dm" ? (
                                    <span
                                        data-avatar
                                        data-small
                                        style={`--h:${hue(c.name)}`}
                                        data-presence={(c.people ?? []).some(online)}
                                    >
                                        {initials(c.name)}
                                    </span>
                                ) : (
                                    <i class="vp:i-[solar--videocamera-linear]" />
                                )}
                                <span>
                                    {c.name}
                                    {c.kind == "dm" && c.people?.length == 1 && focus.badge(c.people[0]!)}
                                </span>
                                {marks(c).level == "muted" && (
                                    <i data-muted-mark role="img" aria-label={tx("Muted")} title={tx("Muted")}>
                                        🔕
                                    </i>
                                )}
                                {follow.marked(c.id) && (
                                    <i
                                        data-draft-mark
                                        role="img"
                                        title={tx("Has a draft or scheduled message")}
                                        aria-label={tx("Has a draft or scheduled message")}
                                        class="vp:i-[solar--pen-new-square-linear] vp:text-xs"
                                    />
                                )}
                                {marks(c).mentions > 0 ? (
                                    <b data-mention-count>{marks(c).mentions}</b>
                                ) : marks(c).unread > 0 ? (
                                    <b data-unread-count>{marks(c).unread}</b>
                                ) : null}
                            </button>
                        </li>
                    ))}
                </ul>
            </section>
        );
    };

    const filesTab = () => (
        <div data-chat-tab-body>
            {s.files == null ? (
                <p data-collab-empty>
                    <span data-spinner />
                </p>
            ) : s.files.length == 0 ? (
                <div data-collab-empty>
                    <i class="vp:i-[solar--folder-with-files-bold-duotone]" />
                    <p>{$L.l3545}</p>
                </div>
            ) : (
                <ul data-file-grid>
                    {s.files.map((f) => (
                        <li>
                            <a
                                href={collabApi.fileUrl(f.messageId, f.file.id, !isImage(f.file))}
                                target={isImage(f.file) ? "_blank" : undefined}
                                download={isImage(f.file) ? undefined : f.file.title}
                            >
                                {isImage(f.file) ? (
                                    <img src={collabApi.fileUrl(f.messageId, f.file.id)} alt="" loading="lazy" />
                                ) : (
                                    <i class="vp:i-[solar--file-text-bold-duotone]" />
                                )}
                                <b>{f.file.title}</b>
                                <small>
                                    {f.author} · {shortDate(f.createdAt)} · {size(f.file.size)}
                                </small>
                            </a>
                        </li>
                    ))}
                </ul>
            )}
        </div>
    );
    const pinsTab = () => (
        <div data-chat-tab-body>
            {s.pins == null ? (
                <p data-collab-empty>
                    <span data-spinner />
                </p>
            ) : s.pins.length == 0 ? (
                <div data-collab-empty>
                    <i class="vp:i-[solar--pin-bold-duotone]" />
                    <p>{$L.l3546}</p>
                </div>
            ) : (
                <ul data-chat-messages data-pins>
                    {s.pins.map((x) => message(x, false, true))}
                </ul>
            )}
        </div>
    );
    const openPanel = async (p: "threads" | "activity" | "later" | "scheduled" | "unreads") => {
        s.panel = p;
        s.results = null;
        history.replaceState(null, "", `/collab/chat?v=${p}`);
        if (p == "later" || p == "scheduled") return void m.redraw();
        if (p == "unreads") return void (await loadChannels(), m.redraw());
        if (p == "threads") s.threadList = await collabApi.threads().catch(() => []);
        else {
            s.activity = await collabApi.activity().catch(() => []);
            s.activitySeen = Date.now();
            try {
                localStorage.setItem("vp.collab.activitySeen", String(s.activitySeen));
            } catch {
                /* fine */
            }
        }
        m.redraw();
    };
    const followView = () => (
        <main data-chat-main>
            <header>
                <div>
                    <h3>
                        <i
                            class={
                                s.panel == "later"
                                    ? "vp:i-[solar--bookmark-linear]"
                                    : "vp:i-[solar--clock-circle-linear]"
                            }
                        />
                        {s.panel == "later" ? tx("Later") : tx("Scheduled")}
                    </h3>
                    <small>
                        {s.panel == "later"
                            ? tx("Messages you saved and reminders you set. Only you can see this.")
                            : tx("Messages waiting to be sent. Only you can see this.")}
                    </small>
                </div>
            </header>
            <div data-chat-tab-body>
                {s.panel == "later"
                    ? m(LaterPanel, {
                          onOpen: (channelId: string, messageId: number) => {
                              s.focus = messageId;
                              open(channelId);
                          },
                      })
                    : m(ScheduledPanel)}
            </div>
        </main>
    );
    const panelView = () => (
        <main data-chat-main>
            <header>
                <div>
                    <h3>
                        <i
                            class={
                                s.panel == "threads"
                                    ? "vp:i-[solar--chat-round-line-linear]"
                                    : "vp:i-[solar--bell-linear]"
                            }
                        />
                        {s.panel == "threads" ? $L.l3547 : $L.l3548}
                    </h3>
                    <small>{s.panel == "threads" ? $L.l3549 : $L.l3550}</small>
                </div>
            </header>
            <div data-chat-tab-body>
                {s.panel == "threads" ? (
                    s.threadList == null ? (
                        <p data-collab-empty>
                            <span data-spinner />
                        </p>
                    ) : s.threadList.length == 0 ? (
                        <div data-collab-empty>
                            <i class="vp:i-[solar--chat-round-line-bold-duotone]" />
                            <p>{$L.l3551}</p>
                        </div>
                    ) : (
                        <ul data-thread-cards>
                            {s.threadList.map((t) => (
                                <li>
                                    <button
                                        type="button"
                                        onclick={() => ((s.threadId = t.parent.id), open(t.channelId, true))}
                                    >
                                        <small data-where>{t.where}</small>
                                        <div data-tc-msg>
                                            <span data-avatar data-small style={`--h:${hue(t.parent.author)}`}>
                                                {initials(t.parent.author)}
                                            </span>
                                            <p>
                                                <b>{t.parent.author}</b> {plain(t.parent.body).slice(0, 160)}
                                            </p>
                                        </div>
                                        {(t.latest ?? []).map((r) => (
                                            <div data-tc-msg data-reply>
                                                <span data-avatar data-small style={`--h:${hue(r.author)}`}>
                                                    {initials(r.author)}
                                                </span>
                                                <p>
                                                    <b>{r.author}</b> {plain(r.body).slice(0, 160)}
                                                </p>
                                            </div>
                                        ))}
                                        <em>
                                            {t.parent.replyCount} {t.parent.replyCount == 1 ? $L.l3364 : $L.l3365} ·{" "}
                                            {$L.l3552}
                                        </em>
                                    </button>
                                </li>
                            ))}
                        </ul>
                    )
                ) : s.activity == null ? (
                    <p data-collab-empty>
                        <span data-spinner />
                    </p>
                ) : s.activity.length == 0 ? (
                    <div data-collab-empty>
                        <i class="vp:i-[solar--bell-bold-duotone]" />
                        <p>{$L.l3553}</p>
                    </div>
                ) : (
                    <ul data-activity>
                        {s.activity.map((a) => (
                            <li>
                                <button
                                    type="button"
                                    onclick={() => {
                                        s.focus = a.message.parentId ?? a.message.id;
                                        s.threadId = a.message.parentId ?? 0;
                                        open(a.channelId, !!a.message.parentId);
                                    }}
                                >
                                    <span data-act-icon data-kind={a.kind}>
                                        {a.kind == "reaction" ? (
                                            a.emoji
                                        ) : (
                                            <i
                                                class={
                                                    a.kind == "mention"
                                                        ? "vp:i-[solar--mention-circle-bold]"
                                                        : "vp:i-[solar--chat-round-line-bold]"
                                                }
                                            />
                                        )}
                                    </span>
                                    <div>
                                        <small>
                                            {a.kind == "mention"
                                                ? `${a.message.author} ${$L.l3554} ${a.where}`
                                                : a.kind == "reply"
                                                  ? `${a.message.author} ${$L.l3555} ${a.where}`
                                                  : `${(a.by ?? []).join(", ")} ${$L.l3556} ${a.where}`}
                                        </small>
                                        <p>{plain(a.message.body).slice(0, 200) || $L.l3557}</p>
                                    </div>
                                    <time>{shortDate(a.at)}</time>
                                </button>
                            </li>
                        ))}
                    </ul>
                )}
            </div>
        </main>
    );

    const main = () => {
        if ((s.panel == "later" || s.panel == "scheduled") && !s.results) return followView();
        if (s.panel == "unreads" && !s.results)
            return m(UnreadsPanel, {
                channels: s.channels ?? [],
                labels: { channels: $L.l3312, dms: $L.l3313, meetings: $L.l3234 },
                onOpen: (c: Collab.Channel) => void open(c.id),
                onMarkRead: async (c: Collab.Channel) => {
                    c.unread = 0;
                    c.mentions = 0;
                    m.redraw();
                    await collabApi.read(c.id).catch(() => {});
                },
            });
        if (s.panel != "chat" && !s.results) return panelView();
        if (s.results) return searchResults();
        if (!s.current)
            return (
                <main data-chat-main>
                    <div data-collab-empty>
                        <p>{$L.l3307}</p>
                    </div>
                </main>
            );
        const c = s.convo;
        if (!c)
            return (
                <main data-chat-main>
                    <p data-collab-empty>{$L.l2811}</p>
                </main>
            );
        const ch = s.channels?.find((x) => x.id == c.channel.id);
        const title =
            c.channel.kind == "channel" ? `#${c.channel.name}` : c.channel.kind == "dm" ? ch?.name : c.channel.name;
        const onlineCount = c.members.filter((x: any) => x.online).length;
        return (
            <main data-chat-main>
                <header>
                    <button
                        type="button"
                        data-plain
                        data-menu-btn
                        aria-label="Channels"
                        onclick={() => (s.sideOpen = !s.sideOpen)}
                    >
                        <i class="vp:i-[solar--hamburger-menu-linear]" />
                    </button>
                    <div>
                        <h3>
                            {c.channel.kind == "meeting" && <i class="vp:i-[solar--videocamera-linear]" />}
                            {c.channel.kind == "dm" && c.members.filter((x: any) => x.id != myId()).length == 1 ? (
                                <button
                                    type="button"
                                    data-profile-trigger
                                    onclick={(e: Event) =>
                                        openProfile(
                                            c.members.find((x: any) => x.id != myId())?.id ?? 0,
                                            e.currentTarget as Element,
                                        )
                                    }
                                >
                                    {title}
                                </button>
                            ) : (
                                title
                            )}
                            {c.channel.kind == "dm" &&
                                c.members.filter((x: any) => x.id != myId()).length == 1 &&
                                focus.badge(c.members.find((x: any) => x.id != myId())?.id ?? 0)}
                        </h3>
                        {c.channel.kind == "channel" ? (
                            <button
                                type="button"
                                data-topic
                                title={$L.l3375}
                                onclick={async () => {
                                    const t = prompt($L.l3376, c.channel.topic ?? "");
                                    if (t == null) return;
                                    try {
                                        await collabApi.setTopic(c.channel.id, t);
                                        c.channel.topic = t;
                                    } catch (e: any) {
                                        if (e?.message) $U.toast.open({ type: "error", message: e.message });
                                    }
                                }}
                            >
                                {c.channel.topic || $L.l3377}
                            </button>
                        ) : (
                            c.channel.kind == "dm" && (
                                <small>
                                    {c.members.some((x: any) => x.id != myId() && x.online) ? $L.l3378 : $L.l3379}
                                </small>
                            )
                        )}
                    </div>
                    <div data-head-tools>
                        {(c.channel.kind == "channel" || c.channel.kind == "dm") &&
                            m(HuddleButton, { channelId: c.channel.id, title: title ?? "" })}
                        {m(ChannelMenu, { channelId: c.channel.id })}
                        <button
                            type="button"
                            data-catchup-btn
                            disabled={s.recap == "loading"}
                            title={tx("PulseIQ summarizes what you missed")}
                            onclick={async () => {
                                const id = c.channel.id;
                                s.recap = "loading";
                                try {
                                    const out = await collabApi.chatCatchUp(id);
                                    if (s.current != id) return;
                                    s.recap = out.brief ? { ...out.brief, count: out.count, fresh: out.fresh } : null;
                                    if (!out.brief)
                                        $U.toast.open({
                                            type: "info",
                                            message: tx("Nothing to catch up on yet."),
                                        } as any);
                                } catch {
                                    s.recap = null;
                                }
                                m.redraw();
                            }}
                        >
                            {s.recap == "loading" ? (
                                <span data-spinner />
                            ) : (
                                <i class="vp:i-[solar--magic-stick-3-bold-duotone]" />
                            )}
                            {tx("Catch up")}
                        </button>
                        <span
                            data-faces
                            title={c.members
                                .map((x: any) => `${x.name}${x.online ? " ●" : ""} ${focus.line(x.id)}`.trim())
                                .join("\n")}
                        >
                            {c.members.slice(0, 3).map((x: any) => (
                                <button
                                    type="button"
                                    data-profile-trigger
                                    aria-label={x.name}
                                    onclick={(e: Event) => openProfile(x.id, e.currentTarget as Element)}
                                >
                                    <span
                                        data-avatar
                                        data-small
                                        style={`--h:${hue(x.name ?? "")}`}
                                        data-presence={!!x.online}
                                    >
                                        {face(x.name, x.image)}
                                    </span>
                                </button>
                            ))}
                        </span>
                        <span
                            data-members
                            title={c.members
                                .map((x: any) => `${x.name}${x.online ? " ●" : ""} ${focus.line(x.id)}`.trim())
                                .join("\n")}
                        >
                            <i class="vp:i-[solar--users-group-rounded-linear]" /> {c.members.length}
                            {onlineCount > 0 && (
                                <em>
                                    · {onlineCount} {$L.l3380}
                                </em>
                            )}
                        </span>
                        {c.channel.kind == "channel" && c.channel.name != "general" && (
                            <button
                                type="button"
                                onclick={async () => {
                                    if (!confirm(`${$L.l3381} #${c.channel.name}?`)) return;
                                    await collabApi.leave(c.channel.id);
                                    s.current = "";
                                    loadChannels();
                                }}
                            >
                                {$L.l3381}
                            </button>
                        )}
                    </div>
                </header>
                {s.recap && s.recap != "loading" && (
                    <section data-recap>
                        <header>
                            <i class="vp:i-[solar--magic-stick-3-bold-duotone]" />
                            <b>
                                {s.recap.fresh >= 3
                                    ? `${tx("Since you last looked")} · ${s.recap.fresh} ${tx("new")}`
                                    : `${tx("Recap of the last")} ${s.recap.count} ${tx("messages")}`}
                            </b>
                            <button type="button" data-plain aria-label={tx("Close")} onclick={() => (s.recap = null)}>
                                <i class="vp:i-[solar--close-circle-linear]" />
                            </button>
                        </header>
                        <p>{s.recap.summary}</p>
                        {(s.recap.forYou?.length ?? 0) > 0 && (
                            <div data-for-you>
                                <small>{tx("Asked of you")}</small>
                                <ul>
                                    {s.recap.forYou!.map((x) => (
                                        <li>{x}</li>
                                    ))}
                                </ul>
                            </div>
                        )}
                        {(s.recap.points?.length ?? 0) > 0 && (
                            <ul data-points>
                                {s.recap.points!.map((x) => (
                                    <li>{x}</li>
                                ))}
                            </ul>
                        )}
                        {(s.recap.decisions?.length ?? 0) > 0 && (
                            <p data-decisions>
                                <i class="vp:i-[solar--check-circle-linear]" /> {s.recap.decisions!.join(" · ")}
                            </p>
                        )}
                    </section>
                )}
                <nav data-chat-tabs>
                    {(
                        [
                            ["messages", $L.l3558, "vp:i-[solar--chat-line-linear]"],
                            ["files", $L.l3559, "vp:i-[solar--folder-with-files-linear]"],
                            ["pins", $L.l3560, "vp:i-[solar--pin-linear]"],
                        ] as const
                    ).map(([k, l, icon]) => (
                        <button
                            type="button"
                            data-active={s.tab == k}
                            onclick={async () => {
                                s.tab = k;
                                if (k == "files") s.files = await collabApi.channelFiles(c.channel.id).catch(() => []);
                                if (k == "pins") s.pins = await collabApi.pins(c.channel.id).catch(() => []);
                                if (k == "messages") toBottom();
                                m.redraw();
                            }}
                        >
                            <i class={icon} /> {l}
                            {k == "pins" && c.items.some((x) => x.pinned) && (
                                <b>{c.items.filter((x) => x.pinned).length}</b>
                            )}
                        </button>
                    ))}
                </nav>
                {s.tab == "files" ? (
                    filesTab()
                ) : s.tab == "pins" ? (
                    pinsTab()
                ) : (
                    <ul
                        data-chat-messages
                        oncreate={({ dom }) => ((scroller = dom as HTMLElement), s.focus || toBottom())}
                        onscroll={(e: Event) => {
                            const el = e.target as HTMLElement;
                            if (s.newBelow && el.scrollHeight - el.scrollTop - el.clientHeight < 80) s.newBelow = 0;
                        }}
                    >
                        {[
                            c.more ? (
                                <li data-older key="older">
                                    <button type="button" onclick={older}>
                                        {$L.l3308}
                                    </button>
                                </li>
                            ) : null,
                            c.items.length == 0 ? (
                                <li data-first key="first">
                                    {c.channel.kind == "meeting" ? $L.l3309 : $L.l3310}
                                </li>
                            ) : null,
                            ...messages(),
                        ].filter(Boolean)}
                    </ul>
                )}
                {s.newBelow > 0 && s.tab == "messages" && (
                    <button type="button" data-new-pill onclick={() => ((s.newBelow = 0), toBottom())}>
                        <i class="vp:i-[solar--arrow-down-linear]" /> {s.newBelow}{" "}
                        {s.newBelow == 1 ? $L.l3561 : $L.l3562}
                    </button>
                )}
                {typingLine(c.channel.id)}
                {c.channel.kind == "dm" &&
                    c.members.filter((x: any) => x.id != myId()).length == 1 &&
                    focus.banner(
                        c.members.find((x: any) => x.id != myId())?.id ?? 0,
                        c.members.find((x: any) => x.id != myId())?.name ?? "",
                    )}
                {[
                    m(Composer, {
                        key: `c${c.channel.id}`,
                        channelId: c.channel.id,
                        placeholder: `${$L.l3311} ${title}`,
                        people: s.people,
                        autofocus: true,
                        onSent: (msg: Collab.ChatMessage) => {
                            if (s.convo && !s.convo.items.some((x) => x.id == msg.id)) s.convo.items.push(msg);
                            toBottom();
                        },
                    }),
                ]}
            </main>
        );
    };

    let tick: number | undefined;
    let expiry: number | undefined;
    return {
        oninit: async () => {
            loadChannels();
            follow.refresh();
            void focus.refresh();
            if (s.panel != "chat") openPanel(s.panel);
            // from search: /collab/chat?with=<user id> opens (or starts) the direct message with that person
            const withId = Number(m.route.param("with") || 0);
            if (withId)
                collabApi
                    .direct([withId])
                    .then(async (dm) => (await loadChannels(), open(dm.id)))
                    .catch(() => {});
            s.people = await collabApi.people().catch(() => []);
            // typing lines fade, and a status that has run out leaves the screen without a reload
            tick = window.setInterval(() => {
                if (s.typing.size) m.redraw();
            }, 2000);
            expiry = window.setInterval(() => m.redraw(), 15000);
            m.redraw();
        },
        onremove: () => (offs.forEach((f) => f()), clearInterval(tick), clearInterval(expiry)),
        view: () => (
            <div data-collab-app="chat" data-has-thread={!!s.threadId} data-side-open={s.sideOpen}>
                <aside data-chat-side>
                    {m(StatusButton)}
                    {m(StatusDialog)}
                    <label data-mail-search>
                        <i class="vp:i-[solar--magnifer-linear]" />
                        <input
                            type="search"
                            placeholder={$L.l3382}
                            value={s.search}
                            oninput={(e: Event) => {
                                s.search = (e.target as HTMLInputElement).value;
                                if (!s.search) s.results = null;
                            }}
                            onkeydown={(e: KeyboardEvent) => void (e.key == "Enter" && runSearch())}
                        />
                    </label>
                    <nav data-chat-nav>
                        <button type="button" data-active={s.panel == "threads"} onclick={() => openPanel("threads")}>
                            <i class="vp:i-[solar--chat-round-line-linear]" /> {$L.l3547}
                        </button>
                        <button type="button" data-active={s.panel == "activity"} onclick={() => openPanel("activity")}>
                            <i class="vp:i-[solar--bell-linear]" /> {$L.l3548}
                            {(s.channels ?? []).some((c) => c.mentions > 0) && (
                                <b>{(s.channels ?? []).reduce((n, c) => n + c.mentions, 0)}</b>
                            )}
                        </button>
                        <button type="button" data-active={s.panel == "later"} onclick={() => openPanel("later")}>
                            <i class="vp:i-[solar--bookmark-linear]" /> {tx("Later")}
                            {follow.later.some((x) => x.status == "fired") && (
                                <b>{follow.later.filter((x) => x.status == "fired").length}</b>
                            )}
                        </button>
                        <button
                            type="button"
                            data-unreads-btn
                            data-active={s.panel == "unreads"}
                            onclick={() => openPanel("unreads")}
                        >
                            <i class="vp:i-[solar--inbox-unread-linear]" /> {tx("Unreads")}
                            {unreadChannels(s.channels ?? []).length > 0 && (
                                <b>{unreadChannels(s.channels ?? []).length}</b>
                            )}
                        </button>
                        <button
                            type="button"
                            data-active={s.panel == "scheduled"}
                            onclick={() => openPanel("scheduled")}
                        >
                            <i class="vp:i-[solar--clock-circle-linear]" /> {tx("Scheduled")}
                        </button>
                        <label data-unreads title={$L.l3563}>
                            <span>{$L.l3564}</span>
                            <input
                                type="checkbox"
                                role="switch"
                                checked={s.unreadsOnly}
                                onchange={() => (s.unreadsOnly = !s.unreadsOnly)}
                            />
                        </label>
                    </nav>
                    {s.channels == null ? (
                        <p data-collab-empty>{$L.l2811}</p>
                    ) : (
                        <>
                            {(s.channels ?? []).some((c) => focus.isStarred(c.id)) &&
                                side(tx("Starred"), "channel", undefined, {
                                    pick: (c) => focus.isStarred(c.id),
                                    key: "starred",
                                })}
                            {(focus.mine?.sections ?? []).map((sec) =>
                                side(sec.name, "channel", undefined, {
                                    pick: (c) => !focus.isStarred(c.id) && sec.channels.includes(c.id),
                                    section: sec,
                                    key: `section-${sec.id}`,
                                }),
                            )}
                            {side($L.l3312, "channel", () => start("channel"))}
                            {side($L.l3313, "dm", () => start("dm"))}
                            {side($L.l3234, "meeting")}
                        </>
                    )}
                    {s.notifyAsk && (
                        <button
                            type="button"
                            data-notify
                            onclick={async () => {
                                await Notification.requestPermission();
                                s.notifyAsk = false;
                                m.redraw();
                            }}
                        >
                            <i class="vp:i-[solar--bell-bing-linear]" /> {$L.l3383}
                        </button>
                    )}
                </aside>
                {main()}
                {s.threadId > 0 && !s.results && threadPanel()}
                {m(WorkItemHost)}
                {m(HuddleHost)}
            </div>
        ),
    };
};
