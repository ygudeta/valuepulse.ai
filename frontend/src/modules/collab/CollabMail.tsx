import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import type { Collab } from "./collab";
import { collabApi, collabLive, hue, initials, shortDate } from "./collab";
import { joinMeeting, newMeeting } from "./CollabMeetings";
import { mic, voiceBar } from "./CollabVoice";
import { AgentReceipts } from "@elements/AgentReceipts";
import { stripTags } from "@core/html";

const tx = (s: string) => s;

const FOLDER_ICON: Record<string, string> = {
    inbox: "vp:i-[solar--inbox-linear]",
    starred: "vp:i-[solar--star-linear]",
    snoozed: "vp:i-[solar--alarm-sleep-linear]",
    sent: "vp:i-[solar--plain-2-linear]",
    drafts: "vp:i-[solar--document-text-linear]",
    archive: "vp:i-[solar--archive-linear]",
    junk: "vp:i-[solar--danger-triangle-linear]",
    trash: "vp:i-[solar--trash-bin-minimalistic-linear]",
    "": "vp:i-[solar--folder-linear]",
};
type Tab = "primary" | "invites" | "updates";
const TABS: Array<[Tab, string, string]> = [
    ["primary", $L.l3459, "vp:i-[solar--inbox-bold-duotone]"],
    ["invites", $L.l3460, "vp:i-[solar--calendar-bold-duotone]"],
    ["updates", $L.l3461, "vp:i-[solar--bell-bold-duotone]"],
];
/** sort the inbox like Gmail's tabs: invitations, automatic updates, and the rest */
const tabOf = (r: Collab.MessageRow): Tab =>
    r.invite
        ? "invites"
        : /^(collab|no-?reply|notifications?|mailer-daemon|postmaster)@/i.test(r.from?.email ?? "")
          ? "updates"
          : "primary";

const who = (a?: Collab.Address | null) => (a ? a.name || a.email : "—");
const first = (a?: Collab.Address | null) => who(a).split(/[\s@]/)[0];
const avatar = (a?: Collab.Address | null, small = false) => {
    const name = who(a);
    return (
        <span data-avatar data-small={small} style={`--h:${hue(a?.email ?? name)}`}>
            {initials(name)}
        </span>
    );
};
const fmt = (a: Collab.Address) => (a.name ? `${a.name} <${a.email}>` : a.email);
const esc = (t: string) => t.replace(/[&<>]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;" })[c]!);

/** An email shown isolated: no scripts, links open in a new tab, remote images only on request. Emails are written
 *  for a white page, so they show on one in both themes (as other mail apps do). */
const pageDoc = (html: string, images: boolean) => {
    const csp = `default-src 'none'; style-src 'unsafe-inline'; img-src data: cid: ${images ? "https: http:" : ""}; font-src data:`;
    return `<!doctype html><html><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="${csp}"><base target="_blank">
<style>:root{color-scheme:light}body{margin:0;padding:16px 20px;font:14.5px/1.6 system-ui,sans-serif;color:#111827;background:#fff;word-wrap:break-word}
a{color:#1d4ed8}img{max-width:100%;height:auto}blockquote{color:#4b5563}ul{padding-left:1.3em}</style></head><body>${html}</body></html>`;
};
/** one line of plain text from a message (entities decoded) */
const snippet = (msg: Collab.Message) => {
    const raw = msg.text ?? new DOMParser().parseFromString(msg.html ?? "", "text/html").body.textContent ?? "";
    return raw.replace(/\s+/g, " ").trim().slice(0, 160);
};
const htmlOf = (msg: Collab.Message) =>
    msg.html ?? `<pre style="white-space:pre-wrap;font:inherit">${esc(msg.text ?? "")}</pre>`;
const frame = (key: string, html: string, images = false) => (
    <div data-mail-frame>
        {[
            <iframe
                key={key}
                data-mail-body
                sandbox="allow-popups allow-popups-to-escape-sandbox allow-same-origin"
                srcdoc={pageDoc(html, images)}
                onload={(e: Event) => {
                    const f = e.target as HTMLIFrameElement;
                    const h = f.contentDocument?.documentElement.scrollHeight;
                    if (h) f.style.height = `${h + 8}px`;
                }}
            />,
        ]}
    </div>
);

// ---- snooze: Gmail's choices ----
const snoozeTimes = () => {
    const now = new Date();
    const at = (d: Date, h: number) => new Date(d.getFullYear(), d.getMonth(), d.getDate(), h);
    const later = new Date(now.getTime() + 3 * 3600e3);
    later.setMinutes(0, 0, 0);
    const tomorrow = at(new Date(now.getTime() + 86400e3), 8);
    const sat = at(new Date(now.getTime() + ((6 - now.getDay() + 7) % 7 || 7) * 86400e3), 8);
    const mon = at(new Date(now.getTime() + ((8 - now.getDay()) % 7 || 7) * 86400e3), 8);
    const fmtT = (d: Date) => d.toLocaleString([], { weekday: "short", hour: "numeric", minute: "2-digit" });
    return [
        [$L.l3565, later, fmtT(later)],
        [$L.l3188, tomorrow, fmtT(tomorrow)],
        [$L.l3566, sat, fmtT(sat)],
        [$L.l3295, mon, fmtT(mon)],
    ] as Array<[string, Date, string]>;
};

// =====================================================================================================================
// Compose: floating windows (bottom right), minimize / full screen, recipient chips, Cc/Bcc, attachments,
// formatting, dictation, "Help me write" (Claude, by text or voice), signature, the quoted message when replying
// =====================================================================================================================

type Draft = {
    to: Array<string>;
    cc: Array<string>;
    bcc: Array<string>;
    subject: string;
    html: string;
    files: Array<File>;
    reply?: { folder: string; uid: number; mode: string };
    /** the message being answered, shown folded under the reply (•••) */
    quote?: { head: string; html: string };
    /** start PulseIQ writing right away with this instruction (a reply idea) */
    autoWrite?: string;
};
type Win = {
    id: number;
    d: Draft;
    min: boolean;
    max: boolean;
    showCc: boolean;
    showQuote: boolean;
    sending: boolean;
    ai: string;
    writing: boolean;
    done?: (sent: boolean) => void;
};
const composer = { windows: [] as Array<Win>, seq: 0, people: [] as Array<Collab.Person>, box: "" };
const myName = () => String(($V.user.me as any)?.name ?? "");
const signature = () =>
    `<p style="color:#6b7280">—<br>${esc(myName())}${composer.box ? `<br>${composer.box}` : ""}</p>`;

export const compose = (draft: Partial<Draft> = {}) =>
    new Promise<boolean>((done) => {
        if (!composer.people.length) collabApi.people().then((p) => (composer.people = p));
        composer.windows = composer.windows.map((w) => ({ ...w, min: true }));
        composer.windows.push({
            id: ++composer.seq,
            d: { to: [], cc: [], bcc: [], subject: "", html: `<p><br></p>${signature()}`, files: [], ...draft },
            min: false,
            max: false,
            showCc: !!(draft.cc?.length || draft.bcc?.length),
            showQuote: false,
            sending: false,
            ai: draft.autoWrite ?? "",
            writing: false,
            done,
        });
        m.redraw();
    });

const close = (w: Win, sent: boolean) => {
    composer.windows = composer.windows.filter((x) => x.id != w.id);
    w.done?.(sent);
    m.redraw();
};

/** Discarding a draft: no "are you sure?" — it goes at once, with Undo for a few seconds (as in Gmail). */
const undo = { w: null as Win | null, timer: 0 };
const discard = (w: Win, html: string | undefined) => {
    const has =
        w.d.to.length ||
        w.d.cc.length ||
        w.d.subject.trim() ||
        w.d.files.length ||
        (html ?? "").replace(/<[^>]+>|—[\s\S]*$/g, "").trim();
    if (html != null) w.d.html = html;
    composer.windows = composer.windows.filter((x) => x.id != w.id);
    m.redraw();
    if (!has) return w.done?.(false);
    clearTimeout(undo.timer);
    if (undo.w && undo.w != w) undo.w.done?.(false);
    undo.w = w;
    undo.timer = window.setTimeout(() => {
        undo.w?.done?.(false);
        undo.w = null;
        m.redraw();
    }, 8000);
};
const restore = () => {
    const w = undo.w;
    if (!w) return;
    clearTimeout(undo.timer);
    undo.w = null;
    composer.windows = [...composer.windows.map((x) => ({ ...x, min: true })), { ...w, min: false, sending: false }];
    m.redraw();
};

/** recipients as chips; typing suggests people (CollabIQ mailboxes first) */
export const Recipients: m.ClosureComponent<{
    list: Array<string>;
    label: string;
    autofocus?: boolean;
    /** the calendar's guest picker also offers the company's AI agents (when the person may invite them) */
    agents?: boolean;
    /** the meeting being edited: only its organizer may invite agents */
    meetingId?: string;
}> = () => {
    // whoever shows the field first loads the people (Mail, Calendar guests…)
    if (!composer.people.length) collabApi.people().then((p) => ((composer.people = p), m.redraw()));
    let text = "",
        active = 0,
        agentList: Array<Collab.GuestAgent> | null = null,
        input: HTMLInputElement | null = null;
    const isAgent = (email: string) => !!agentList?.some((a) => a.email.toLowerCase() == email.toLowerCase());
    const add = (list: Array<string>, raw: string) => {
        for (const x of raw
            .split(/[,;\n]+/)
            .map((s) => s.trim())
            .filter(Boolean))
            if (!list.includes(x)) list.push(x);
        text = "";
    };
    return {
        view: ({ attrs }) => {
            if (attrs.agents && agentList == null) {
                agentList = [];
                collabApi
                    .guestAgents(attrs.meetingId)
                    .then((r) => ((agentList = r.agents), m.redraw()))
                    .catch(() => m.redraw());
            }
            const t = text.trim().toLowerCase();
            const fresh = <T extends { email: string }>(rows: Array<T>) => rows.filter((p) => !attrs.list.some((x) => x.includes(p.email)));
            const agentHits = !t
                ? []
                : fresh(
                      (attrs.agents ? (agentList ?? []) : [])
                          .filter((a) => a.name.toLowerCase().includes(t))
                          .map((a) => ({ name: a.name, email: a.email, online: undefined as boolean | undefined, agent: true })),
                  );
            // people are listed as ever; agents come in addition, in their own group below them
            const peopleHits = t
                ? fresh(
                      composer.people
                          .filter((p) => (p.name + " " + (p.mailbox ?? "") + " " + p.email).toLowerCase().includes(t))
                          .map((p) => ({ name: p.name, email: p.mailbox ?? p.email, online: p.online as boolean | undefined, agent: false })),
                  ).slice(0, 6)
                : [];
            const hits = [...peopleHits, ...agentHits.slice(0, 6)];
            return (
                <div data-rcpt onclick={() => input?.focus()}>
                    <span data-rcpt-label>{attrs.label}</span>
                    {attrs.list.map((x, i) => {
                        const email = /<([^>]+)>/.exec(x)?.[1] ?? x;
                        const name = (stripTags(x).trim() || email).replace(/\s*\(AI agent\)\s*$/i, "");
                        const bad = !/^[^@\s]+@[^@\s]+$/.test(email);
                        return (
                            <span data-chip data-bad={bad} title={email}>
                                <span data-avatar data-small data-agent={isAgent(email)} style={`--h:${hue(email)}`}>
                                    {initials(name)}
                                </span>
                                {name}
                                {isAgent(email) && <small data-agent-badge>AI agent</small>}
                                <button
                                    type="button"
                                    aria-label={$L.l2838}
                                    onclick={(e: Event) => (e.stopPropagation(), attrs.list.splice(i, 1))}
                                >
                                    <i class="vp:i-[solar--close-circle-bold]" />
                                </button>
                            </span>
                        );
                    })}
                    <input
                        type="text"
                        value={text}
                        aria-label={attrs.label || $L.l3567}
                        placeholder={attrs.list.length ? "" : attrs.label ? "" : $L.l3567}
                        oncreate={({ dom }) => {
                            input = dom as HTMLInputElement;
                            if (attrs.autofocus) input.focus();
                        }}
                        oninput={(e: Event) => {
                            const v = (e.target as HTMLInputElement).value;
                            if (/[,;]\s*$/.test(v)) add(attrs.list, v);
                            else ((text = v), (active = 0));
                        }}
                        onkeydown={(e: KeyboardEvent) => {
                            if (hits.length && (e.key == "ArrowDown" || e.key == "ArrowUp")) {
                                e.preventDefault();
                                active = (active + (e.key == "ArrowDown" ? 1 : hits.length - 1)) % hits.length;
                                // the list scrolls when people and agents don't both fit: keep the highlighted one in view
                                const list = (e.target as HTMLElement).parentElement?.querySelector("[data-rcpt-suggest]");
                                list?.querySelectorAll("button")[active]?.scrollIntoView({ block: "nearest" });
                            } else if ((e.key == "Enter" || e.key == "Tab") && hits.length) {
                                e.preventDefault();
                                attrs.list.push(`${hits[active]!.name} <${hits[active]!.email}>`);
                                text = "";
                            } else if (e.key == "Enter" && text.trim()) (e.preventDefault(), add(attrs.list, text));
                            else if (e.key == "Backspace" && !text && attrs.list.length) attrs.list.pop();
                        }}
                        onblur={() => setTimeout(() => (text.trim() && add(attrs.list, text), m.redraw()), 150)}
                    />
                    {hits.length > 0 && (
                        <ul data-rcpt-suggest>
                            {hits.map((p, i) => (
                                <li>
                                    {p.agent && i == peopleHits.length && <div data-rcpt-group>AI agents</div>}
                                    <button
                                        type="button"
                                        data-active={i == active}
                                        onmousedown={(e: Event) => {
                                            e.preventDefault();
                                            attrs.list.push(`${p.name} <${p.email}>`);
                                            text = "";
                                        }}
                                    >
                                        <span
                                            data-avatar
                                            data-small
                                            data-agent={p.agent}
                                            style={`--h:${hue(p.email)}`}
                                            data-presence={!!p.online}
                                        >
                                            {initials(p.name)}
                                        </span>
                                        <b>{p.agent ? p.name.replace(/\s*\(AI agent\)\s*$/i, "") : p.name}</b>
                                        {p.agent ? <small data-agent-badge>AI agent</small> : <small>{p.email}</small>}
                                    </button>
                                </li>
                            ))}
                        </ul>
                    )}
                </div>
            );
        },
    };
};

const ComposeWindow: m.ClosureComponent<{ w: Win }> = () => {
    let editor: HTMLElement | null = null;
    const toB64 = (f: File) =>
        new Promise<string>((ok, bad) => {
            const r = new FileReader();
            r.onload = () => ok(String(r.result).split(",")[1] ?? "");
            r.onerror = bad;
            r.readAsDataURL(f);
        });
    const count = (d: Draft) => d.to.length + d.cc.length + d.bcc.length;
    const send = async (w: Win) => {
        const d = w.d;
        if (w.sending || !count(d)) return;
        w.sending = true;
        try {
            const attachments = await Promise.all(
                d.files.map(async (f) => ({ name: f.name, contentType: f.type || null, data: await toB64(f) })),
            );
            const out = await collabApi.send({
                to: d.to,
                cc: d.cc,
                bcc: d.bcc,
                subject: d.subject,
                html: editor?.innerHTML ?? d.html,
                attachments,
                replyFolder: d.reply?.folder,
                replyUid: d.reply?.uid,
                mode: d.reply?.mode,
            });
            $U.toast.open({ type: out.note ? "warning" : "success", message: out.note ?? $L.l3462 } as any);
            close(w, true);
        } catch {
            w.sending = false;
            m.redraw();
        }
    };
    const write = async (w: Win) => {
        if (!w.ai.trim() || w.writing) return;
        w.writing = true;
        m.redraw();
        try {
            const typed = editor?.innerText.replace(/—[\s\S]*$/, "").trim();
            const out = await collabApi.draft({
                prompt: w.ai,
                to: w.d.to,
                subject: w.d.subject,
                replyFolder: w.d.reply?.folder,
                replyUid: w.d.reply?.uid,
                current: typed ? editor!.innerHTML : null,
            });
            if (editor) editor.innerHTML = out.html + signature();
            w.ai = "";
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e?.response?.message ?? $L.l3463 });
        } finally {
            w.writing = false;
            m.redraw();
        }
    };
    const cmd = (c: string, v?: string) => (editor?.focus(), document.execCommand(c, false, v));
    /** dictated words go where the cursor is in the message (or at the start, before the signature) */
    const dictate = (text: string) => {
        if (!editor) return;
        const sel = getSelection();
        if (!sel || !sel.rangeCount || !editor.contains(sel.anchorNode)) {
            editor.focus();
            const r = document.createRange();
            r.setStart(editor.firstChild ?? editor, 0);
            r.collapse(true);
            sel?.removeAllRanges();
            sel?.addRange(r);
        }
        document.execCommand("insertText", false, text + " ");
    };
    return {
        oncreate: ({ attrs: { w } }) => {
            if (w.d.autoWrite && w.ai) setTimeout(() => write(w), 50);
            w.d.autoWrite = undefined;
        },
        view: ({ attrs: { w } }) => {
            const d = w.d;
            const title = d.subject.trim() || (d.reply ? (d.reply.mode == "forward" ? $L.l3259 : $L.l3260) : $L.l3261);
            return (
                <section
                    data-compose-win
                    data-min={w.min}
                    data-max={w.max}
                    onkeydown={(e: KeyboardEvent) => {
                        if ((e.metaKey || e.ctrlKey) && e.key == "Enter") (e.preventDefault(), send(w));
                        if (e.key == "Escape" && w.max) w.max = false;
                        e.stopPropagation(); // the inbox's keyboard shortcuts don't apply while writing
                    }}
                >
                    <header onclick={() => w.min && (w.min = false)}>
                        <b>{title}</b>
                        <button
                            type="button"
                            title={w.min ? $L.l1968 : $L.l3464}
                            onclick={(e: Event) => (e.stopPropagation(), (w.min = !w.min), (w.max = false))}
                        >
                            <i class={w.min ? "vp:i-[solar--alt-arrow-up-linear]" : "vp:i-[solar--minimize-linear]"} />
                        </button>
                        <button
                            type="button"
                            title={w.max ? $L.l2783 : $L.l2782}
                            onclick={(e: Event) => (e.stopPropagation(), (w.max = !w.max), (w.min = false))}
                        >
                            <i
                                class={
                                    w.max
                                        ? "vp:i-[solar--minimize-square-linear]"
                                        : "vp:i-[solar--maximize-square-linear]"
                                }
                            />
                        </button>
                        <button
                            type="button"
                            title={$L.l2918}
                            onclick={(e: Event) => {
                                e.stopPropagation();
                                discard(w, editor?.innerHTML);
                            }}
                        >
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </header>
                    {!w.min && (
                        <div data-compose-inner>
                            <div data-compose-fields>
                                <div data-rcpt-row>
                                    {m(Recipients, { list: d.to, label: $L.l1230, autofocus: !d.to.length })}
                                    {!w.showCc && (
                                        <button type="button" data-link onclick={() => (w.showCc = true)}>
                                            Cc Bcc
                                        </button>
                                    )}
                                </div>
                                {w.showCc && m(Recipients, { list: d.cc, label: "Cc" })}
                                {w.showCc && m(Recipients, { list: d.bcc, label: "Bcc" })}
                                <input
                                    type="text"
                                    data-subject
                                    aria-label={$L.l3263}
                                    placeholder={$L.l3263}
                                    value={d.subject}
                                    oninput={(e: Event) => (d.subject = (e.target as HTMLInputElement).value)}
                                />
                            </div>
                            <div data-compose-scroll>
                                <div
                                    data-compose-body
                                    contenteditable="true"
                                    data-placeholder={$L.l3568}
                                    oncreate={({ dom }) => {
                                        editor = dom as HTMLElement;
                                        editor.innerHTML = d.html;
                                        if (d.to.length) {
                                            editor.focus();
                                            const r = document.createRange();
                                            r.setStart(editor.firstChild ?? editor, 0);
                                            r.collapse(true);
                                            getSelection()?.removeAllRanges();
                                            getSelection()?.addRange(r);
                                        }
                                    }}
                                    ondragover={(e: DragEvent) => e.preventDefault()}
                                    ondrop={(e: DragEvent) => {
                                        if (!e.dataTransfer?.files.length) return;
                                        e.preventDefault();
                                        d.files.push(...Array.from(e.dataTransfer.files));
                                    }}
                                />
                                {d.quote && (
                                    <div data-quote>
                                        <button
                                            type="button"
                                            data-quote-toggle
                                            title={w.showQuote ? $L.l3569 : $L.l3570}
                                            onclick={() => (w.showQuote = !w.showQuote)}
                                        >
                                            •••
                                        </button>
                                        {w.showQuote && (
                                            <div data-quote-body>
                                                <small>{d.quote.head}</small>
                                                {frame(`q${w.id}`, d.quote.html)}
                                            </div>
                                        )}
                                    </div>
                                )}
                                {d.files.length > 0 && (
                                    <ul data-compose-files>
                                        {d.files.map((f, i) => (
                                            <li>
                                                <i class="vp:i-[solar--paperclip-linear]" />
                                                <span>{f.name}</span>
                                                <small>{Math.max(1, Math.round(f.size / 1024))} KB</small>
                                                <button
                                                    type="button"
                                                    aria-label={$L.l2838}
                                                    onclick={() => d.files.splice(i, 1)}
                                                >
                                                    <i class="vp:i-[solar--close-circle-linear]" />
                                                </button>
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </div>
                            {voiceBar(`ai${w.id}|`) ?? voiceBar(`body${w.id}|`)}
                            <div data-ai-bar data-busy={w.writing}>
                                <i class="vp:i-[solar--magic-stick-3-bold-duotone]" />
                                <input
                                    type="text"
                                    value={w.ai}
                                    placeholder={d.reply ? $L.l3571 : $L.l3572}
                                    oninput={(e: Event) => (w.ai = (e.target as HTMLInputElement).value)}
                                    onkeydown={(e: KeyboardEvent) => void (e.key == "Enter" && (e.preventDefault(), write(w)))}
                                />
                                {mic(`ai${w.id}|`, (text) => ((w.ai = text), write(w)), { title: $L.l3573 })}
                                <button
                                    type="button"
                                    data-write
                                    disabled={!w.ai.trim() || w.writing}
                                    onclick={() => write(w)}
                                >
                                    {w.writing ? <span data-spinner /> : $L.l3470}
                                </button>
                            </div>
                            <footer data-compose-tools>
                                <button
                                    type="button"
                                    data-send
                                    disabled={w.sending || !count(d)}
                                    onclick={() => send(w)}
                                >
                                    {w.sending ? $L.l3197 : $L.l1817}
                                </button>
                                <span data-sep />
                                <button
                                    type="button"
                                    title={$L.l3471}
                                    onmousedown={(e: Event) => (e.preventDefault(), cmd("bold"))}
                                >
                                    <b>B</b>
                                </button>
                                <button
                                    type="button"
                                    title={$L.l3472}
                                    onmousedown={(e: Event) => (e.preventDefault(), cmd("italic"))}
                                >
                                    <i>I</i>
                                </button>
                                <button
                                    type="button"
                                    title={$L.l3473}
                                    onmousedown={(e: Event) => (e.preventDefault(), cmd("underline"))}
                                >
                                    <u>U</u>
                                </button>
                                <button
                                    type="button"
                                    title={$L.l2206}
                                    onmousedown={(e: Event) => (e.preventDefault(), cmd("insertUnorderedList"))}
                                >
                                    <i class="vp:i-[solar--list-linear]" />
                                </button>
                                <button
                                    type="button"
                                    title={$L.l3474}
                                    onmousedown={(e: Event) => {
                                        e.preventDefault();
                                        const url = prompt($L.l2168);
                                        if (url) cmd("createLink", url);
                                    }}
                                >
                                    <i class="vp:i-[solar--link-linear]" />
                                </button>
                                <label title={$L.l3358}>
                                    <i class="vp:i-[solar--paperclip-linear]" />
                                    <input
                                        type="file"
                                        multiple
                                        onchange={(e: Event) => {
                                            const el = e.target as HTMLInputElement;
                                            d.files.push(...Array.from(el.files ?? []));
                                            el.value = "";
                                        }}
                                    />
                                </label>
                                {mic(`body${w.id}|`, dictate, { title: $L.l3574 })}
                                <span data-spacer />
                                <small>{$L.l3264}</small>
                                <button type="button" title={$L.l3265} onclick={() => discard(w, editor?.innerHTML)}>
                                    <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                                </button>
                            </footer>
                        </div>
                    )}
                </section>
            );
        },
    };
};

/** All open compose windows, bottom right (shown by the CollabIQ page on every app). */
export const ComposeDock: m.Component = {
    view: () => [
        composer.windows.length ? (
            <div data-compose-dock data-max={composer.windows.some((w) => w.max && !w.min)}>
                {composer.windows.map((w) => m(ComposeWindow, { key: w.id, w }))}
            </div>
        ) : null,
        undo.w ? (
            <div data-snackbar role="status">
                <span>{tx("Draft discarded.")}</span>
                <button type="button" onclick={restore}>
                    {tx("Undo")}
                </button>
                <button
                    type="button"
                    data-x
                    aria-label={tx("Close")}
                    onclick={() => (clearTimeout(undo.timer), undo.w?.done?.(false), (undo.w = null))}
                >
                    <i class="vp:i-[solar--close-circle-linear]" />
                </button>
            </div>
        ) : null,
    ],
};

// =====================================================================================================================
// The app
// =====================================================================================================================

/** A row of the list: one conversation (its newest message), with how many messages it has here. */
type Conv = {
    row: Collab.MessageRow;
    uids: Array<number>;
    count: number;
    unread: boolean;
    flagged: boolean;
    people: Array<Collab.Address>;
};

export const CollabMail: m.ClosureComponent = () => {
    const s = {
        box: undefined as
            undefined | null | { address?: string | null; domain: string; canCreate: boolean; name?: string },
        wanted: "",
        creating: false,
        folders: [] as Array<Collab.Folder>,
        folder: "INBOX",
        tab: "primary" as Tab,
        q: "",
        list: null as Array<Collab.MessageRow> | null,
        total: 0,
        page: 0,
        selected: new Set<number>(), // uids of the conversations' newest messages
        cursor: -1,
        openUid: 0,
        conv: null as null | { subject: string; items: Array<Collab.Message> },
        expanded: new Set<string>(),
        images: new Set<string>(),
        error: "",
        listError: "", // why the message list didn't load (e.g. the mail server isn't reachable)
        rsvp: {} as Record<string, string>,
        brief: null as null | "loading" | { data: Collab.InboxBrief; count: number; unread: number },
        ideas: {} as Record<string, Array<{ label: string; prompt: string }> | "loading">,
        snoozeFor: 0 as number, // which row's snooze menu is open (-1: the toolbar's, -2: the reader's)
        snoozes: {} as Record<string, string>,
        navOpen: false,
    };
    let searchBox: HTMLInputElement | null = null;
    const isInbox = () => s.folder == "INBOX" && !s.q;
    const role = () => (s.folder == "STARRED" ? "starred" : (s.folders.find((f) => f.name == s.folder)?.role ?? ""));
    const folderOf = () => (s.folder == "STARRED" ? "INBOX" : s.folder);

    /** Gmail-style conversations: messages with the same subject (Re:/Fwd: aside) are one row */
    const convs = (): Array<Conv> => {
        const rows = (s.list ?? []).filter((r) => !isInbox() || tabOf(r) == s.tab);
        const groups = new Map<string, Array<Collab.MessageRow>>();
        for (const r of rows) {
            const k = r.thread || `uid${r.uid}`;
            groups.set(k, [...(groups.get(k) ?? []), r]);
        }
        return [...groups.values()].map((g) => ({
            row: g[0]!,
            uids: g.map((r) => r.uid),
            count: g.length,
            unread: g.some((r) => !r.seen),
            flagged: g.some((r) => r.flagged),
            people: [...new Map(g.map((r) => [r.from?.email ?? "", r.from!])).values()].filter(Boolean),
        }));
    };
    const uidsOf = (keys: Array<number>) =>
        convs()
            .filter((c) => keys.includes(c.row.uid))
            .flatMap((c) => c.uids);

    const loadBox = async () => {
        try {
            s.box = await collabApi.mailbox();
            composer.box = s.box.address ?? "";
            s.wanted = (s.box.name ?? "")
                .toLowerCase()
                .replace(/[^a-z0-9]+/g, ".")
                .replace(/^\.|\.$/g, "");
            if (s.box.address) await Promise.all([loadFolders(), loadList()]);
            // a link to one email (PulseIQ "Needs your attention"): open its conversation
            const wanted = Number(m.route.param("uid") || 0);
            if (wanted) {
                const c = convs().find((x) => x.uids.includes(wanted)) ?? convs().find((x) => x.row.uid == wanted);
                if (c) openConv(c);
                else {
                    s.tab = "primary";
                    const any = (s.list ?? []).find((r) => r.uid == wanted);
                    if (any) ((s.tab = tabOf(any)), openUid(wanted));
                }
            }
        } catch (e: any) {
            s.box = null;
            // the server's plain sentence, never the raw response body (e.message)
            s.error = e?.response?.message ?? $L.l3266;
        }
        m.redraw();
    };
    const loadFolders = async () => {
        try {
            s.folders = (await collabApi.folders()).folders;
        } catch {
            /* keep */
        }
        m.redraw();
    };
    const loadList = async (keep = false) => {
        if (!keep) s.list = null;
        try {
            const out = await collabApi.messages(
                folderOf() == "INBOX" && s.folder == "STARRED" ? "STARRED" : s.folder,
                s.q,
                s.page,
            );
            s.list = out.items;
            s.listError = "";
            s.total = out.total;
            if (role() == "snoozed")
                s.snoozes = Object.fromEntries((await collabApi.snoozes()).map((x) => [x.messageId, x.until]));
        } catch (e: any) {
            s.list = [];
            s.listError = e?.response?.message ?? $L.l3266;
        }
        m.redraw();
    };
    const pick = (f: string) => {
        s.folder = f;
        s.page = 0;
        s.q = "";
        s.openUid = 0;
        s.conv = null;
        s.selected.clear();
        s.cursor = -1;
        s.navOpen = false;
        loadList();
    };
    // ---- PulseIQ: catch me up, reply ideas, email → meeting ----
    const catchUp = async () => {
        s.brief = "loading";
        m.redraw();
        try {
            const out = await collabApi.mailCatchUp();
            s.brief = { data: out.brief, count: out.count, unread: out.unread };
        } catch (e: any) {
            s.brief = null;
            $U.toast.open({ type: "error", message: e?.response?.message ?? tx("PulseIQ couldn't read the inbox just now.") });
        }
        m.redraw();
    };
    const loadIdeas = () => {
        const last = s.conv?.items[s.conv.items.length - 1];
        if (!last || last.from?.email == s.box?.address) return;
        const key = `${last.folder}/${last.uid}`;
        if (s.ideas[key]) return;
        s.ideas[key] = "loading";
        collabApi
            .replyIdeas(last.folder, last.uid)
            .then((r) => (s.ideas[key] = r.replies?.slice(0, 3) ?? []))
            .catch(() => (s.ideas[key] = []))
            .finally(() => m.redraw());
    };
    /** mail sent by the system (invitations "via CollabIQ", bounces): never someone to invite */
    const SYSTEM_SENDER = /^(collab|no-?reply|notifications?|mailer-daemon|postmaster)@/i;
    /** the readable text of a message (html mail has no text part here): for the agenda */
    const plainOf = (msg: { text?: string | null; html?: string | null }) => {
        if (msg.text) return msg.text;
        if (!msg.html) return "";
        const doc = new DOMParser().parseFromString(msg.html, "text/html");
        doc.querySelectorAll("style,script,blockquote").forEach((n) => n.remove());
        return (doc.body.innerText ?? doc.body.textContent ?? "")
            .split(/\n\s*On .{0,200}wrote:\s*\n/)[0]!
            .replace(/\n{3,}/g, "\n\n")
            .trim();
    };
    const toMeeting = (
        msg: {
            subject: string;
            from?: Collab.Address | null;
            to?: Array<Collab.Address>;
            cc?: Array<Collab.Address>;
            invite?: Collab.Invite | null;
        },
        agenda?: string,
    ) => {
        const me = s.box?.address?.toLowerCase();
        const inv = msg.invite;
        // an invitation: the meeting's own people, not the system sender it came from
        const people = [...(inv?.people ?? []), msg.from, ...(msg.to ?? []), ...(msg.cc ?? [])]
            .filter((a): a is Collab.Address => !!a?.email && a.email.toLowerCase() != me && !SYSTEM_SENDER.test(a.email))
            .filter((a, i, all) => all.findIndex((b) => b.email.toLowerCase() == a.email.toLowerCase()) == i)
            .map(fmt);
        // an invitation's subject is "Invitation: Title @ Mon 7 Dec…": use the event's title
        const title =
            inv?.title ||
            inv?.summary ||
            msg.subject
                .replace(/^((re|fwd?):\s*)+/gi, "")
                .replace(/^(updated invitation|invitation|cancelled|canceled):\s*(.+?)(\s+@\s+.*)?$/i, "$2");
        newMeeting(undefined, {
            title,
            people,
            agenda: (inv?.agenda || agenda || "").trim() || undefined,
        });
    };
    const openUid = async (uid: number) => {
        const c = convs().find((x) => x.uids.includes(uid));
        if (c) return openConv(c);
    };
    const briefCard = () => {
        if (!isInbox()) return null;
        if (s.brief == null || s.brief == "loading")
            return (
                <button
                    type="button"
                    data-catchup-cta
                    data-loading={s.brief == "loading"}
                    disabled={s.brief == "loading"}
                    onclick={catchUp}
                >
                    <i class="vp:i-[solar--magic-stick-3-bold-duotone]" />
                    <span>
                        <b>{s.brief == "loading" ? tx("PulseIQ is reading your inbox…") : tx("Catch me up")}</b>
                        <small>{tx("A 20-second brief of what's new, and the one thing to do about each email")}</small>
                    </span>
                    {s.brief == "loading" ? <span data-spinner /> : <i class="vp:i-[solar--arrow-right-linear]" />}
                </button>
            );
        const b = s.brief;
        return (
            <section data-catchup>
                <header>
                    <i class="vp:i-[solar--magic-stick-3-bold-duotone]" />
                    <div>
                        <b>{b.data.headline}</b>
                        {b.data.summary && <p>{b.data.summary}</p>}
                    </div>
                    <button type="button" data-plain title={tx("Refresh")} onclick={catchUp}>
                        <i class="vp:i-[solar--refresh-linear]" />
                    </button>
                    <button type="button" data-plain title={tx("Close")} onclick={() => (s.brief = null)}>
                        <i class="vp:i-[solar--close-circle-linear]" />
                    </button>
                </header>
                <ul>
                    {(b.data.items ?? []).map((it) => {
                        const row = s.list?.find((r) => r.uid == it.uid);
                        return (
                            <li data-urgency={it.urgency ?? "normal"}>
                                <i data-dot />
                                {row && avatar(row.from, true)}
                                <span data-gist>
                                    <b>{row ? first(row.from) : ""}</b> {it.gist}
                                    {it.why && <small> · {it.why}</small>}
                                </span>
                                <span data-acts>
                                    {it.action == "reply" && (
                                        <button type="button" data-primary onclick={() => openUid(it.uid)}>
                                            <i class="vp:i-[solar--reply-linear]" /> {tx("Reply")}
                                        </button>
                                    )}
                                    {it.action == "schedule" && row && (
                                        <button
                                            type="button"
                                            data-primary
                                            onclick={() =>
                                                toMeeting({ subject: row.subject, from: row.from, to: row.to }, it.gist)
                                            }
                                        >
                                            <i class="vp:i-[solar--calendar-add-linear]" /> {tx("Schedule")}
                                        </button>
                                    )}
                                    <button type="button" onclick={() => openUid(it.uid)}>
                                        {tx("Open")}
                                    </button>
                                    {(it.action == "fyi" || it.action == "read") && row && (
                                        <button
                                            type="button"
                                            title={tx("Archive")}
                                            onclick={() => act("archive", [it.uid])}
                                        >
                                            <i class="vp:i-[solar--archive-down-minimlistic-linear]" />
                                        </button>
                                    )}
                                </span>
                            </li>
                        );
                    })}
                </ul>
            </section>
        );
    };

    const openConv = async (c: Conv) => {
        s.openUid = c.row.uid;
        s.conv = null;
        s.snoozeFor = 0;
        try {
            // never spin forever: a thread that doesn't come back in time (server restarting, dropped connection)
            // opens as the single message instead
            const uid = c.row.uid,
                folder = folderOf(),
                late = new Promise<never>((_, no) => setTimeout(() => no(new Error("timeout")), 15000));
            s.conv = await Promise.race([collabApi.conversation(folder, uid), late]).catch(async () => {
                const one = await collabApi.message(folder, uid);
                return { subject: (one as any).subject ?? "", items: [one] };
            });
            if (s.openUid != uid) return; // another message was opened meanwhile
            loadIdeas();
            // the newest message and any unread ones open; the rest are folded (as in Gmail)
            const items = s.conv.items;
            s.expanded = new Set(
                items
                    .filter(
                        (x, i) =>
                            i == items.length - 1 ||
                            (c.uids.includes(x.uid) && !(s.list ?? []).find((r) => r.uid == x.uid)?.seen),
                    )
                    .map((x) => `${x.folder}/${x.uid}`),
            );
            if (c.unread) {
                c.uids.forEach((u) => {
                    const r = s.list?.find((x) => x.uid == u);
                    if (r) r.seen = true;
                });
                loadFolders();
            }
        } catch {
            s.openUid = 0;
        }
        m.redraw();
    };
    const back = () => {
        s.openUid = 0;
        s.conv = null;
        loadList(true);
    };
    const act = async (action: string, uids: Array<number>, label?: string) => {
        if (!uids.length) return;
        const out: any = await collabApi.act(folderOf(), uids, action);
        const gone = ["trash", "archive", "inbox", "delete"].includes(action) || action.startsWith("snooze:");
        if (gone && uids.includes(s.openUid)) back();
        s.list?.forEach((r) => {
            if (!uids.includes(r.uid)) return;
            if (action == "seen") r.seen = true;
            if (action == "unseen") r.seen = false;
            if (action == "flag") r.flagged = true;
            if (action == "unflag") r.flagged = false;
        });
        if (gone && s.list) s.list = s.list.filter((r) => !uids.includes(r.uid));
        s.selected.clear();
        s.snoozeFor = 0;
        if (gone)
            $U.toast.open({
                type: "success",
                message:
                    label ??
                    (action == "archive"
                        ? $L.l3575
                        : action == "inbox"
                          ? $L.l3576
                          : action.startsWith("snooze:")
                            ? `${$L.l3577} ${new Date(out?.until).toLocaleString([], { weekday: "short", hour: "numeric", minute: "2-digit" })}`
                            : $L.l3578),
            });
        loadFolders();
        m.redraw();
    };
    const snooze = (uids: Array<number>, when: Date) => act(`snooze:${when.toISOString()}`, uids);
    const star = (c: Conv) => act(c.flagged ? "unflag" : "flag", c.flagged ? c.uids : [c.row.uid]);
    const reply = (msg: Collab.Message, mode: "reply" | "replyAll" | "forward", autoWrite?: string) => {
        const me = s.box?.address?.toLowerCase();
        const back_ = (msg.replyTo.length ? msg.replyTo : msg.from ? [msg.from] : []).map(fmt);
        const all = [...msg.to, ...msg.cc].filter((a) => a.email.toLowerCase() != me).map(fmt);
        const subject =
            mode == "forward"
                ? /^fwd?:/i.test(msg.subject)
                    ? msg.subject
                    : `Fwd: ${msg.subject}`
                : /^re:/i.test(msg.subject)
                  ? msg.subject
                  : `Re: ${msg.subject}`;
        compose({
            to:
                mode == "forward"
                    ? []
                    : back_.filter((x) => !x.toLowerCase().includes(me ?? "~")).length
                      ? back_
                      : msg.to.map(fmt),
            cc: mode == "replyAll" ? all : [],
            subject,
            reply: { folder: msg.folder, uid: msg.uid, mode },
            autoWrite,
            quote: {
                head: `${$L.l3579} ${new Date(msg.date).toLocaleString([], { dateStyle: "medium", timeStyle: "short" })}, ${who(msg.from)} ${$L.l3580}:`,
                html: htmlOf(msg),
            },
        }).then((sent) => {
            if (sent) (loadFolders(), s.openUid && reopen());
        });
    };
    const reopen = async () => {
        const c = convs().find((x) => x.row.uid == s.openUid);
        if (c) openConv(c);
    };
    const respond = async (meetingId: string, response: string) => {
        await collabApi.respond(meetingId, response);
        s.rsvp[meetingId] = response;
        $U.toast.open({
            type: "success",
            message: response == "accepted" ? $L.l3267 : response == "declined" ? $L.l3480 : $L.l3269,
        });
        m.redraw();
    };
    const createBox = async () => {
        s.creating = true;
        try {
            await collabApi.createMailbox(s.wanted);
            await loadBox();
        } finally {
            s.creating = false;
            m.redraw();
        }
    };

    // Gmail's keyboard shortcuts: c / j k o u e # r a f s x b(snooze)
    const keys = (e: KeyboardEvent) => {
        const el = e.target as HTMLElement;
        if (e.metaKey || e.ctrlKey || e.altKey || el.closest("input, textarea, [contenteditable], select")) return;
        const list = convs();
        const k = e.key;
        if (k == "c") return (e.preventDefault(), compose());
        if (k == "/") return (e.preventDefault(), searchBox?.focus());
        if (s.openUid) {
            const last = s.conv?.items[s.conv.items.length - 1];
            if (k == "u" || k == "Escape") return (e.preventDefault(), back());
            if (last && k == "r") return (e.preventDefault(), reply(last, "reply"));
            if (last && k == "a") return (e.preventDefault(), reply(last, "replyAll"));
            if (last && k == "f") return (e.preventDefault(), reply(last, "forward"));
            const c = list.find((x) => x.row.uid == s.openUid);
            if (k == "e" && c) return (e.preventDefault(), act(role() == "archive" ? "inbox" : "archive", c.uids));
            if (k == "#" && c) return (e.preventDefault(), act(role() == "trash" ? "delete" : "trash", c.uids));
            if (k == "b") return (e.preventDefault(), (s.snoozeFor = -2), m.redraw());
            if (k == "j" || k == "k") {
                const i = list.findIndex((r) => r.row.uid == s.openUid) + (k == "j" ? 1 : -1);
                if (list[i]) openConv(list[i]!);
                return e.preventDefault();
            }
            return;
        }
        const cur = list[s.cursor];
        if (k == "j" || k == "ArrowDown") s.cursor = Math.min(list.length - 1, s.cursor + 1);
        else if (k == "k" || k == "ArrowUp") s.cursor = Math.max(0, s.cursor - 1);
        else if ((k == "o" || k == "Enter") && cur) openConv(cur);
        else if (k == "x" && cur)
            s.selected.has(cur.row.uid) ? s.selected.delete(cur.row.uid) : s.selected.add(cur.row.uid);
        else if (k == "s" && cur) star(cur);
        else if (k == "b" && cur) s.snoozeFor = cur.row.uid;
        else if (k == "e") act("archive", s.selected.size ? uidsOf([...s.selected]) : (cur?.uids ?? []));
        else if (k == "#") act("trash", s.selected.size ? uidsOf([...s.selected]) : (cur?.uids ?? []));
        else return;
        e.preventDefault();
        m.redraw();
    };

    const snoozeMenu = (uids: Array<number>) => (
        <div data-snooze-menu onclick={(e: Event) => e.stopPropagation()}>
            <b>{$L.l3581}</b>
            {snoozeTimes().map(([label, when, desc]) => (
                <button type="button" onclick={() => snooze(uids, when)}>
                    <span>{label}</span>
                    <small>{desc}</small>
                </button>
            ))}
            <label>
                <span>{$L.l3582}</span>
                <input
                    type="datetime-local"
                    min={new Date(Date.now() - new Date().getTimezoneOffset() * 60000).toISOString().slice(0, 16)}
                    onchange={(e: Event) => {
                        const v = (e.target as HTMLInputElement).value;
                        if (v) snooze(uids, new Date(v));
                    }}
                />
            </label>
        </div>
    );

    const setup = () => (
        <div data-collab-setup>
            <i class="vp:i-[solar--letter-bold-duotone]" />
            <h3>{$L.l3270}</h3>
            <p>{$L.l3271}</p>
            <div data-setup-address>
                <input
                    type="text"
                    value={s.wanted}
                    oninput={(e: Event) => (s.wanted = (e.target as HTMLInputElement).value)}
                />
                <span>@{s.box?.domain}</span>
            </div>
            <button type="button" data-primary disabled={s.creating || !s.box?.canCreate} onclick={createBox}>
                {s.creating ? $L.l3272 : $L.l3273}
            </button>
        </div>
    );

    const nav = () => {
        const inbox = s.folders.find((f) => f.role == "inbox");
        const items: Array<{ name: string; label: string; role: string; unread: number }> = [
            ...(inbox ? [{ ...inbox, label: $L.l3481 }] : []),
            { name: "STARRED", label: $L.l2278, role: "starred", unread: 0 },
            ...s.folders
                .filter((f) => f.role != "inbox")
                .map((f) => ({ ...f, label: f.role == "snoozed" ? $L.l3583 : f.label })),
        ];
        return (
            <aside data-mail-nav data-open={s.navOpen}>
                <button type="button" data-compose-big onclick={() => ((s.navOpen = false), compose())}>
                    <i class="vp:i-[solar--pen-new-square-bold]" />
                    {$L.l3482}
                </button>
                <ul>
                    {items.map((f) => (
                        <li>
                            <button
                                type="button"
                                data-active={s.folder == f.name}
                                data-unread={f.unread > 0}
                                onclick={() => pick(f.name)}
                            >
                                <i class={FOLDER_ICON[f.role] ?? FOLDER_ICON[""]} />
                                <span>{f.label}</span>
                                {f.unread > 0 && <b>{f.unread}</b>}
                                {f.role == "snoozed" && (f as any).total > 0 && <small>{(f as any).total}</small>}
                            </button>
                        </li>
                    ))}
                </ul>
                <div data-mail-me>
                    {avatar({ name: s.box?.name, email: s.box?.address ?? "" }, true)}
                    <span title={s.box?.address ?? ""}>{s.box?.address}</span>
                </div>
            </aside>
        );
    };

    const toolbar = () => {
        const list = convs();
        const all = list.length > 0 && list.every((c) => s.selected.has(c.row.uid));
        const some = s.selected.size > 0;
        const sel = uidsOf([...s.selected]);
        const from = s.page * 50 + 1,
            to = Math.min(s.total, (s.page + 1) * 50);
        return (
            <div data-mail-toolbar>
                <button type="button" data-menu-btn title={$L.l1986} onclick={() => (s.navOpen = !s.navOpen)}>
                    <i class="vp:i-[solar--hamburger-menu-linear]" />
                </button>
                <label data-check-all title={$L.l3483}>
                    <input
                        type="checkbox"
                        checked={all}
                        indeterminate={some && !all}
                        onchange={() => (all ? s.selected.clear() : list.forEach((c) => s.selected.add(c.row.uid)))}
                    />
                </label>
                {some ? (
                    <>
                        <button
                            type="button"
                            title={role() == "archive" ? $L.l3484 : $L.l3485}
                            onclick={() => act(role() == "archive" ? "inbox" : "archive", sel)}
                        >
                            <i
                                class={
                                    role() == "archive"
                                        ? "vp:i-[solar--inbox-linear]"
                                        : "vp:i-[solar--archive-down-minimlistic-linear]"
                                }
                            />
                        </button>
                        <button
                            type="button"
                            title={$L.l3486}
                            onclick={() => act(role() == "trash" ? "delete" : "trash", sel)}
                        >
                            <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                        </button>
                        <button type="button" title={$L.l3487} onclick={() => act("seen", sel)}>
                            <i class="vp:i-[solar--letter-opened-linear]" />
                        </button>
                        <button type="button" title={$L.l3284} onclick={() => act("unseen", sel)}>
                            <i class="vp:i-[solar--letter-unread-linear]" />
                        </button>
                        {role() != "snoozed" && (
                            <span data-snooze-wrap>
                                <button
                                    type="button"
                                    title={$L.l3584}
                                    onclick={() => (s.snoozeFor = s.snoozeFor == -1 ? 0 : -1)}
                                >
                                    <i class="vp:i-[solar--alarm-sleep-linear]" />
                                </button>
                                {s.snoozeFor == -1 && snoozeMenu(sel)}
                            </span>
                        )}
                        <small>
                            {s.selected.size} {$L.l2067}
                        </small>
                    </>
                ) : (
                    <button type="button" title={$L.l2281} onclick={() => (loadList(true), loadFolders())}>
                        <i class="vp:i-[solar--refresh-linear]" />
                    </button>
                )}
                <span data-spacer />
                {s.total > 0 && (
                    <small>
                        {from}–{to} {$L.l2662} {s.total}
                    </small>
                )}
                <button type="button" disabled={s.page == 0} title={$L.l3488} onclick={() => (s.page--, loadList())}>
                    <i class="vp:i-[solar--alt-arrow-left-linear]" />
                </button>
                <button
                    type="button"
                    disabled={(s.page + 1) * 50 >= s.total}
                    title={$L.l2796}
                    onclick={() => (s.page++, loadList())}
                >
                    <i class="vp:i-[solar--alt-arrow-right-linear]" />
                </button>
            </div>
        );
    };

    const tabs = () => {
        if (!isInbox()) return null;
        const unread = (t: Tab) => (s.list ?? []).filter((r) => tabOf(r) == t && !r.seen).length;
        return (
            <nav data-mail-tabs>
                {TABS.map(([k, label, icon]) => (
                    <button
                        type="button"
                        data-active={s.tab == k}
                        onclick={() => ((s.tab = k), (s.cursor = -1), s.selected.clear())}
                    >
                        <i class={icon} />
                        <span>{label}</span>
                        {unread(k) > 0 && (
                            <em>
                                {unread(k)} {$L.l2275}
                            </em>
                        )}
                    </button>
                ))}
            </nav>
        );
    };

    const row = (c: Conv, i: number) => {
        const r = c.row;
        const sentView = role() == "sent";
        const person = sentView ? r.to[0] : r.from;
        const names = sentView
            ? `${$L.l1230}: ${r.to.map(who).join(", ")}`
            : c.people.length > 1
              ? c.people.map(first).slice(0, 3).join(", ")
              : who(r.from);
        const until = r.messageId ? s.snoozes[r.messageId] : undefined;
        return (
            <li
                key={r.uid}
                data-mail-row
                data-unread={c.unread}
                data-selected={s.selected.has(r.uid)}
                data-cursor={i == s.cursor}
                data-menu-open={s.snoozeFor == r.uid}
                onclick={(e: MouseEvent) =>
                    !(e.target as HTMLElement).closest("button, input, label, [data-snooze-menu]") && openConv(c)
                }
            >
                <label data-row-check onclick={(e: Event) => e.stopPropagation()}>
                    <input
                        type="checkbox"
                        checked={s.selected.has(r.uid)}
                        onchange={() => (s.selected.has(r.uid) ? s.selected.delete(r.uid) : s.selected.add(r.uid))}
                    />
                </label>
                <button
                    type="button"
                    data-star
                    data-on={c.flagged}
                    title={c.flagged ? $L.l2278 : $L.l3489}
                    onclick={() => star(c)}
                >
                    <i class={c.flagged ? "vp:i-[solar--star-bold]" : "vp:i-[solar--star-linear]"} />
                </button>
                {avatar(person, true)}
                <span data-row-from>
                    {names}
                    {c.count > 1 && <em data-count>{c.count}</em>}
                </span>
                <span data-row-text>
                    {r.invite && (
                        <em data-invite-chip>
                            <i class="vp:i-[solar--calendar-linear]" /> {$L.l3277}
                        </em>
                    )}
                    <b>{r.subject || $L.l3278}</b>
                    <span> — {r.preview}</span>
                    {sentView && r.messageId && m(AgentReceipts, { kind: "mail", refId: r.messageId })}
                </span>
                {r.attachments > 0 && (
                    <i data-row-clip class="vp:i-[solar--paperclip-linear]" title={`${r.attachments} ${$L.l3490}`} />
                )}
                <time title={until ? $L.l3585 : new Date(r.date).toLocaleString()}>
                    {until ? (
                        <span data-until>
                            <i class="vp:i-[solar--alarm-sleep-linear]" />{" "}
                            {new Date(until).toLocaleString([], {
                                weekday: "short",
                                hour: "numeric",
                                minute: "2-digit",
                            })}
                        </span>
                    ) : (
                        shortDate(r.date)
                    )}
                </time>
                <span data-row-actions>
                    <button
                        type="button"
                        title={role() == "archive" ? $L.l3484 : $L.l3283}
                        onclick={() => act(role() == "archive" ? "inbox" : "archive", c.uids)}
                    >
                        <i class="vp:i-[solar--archive-down-minimlistic-linear]" />
                    </button>
                    <button
                        type="button"
                        title={$L.l2810}
                        onclick={() => act(role() == "trash" ? "delete" : "trash", c.uids)}
                    >
                        <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                    </button>
                    <button
                        type="button"
                        title={c.unread ? $L.l3487 : $L.l3284}
                        onclick={() => act(c.unread ? "seen" : "unseen", c.uids)}
                    >
                        <i
                            class={
                                c.unread ? "vp:i-[solar--letter-opened-linear]" : "vp:i-[solar--letter-unread-linear]"
                            }
                        />
                    </button>
                    {role() == "snoozed" ? (
                        <button type="button" title={$L.l3586} onclick={() => act("inbox", c.uids, $L.l3587)}>
                            <i class="vp:i-[solar--inbox-linear]" />
                        </button>
                    ) : (
                        <button
                            type="button"
                            title={$L.l3588}
                            onclick={() => (s.snoozeFor = s.snoozeFor == r.uid ? 0 : r.uid)}
                        >
                            <i class="vp:i-[solar--alarm-sleep-linear]" />
                        </button>
                    )}
                </span>
                {s.snoozeFor == r.uid && snoozeMenu(c.uids)}
            </li>
        );
    };

    const list = () => {
        const items = convs();
        return (
            <section data-mail-main>
                {toolbar()}
                {tabs()}
                {briefCard()}
                {s.list == null ? (
                    <ul data-mail-skeleton>
                        {[...Array(8)].map(() => (
                            <li />
                        ))}
                    </ul>
                ) : s.listError ? (
                    <div data-collab-empty role="alert">
                        <i class="vp:i-[solar--danger-circle-bold-duotone]" />
                        <p>{s.listError}</p>
                    </div>
                ) : items.length == 0 ? (
                    <div data-collab-empty>
                        <i
                            class={
                                s.q
                                    ? "vp:i-[solar--magnifer-bold-duotone]"
                                    : role() == "snoozed"
                                      ? "vp:i-[solar--alarm-sleep-bold-duotone]"
                                      : "vp:i-[solar--inbox-line-bold-duotone]"
                            }
                        />
                        <p>{s.q ? $L.l3491 : role() == "snoozed" ? $L.l3589 : isInbox() ? $L.l3492 : $L.l3276}</p>
                    </div>
                ) : (
                    <ul data-mail-rows>{items.map(row)}</ul>
                )}
            </section>
        );
    };

    const inviteCard = (inv: Collab.Invite) => {
        const start = inv.start ? new Date(inv.start) : null,
            end = inv.end ? new Date(inv.end) : null;
        const cancelled = inv.method == "CANCEL" || inv.meetingStatus == "cancelled";
        const answer = inv.meetingId ? s.rsvp[inv.meetingId] : undefined;
        return (
            <div data-mail-invite data-cancelled={cancelled}>
                <div data-invite-date>
                    <small>{start?.toLocaleDateString([], { month: "short" })}</small>
                    <b>{start?.getDate()}</b>
                    <small>{start?.toLocaleDateString([], { weekday: "short" })}</small>
                </div>
                <div>
                    <b>{cancelled ? `${$L.l3202}: ${inv.summary}` : inv.summary}</b>
                    <p>
                        {start?.toLocaleDateString([], { weekday: "long", month: "long", day: "numeric" })} ·{" "}
                        {start?.toLocaleTimeString([], { hour: "numeric", minute: "2-digit" })}–
                        {end?.toLocaleTimeString([], { hour: "numeric", minute: "2-digit" })}
                    </p>
                    {!cancelled && (
                        <div data-invite-actions>
                            {inv.meetingId && (
                                <>
                                    <span>{$L.l3291}</span>
                                    {(
                                        [
                                            ["accepted", $L.l2759],
                                            ["tentative", $L.l3279],
                                            ["declined", $L.l2760],
                                        ] as const
                                    ).map(([v, label]) => (
                                        <button
                                            type="button"
                                            data-active={answer == v}
                                            onclick={() => respond(inv.meetingId!, v)}
                                        >
                                            {label}
                                        </button>
                                    ))}
                                </>
                            )}
                            {inv.location?.startsWith("http") && (
                                <button type="button" data-primary onclick={() => joinMeeting(inv.location!)}>
                                    <i class="vp:i-[solar--videocamera-record-bold]" /> {$L.l3209}
                                </button>
                            )}
                            <button type="button" data-link onclick={() => m.route.set("/collab/calendar")}>
                                {$L.l3493}
                            </button>
                        </div>
                    )}
                </div>
            </div>
        );
    };

    const message = (msg: Collab.Message, last: boolean) => {
        const key = `${msg.folder}/${msg.uid}`;
        const open = s.expanded.has(key);
        const fromMe = msg.from?.email == s.box?.address;
        if (!open)
            return (
                <article data-conv-msg data-folded key={key} onclick={() => (s.expanded.add(key), m.redraw())}>
                    {avatar(msg.from)}
                    <b>{fromMe ? $L.l1977 : who(msg.from)}</b>
                    <span>{snippet(msg)}</span>
                    <time>{shortDate(msg.date)}</time>
                </article>
            );
        const hasRemote = /<img[^>]+src=["']?https?:/i.test(msg.html ?? "");
        return (
            <article data-conv-msg key={key}>
                <div data-read-from onclick={() => !last && (s.expanded.delete(key), m.redraw())}>
                    {avatar(msg.from)}
                    <div>
                        <p>
                            <b>{fromMe ? myName() || $L.l1977 : who(msg.from)}</b>{" "}
                            <small>&lt;{msg.from?.email}&gt;</small>
                        </p>
                        <small>
                            {$L.l3496} {msg.to.map((a) => (a.email == s.box?.address ? $L.l1977 : who(a))).join(", ")}
                            {msg.cc.length > 0 && `, cc ${msg.cc.map(who).join(", ")}`}
                        </small>
                    </div>
                    <time>{new Date(msg.date).toLocaleString([], { dateStyle: "medium", timeStyle: "short" })}</time>
                    <span data-read-actions>
                        <button
                            type="button"
                            title={$L.l3497}
                            onclick={(e: Event) => (e.stopPropagation(), reply(msg, "reply"))}
                        >
                            <i class="vp:i-[solar--reply-linear]" />
                        </button>
                        <button
                            type="button"
                            title={$L.l3590}
                            onclick={(e: Event) => (e.stopPropagation(), reply(msg, "forward"))}
                        >
                            <i class="vp:i-[solar--forward-linear]" />
                        </button>
                    </span>
                </div>
                {msg.invite && inviteCard(msg.invite)}
                {hasRemote && !s.images.has(key) && (
                    <p data-mail-images>
                        <i class="vp:i-[solar--gallery-linear]" /> {$L.l3285}{" "}
                        <button type="button" data-link onclick={() => s.images.add(key)}>
                            {$L.l3286}
                        </button>
                    </p>
                )}
                {frame(`${key}-${s.images.has(key)}`, htmlOf(msg), s.images.has(key))}
                {msg.attachments.length > 0 && (
                    <section data-mail-attachments>
                        <h4>
                            {msg.attachments.length} {msg.attachments.length == 1 ? $L.l3498 : $L.l3490}
                        </h4>
                        <ul>
                            {msg.attachments.map((a) => (
                                <li>
                                    <span data-att-icon>
                                        <i
                                            class={
                                                /image\//.test(a.type)
                                                    ? "vp:i-[solar--gallery-bold-duotone]"
                                                    : /sheet|csv|excel/.test(a.type)
                                                      ? "vp:i-[solar--chart-square-bold-duotone]"
                                                      : "vp:i-[solar--file-text-bold-duotone]"
                                            }
                                        />
                                    </span>
                                    <b title={a.name}>{a.name}</b>
                                    <span data-att-actions>
                                        <a
                                            href={collabApi.attachmentUrl(msg.folder, msg.uid, a.index)}
                                            download={a.name}
                                            title={$L.l2036}
                                        >
                                            <i class="vp:i-[solar--download-minimalistic-linear]" />
                                        </a>
                                        <button
                                            type="button"
                                            title={$L.l3499}
                                            onclick={async () => {
                                                const out = await collabApi.saveAttachment(
                                                    msg.folder,
                                                    msg.uid,
                                                    a.index,
                                                );
                                                $U.toast.open({ type: "success", message: `${$L.l2907}: ${out.name}` });
                                            }}
                                        >
                                            <i class="vp:i-[solar--folder-with-files-linear]" />
                                        </button>
                                    </span>
                                </li>
                            ))}
                        </ul>
                    </section>
                )}
            </article>
        );
    };

    const reader = () => {
        const conv = s.conv;
        const c = convs().find((x) => x.row.uid == s.openUid);
        const r = role();
        const uids = c?.uids ?? [s.openUid];
        const last = conv?.items[conv.items.length - 1];
        const folded = conv ? conv.items.slice(0, -1).filter((x) => !s.expanded.has(`${x.folder}/${x.uid}`)).length : 0;
        return (
            <section data-mail-main data-reading>
                <div data-mail-toolbar>
                    <button type="button" title={$L.l3495} onclick={back}>
                        <i class="vp:i-[solar--arrow-left-linear]" />
                    </button>
                    <span data-sep />
                    <button
                        type="button"
                        title={r == "archive" ? $L.l3484 : $L.l3485}
                        onclick={() => act(r == "archive" ? "inbox" : "archive", uids)}
                    >
                        <i class="vp:i-[solar--archive-down-minimlistic-linear]" />
                    </button>
                    <button
                        type="button"
                        title={r == "trash" ? $L.l2433 : $L.l3486}
                        onclick={() => act(r == "trash" ? "delete" : "trash", uids)}
                    >
                        <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                    </button>
                    <button type="button" title={$L.l3284} onclick={() => (act("unseen", uids), back())}>
                        <i class="vp:i-[solar--letter-unread-linear]" />
                    </button>
                    {r == "snoozed" ? (
                        <button type="button" title={$L.l3591} onclick={() => act("inbox", uids, $L.l3587)}>
                            <i class="vp:i-[solar--inbox-linear]" />
                        </button>
                    ) : (
                        <span data-snooze-wrap>
                            <button
                                type="button"
                                title={$L.l3584}
                                onclick={() => (s.snoozeFor = s.snoozeFor == -2 ? 0 : -2)}
                            >
                                <i class="vp:i-[solar--alarm-sleep-linear]" />
                            </button>
                            {s.snoozeFor == -2 && snoozeMenu(uids)}
                        </span>
                    )}
                    <span data-spacer />
                    {c && (
                        <small>
                            {convs().findIndex((x) => x.row.uid == c.row.uid) + 1 + s.page * 50} {$L.l2662} {s.total}
                        </small>
                    )}
                </div>
                {!conv ? (
                    <p data-collab-empty>
                        <span data-spinner />
                    </p>
                ) : (
                    <article data-mail-read>
                        <header>
                            <h1>{last?.subject || $L.l3278}</h1>
                            {conv.items.length > 1 && (
                                <em data-conv-count>
                                    {conv.items.length} {$L.l3373}
                                </em>
                            )}
                            {c && (
                                <button type="button" data-star data-on={c.flagged} onclick={() => star(c)}>
                                    <i class={c.flagged ? "vp:i-[solar--star-bold]" : "vp:i-[solar--star-linear]"} />
                                </button>
                            )}
                        </header>
                        <div data-conv>
                            {conv.items.map((msg, i) => {
                                const isLast = i == conv.items.length - 1;
                                // Gmail folds a long run of read messages into one "N older messages" line
                                if (folded >= 3 && i > 0 && !isLast && !s.expanded.has(`${msg.folder}/${msg.uid}`)) {
                                    if (i == 1)
                                        return (
                                            <button
                                                type="button"
                                                data-older
                                                key="older"
                                                onclick={() =>
                                                    conv.items.forEach((x) => s.expanded.add(`${x.folder}/${x.uid}`))
                                                }
                                            >
                                                {folded - 1} {$L.l3592}
                                            </button>
                                        );
                                    return null;
                                }
                                return message(msg, isLast);
                            })
                            // keyed children can't have holes: drop the folded ones (else the thread never draws)
                            .filter(Boolean)}
                        </div>
                        {last &&
                            Array.isArray(s.ideas[`${last.folder}/${last.uid}`]) &&
                            (s.ideas[`${last.folder}/${last.uid}`] as Array<any>).length > 0 && (
                                <div data-reply-ideas>
                                    <i class="vp:i-[solar--magic-stick-3-linear]" />
                                    {(
                                        s.ideas[`${last.folder}/${last.uid}`] as Array<{
                                            label: string;
                                            prompt: string;
                                        }>
                                    ).map((x) => (
                                        <button
                                            type="button"
                                            title={x.prompt}
                                            onclick={() => reply(last, "reply", x.prompt)}
                                        >
                                            {x.label}
                                        </button>
                                    ))}
                                </div>
                            )}
                        {last && s.ideas[`${last.folder}/${last.uid}`] == "loading" && (
                            <div data-reply-ideas data-loading>
                                <i class="vp:i-[solar--magic-stick-3-linear]" />
                                <span />
                                <span />
                                <span />
                            </div>
                        )}
                        {last && (
                            <div data-reply-bar>
                                <button type="button" onclick={() => reply(last, "reply")}>
                                    <i class="vp:i-[solar--reply-linear]" /> {$L.l3260}
                                </button>
                                {last.to.length + last.cc.length > 1 && (
                                    <button type="button" onclick={() => reply(last, "replyAll")}>
                                        <i class="vp:i-[solar--reply-2-linear]" /> {$L.l3282}
                                    </button>
                                )}
                                <button type="button" onclick={() => reply(last, "forward")}>
                                    <i class="vp:i-[solar--forward-linear]" /> {$L.l3259}
                                </button>
                                <button type="button" onclick={() => toMeeting(last, plainOf(last).slice(0, 600))}>
                                    <i class="vp:i-[solar--calendar-add-linear]" /> {tx("Turn into a meeting")}
                                </button>
                            </div>
                        )}
                    </article>
                )}
            </section>
        );
    };

    let poll: number | undefined, offMail: (() => void) | undefined;
    /** New mail: unread counts at once; the list too unless a message is open (it refreshes when that closes) */
    const arrived = () => {
        if (!s.box?.address) return;
        loadFolders();
        if (!s.openUid && s.page == 0 && !s.q) loadList(true);
    };
    const outside = (e: MouseEvent) => {
        if (
            s.snoozeFor &&
            !(e.target as HTMLElement).closest("[data-snooze-menu], [data-snooze-wrap], [data-row-actions]")
        )
            ((s.snoozeFor = 0), m.redraw());
    };
    return {
        oninit: () => {
            loadBox();
            collabApi.people().then((p) => (composer.people = p));
            // pushed the moment mail is delivered to this mailbox; polling stays as a fallback
            offMail = collabLive.listen("collabMail", arrived);
            poll = window.setInterval(() => !document.hidden && arrived(), 20000);
            document.addEventListener("keydown", keys);
            document.addEventListener("mousedown", outside);
        },
        onremove: () => (
            clearInterval(poll),
            offMail?.(),
            document.removeEventListener("keydown", keys),
            document.removeEventListener("mousedown", outside)
        ),
        view: () => {
            if (s.box === undefined)
                return (
                    <div data-collab-app="mail">
                        <p data-collab-empty>
                            <span data-spinner />
                        </p>
                    </div>
                );
            if (s.box === null)
                return (
                    <div data-collab-app="mail">
                        <div data-collab-empty>
                            <i class="vp:i-[solar--danger-circle-bold-duotone]" />
                            <p>{s.error}</p>
                        </div>
                    </div>
                );
            if (!s.box.address) return <div data-collab-app="mail">{setup()}</div>;
            return (
                <div data-collab-app="mail">
                    <header data-mail-search-bar>
                        <label data-mail-search>
                            <i class="vp:i-[solar--magnifer-linear]" />
                            <input
                                type="search"
                                placeholder={$L.l3274}
                                value={s.q}
                                oncreate={({ dom }) => (searchBox = dom as HTMLInputElement)}
                                oninput={(e: Event) => (s.q = (e.target as HTMLInputElement).value)}
                                onkeydown={(e: KeyboardEvent) => {
                                    if (e.key == "Enter") ((s.page = 0), (s.openUid = 0), (s.conv = null), loadList());
                                    if (e.key == "Escape")
                                        ((s.q = ""), loadList(), (e.target as HTMLInputElement).blur());
                                }}
                            />
                            {s.q && (
                                <button
                                    type="button"
                                    data-plain
                                    title={$L.l1101}
                                    onclick={() => ((s.q = ""), loadList())}
                                >
                                    <i class="vp:i-[solar--close-circle-linear]" />
                                </button>
                            )}
                        </label>
                        <small data-kbd-hint title={$L.l3593}>
                            <i class="vp:i-[solar--keyboard-linear]" /> {$L.l3501}
                        </small>
                    </header>
                    <div data-mail-body-wrap>
                        {nav()}
                        {s.navOpen && <div data-nav-scrim onclick={() => (s.navOpen = false)} />}
                        {s.openUid ? reader() : list()}
                    </div>
                </div>
            );
        },
    };
};
