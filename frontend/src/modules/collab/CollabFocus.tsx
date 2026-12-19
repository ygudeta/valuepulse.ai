import m from "mithril";
import { $U } from "@core/utilities";
import type { Collab } from "./collab";

/**
 * Chat focus: status, Do not disturb, how loud each conversation is, stars and sidebar sections. Everything is kept
 * on the server for the signed-in person, so it follows them to every browser.
 */

const tx = (s: string) => s;
const q = <T,>(method: string, url: string, body?: object) =>
    $U.http.query<T>({ method, url, ...(body ? { body } : {}), background: true } as any);
const fail = (e: any) => $U.toast.open({ type: "error", message: e?.message || tx("Something went wrong.") });

export type Level = "all" | "mentions" | "muted";
export type PersonStatus = {
    userId: number;
    emoji?: string | null;
    text?: string | null;
    until?: string | null;
    dnd: boolean;
    dndUntil?: string | null;
    meeting: boolean;
};
export type Section = { id: number; name: string; collapsed: boolean; channels: Array<string> };
type Mine = {
    status: PersonStatus;
    emoji?: string | null;
    text?: string | null;
    dnd: boolean;
    calendarStatus: boolean;
    levels: Record<string, Level>;
    stars: Array<string>;
    sections: Array<Section>;
};

const timeOf = (iso: string) => new Date(iso).toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
const untilWords = (iso?: string | null) => {
    if (!iso) return tx("until they turn it off");
    const d = new Date(iso);
    const today = new Date().toDateString() == d.toDateString();
    return `${tx("until")} ${today ? timeOf(iso) : `${d.toLocaleDateString([], { weekday: "short" })} ${timeOf(iso)}`}`;
};

export const levelRule: Record<Level, [string, string]> = {
    all: [tx("All messages"), tx("Every new message can notify you.")],
    mentions: [tx("Mentions only"), tx("Only messages that mention you notify you.")],
    muted: [tx("Muted"), tx("No notifications and no count, but a mention of you is always marked.")],
};

export const focus = {
    loaded: false,
    mine: null as Mine | null,
    statuses: new Map<number, PersonStatus>(),
    dialog: false,
    async refresh() {
        try {
            const [mine, list] = await Promise.all([
                q<Mine>("GET", "/collab/chat/focus"),
                q<Array<PersonStatus>>("GET", "/collab/chat/status"),
            ]);
            focus.mine = mine;
            focus.statuses = new Map(list.map((x) => [x.userId, x]));
        } catch {
            /* what is shown stays as it was */
        }
        focus.loaded = true;
        m.redraw();
    },
    /** a status that has run out is gone from the screen without a reload */
    live(userId: number): PersonStatus | null {
        const s = focus.statuses.get(userId);
        if (!s) return null;
        const now = Date.now();
        const gone = s.until && new Date(s.until).getTime() <= now;
        const dnd = s.dnd && (!s.dndUntil || new Date(s.dndUntil).getTime() > now);
        if ((gone || (!s.emoji && !s.text)) && !dnd) return null;
        return { ...s, emoji: gone ? null : s.emoji, text: gone ? null : s.text, dnd };
    },
    isDnd(): boolean {
        return !!focus.mineLive()?.dnd;
    },
    mineLive(): PersonStatus | null {
        return focus.mine ? focus.live(focus.mine.status.userId) : null;
    },
    level: (channelId: string): Level => focus.mine?.levels[channelId] ?? "all",
    isStarred: (channelId: string) => !!focus.mine?.stars.includes(channelId),
    sectionOf: (channelId: string) => focus.mine?.sections.find((s) => s.channels.includes(channelId)),
    /** the one rule for noise, the same as the server's: Do not disturb silences everything; otherwise only mentions get through a muted or mentions-only conversation */
    silent: (channelId: string, isMention: boolean) =>
        focus.isDnd() || (focus.level(channelId) != "all" && !isMention),
    /** the badge a person's status makes beside their name */
    badge(userId: number) {
        const s = focus.live(userId);
        if (!s || (!s.emoji && !s.text && !s.dnd)) return null;
        const label = [s.emoji, s.text, s.dnd ? tx("Do not disturb") : ""].filter(Boolean).join(" ");
        return (
            <span data-status-badge data-meeting={s.meeting} title={label} class="vp:ml-1 vp:text-xs vp:font-normal vp:opacity-80">
                {s.emoji && <span aria-hidden="true">{s.emoji}</span>}
                {s.text && <span data-status-text> {s.text}</span>}
                {s.dnd && (
                    <span data-dnd-badge title={tx("Do not disturb")} aria-label={tx("Do not disturb")}>
                        {" "}
                        🔕
                    </span>
                )}
            </span>
        );
    },
    /** a line for plain-text places (pickers) */
    line(userId: number) {
        const s = focus.live(userId);
        if (!s) return "";
        return [s.emoji, s.text, s.dnd ? "🔕" : ""].filter(Boolean).join(" ");
    },
    /** the banner a sender sees when the other person in a direct message is not to be disturbed */
    banner(otherId: number, name: string) {
        const s = focus.live(otherId);
        if (!s?.dnd) return null;
        return (
            <div data-dnd-banner role="status" class="vp:mx-3 vp:mb-1 vp:rounded-lg vp:bg-base-200 vp:px-3 vp:py-2 vp:text-sm">
                🔕 {name.split(" ")[0]} {tx("is not to be disturbed")} {untilWords(s.dndUntil)}.{" "}
                {tx("Your message is still delivered, without a notification.")}
            </div>
        );
    },

    async setStatus(input: { emoji: string; text: string; clearAfterMinutes: number | null; dnd: boolean; dndMinutes: number | null }) {
        await q("PUT", "/collab/chat/focus/status", input);
        await focus.refresh();
    },
    async clearStatus() {
        await q("DELETE", "/collab/chat/focus/status");
        await focus.refresh();
    },
    async setCalendar(on: boolean) {
        await q("PUT", "/collab/chat/focus/calendar-status", { on });
        await focus.refresh();
    },
    async setLevel(channelId: string, level: Level) {
        try {
            await q("PUT", `/collab/chat/channels/${channelId}/level`, { level });
            if (focus.mine) {
                if (level == "all") delete focus.mine.levels[channelId];
                else focus.mine.levels[channelId] = level;
            }
        } catch (e) {
            fail(e);
        }
        m.redraw();
    },
    async setStar(channelId: string, on: boolean) {
        try {
            await q("PUT", `/collab/chat/channels/${channelId}/star`, { on });
            if (focus.mine) focus.mine.stars = on ? [...focus.mine.stars, channelId] : focus.mine.stars.filter((x) => x != channelId);
        } catch (e) {
            fail(e);
        }
        m.redraw();
    },
    async createSection(name: string) {
        try {
            const s = await q<Section>("POST", "/collab/chat/sections", { name });
            focus.mine?.sections.push(s);
            return s;
        } catch (e) {
            fail(e);
            return null;
        } finally {
            m.redraw();
        }
    },
    async collapse(section: Section, collapsed: boolean) {
        section.collapsed = collapsed;
        m.redraw();
        try {
            await q("PUT", `/collab/chat/sections/${section.id}/collapsed`, { on: collapsed });
        } catch (e) {
            fail(e);
        }
    },
    async removeSection(section: Section) {
        try {
            await q("DELETE", `/collab/chat/sections/${section.id}`);
            if (focus.mine) focus.mine.sections = focus.mine.sections.filter((x) => x.id != section.id);
        } catch (e) {
            fail(e);
        }
        m.redraw();
    },
    async move(channelId: string, sectionId: number | null) {
        try {
            await q("PUT", `/collab/chat/channels/${channelId}/section`, { sectionId });
            if (focus.mine) {
                focus.mine.sections.forEach((s) => (s.channels = s.channels.filter((x) => x != channelId)));
                if (sectionId != null) focus.mine.sections.find((s) => s.id == sectionId)?.channels.push(channelId);
            }
        } catch (e) {
            fail(e);
        }
        m.redraw();
    },
};

// ---- the status card (avatar menu > Set status) ----

const EMOJI = ["💬", "📅", "🏠", "🚌", "🤒", "🌴", "🎯", "☕"];
const minutesToTomorrow = () => {
    const t = new Date();
    t.setDate(t.getDate() + 1);
    t.setHours(9, 0, 0, 0);
    return Math.max(1, Math.round((t.getTime() - Date.now()) / 60000));
};
const minutesToEndOfDay = () => {
    const t = new Date();
    t.setHours(23, 59, 0, 0);
    return Math.max(1, Math.round((t.getTime() - Date.now()) / 60000));
};

export const StatusButton: m.ClosureComponent = () => ({
    view: () => {
        const me = focus.mineLive();
        return (
            <button
                type="button"
                data-status-btn
                class="vp:btn vp:btn-sm vp:btn-ghost vp:w-full vp:justify-start"
                onclick={() => (focus.dialog = true)}
            >
                <span aria-hidden="true">{me?.emoji || "🙂"}</span>
                <span class="vp:truncate">{me?.text || (me?.dnd ? tx("Do not disturb") : tx("Set status"))}</span>
                {me?.dnd && <span aria-hidden="true">🔕</span>}
            </button>
        );
    },
});

export const StatusDialog: m.ClosureComponent = () => {
    const f = { emoji: "", text: "", clear: "never", dnd: false, dndFor: "off", busy: false, loadedFor: null as Mine | null };
    const minutes = (k: string) => (k == "30" ? 30 : k == "60" ? 60 : k == "240" ? 240 : k == "120" ? 120 : k == "today" ? minutesToEndOfDay() : k == "tomorrow" ? minutesToTomorrow() : null);
    return {
        view: () => {
            if (!focus.dialog || !focus.mine) return null;
            if (f.loadedFor !== focus.mine || f.loadedFor == null) {
                f.loadedFor = focus.mine;
                f.emoji = focus.mine.emoji ?? "";
                f.text = focus.mine.text ?? "";
                f.dnd = focus.mine.dnd;
            }
            const close = () => ((focus.dialog = false), (f.loadedFor = null), m.redraw());
            const save = async () => {
                f.busy = true;
                try {
                    await focus.setStatus({
                        emoji: f.emoji,
                        text: f.text,
                        clearAfterMinutes: minutes(f.clear),
                        dnd: f.dnd,
                        dndMinutes: f.dnd ? minutes(f.dndFor) : null,
                    });
                    close();
                } catch (e) {
                    fail(e);
                }
                f.busy = false;
            };
            return (
                <div
                    data-status-dialog
                    role="dialog"
                    aria-modal="true"
                    aria-label={tx("Set status")}
                    class="vp:fixed vp:inset-0 vp:z-50 vp:flex vp:items-center vp:justify-center vp:bg-black/40"
                    onkeydown={(e: KeyboardEvent) => void (e.key == "Escape" && close())}
                >
                    <form
                        class="vp:w-96 vp:max-w-full vp:space-y-3 vp:rounded-xl vp:bg-base-100 vp:p-4 vp:shadow-xl"
                        onsubmit={(e: Event) => (e.preventDefault(), void save())}
                    >
                        <h3 class="vp:text-lg vp:font-semibold">{tx("Set status")}</h3>
                        <div class="vp:flex vp:flex-wrap vp:gap-1" role="group" aria-label={tx("Emoji")}>
                            {EMOJI.map((e) => (
                                <button
                                    type="button"
                                    data-status-emoji-pick
                                    class={`vp:btn vp:btn-sm ${f.emoji == e ? "vp:btn-primary" : "vp:btn-ghost"}`}
                                    aria-pressed={f.emoji == e}
                                    onclick={() => (f.emoji = e)}
                                >
                                    {e}
                                </button>
                            ))}
                        </div>
                        <div class="vp:flex vp:gap-2">
                            <input
                                data-status-emoji
                                class="vp:input vp:input-bordered vp:w-16"
                                aria-label={tx("Emoji")}
                                maxlength={8}
                                value={f.emoji}
                                oninput={(e: Event) => (f.emoji = (e.target as HTMLInputElement).value)}
                            />
                            <input
                                data-status-text
                                class="vp:input vp:input-bordered vp:flex-1"
                                aria-label={tx("Status text")}
                                placeholder={tx("What are you up to?")}
                                maxlength={100}
                                value={f.text}
                                oninput={(e: Event) => (f.text = (e.target as HTMLInputElement).value)}
                            />
                        </div>
                        <label class="vp:flex vp:items-center vp:justify-between vp:gap-2 vp:text-sm">
                            {tx("Clear after")}
                            <select
                                data-status-clear
                                class="vp:select vp:select-bordered vp:select-sm"
                                value={f.clear}
                                onchange={(e: Event) => (f.clear = (e.target as HTMLSelectElement).value)}
                            >
                                <option value="never">{tx("Don't clear")}</option>
                                <option value="30">{tx("30 minutes")}</option>
                                <option value="60">{tx("1 hour")}</option>
                                <option value="240">{tx("4 hours")}</option>
                                <option value="today">{tx("Today")}</option>
                            </select>
                        </label>
                        <label class="vp:flex vp:items-center vp:gap-2 vp:text-sm">
                            <input
                                data-status-dnd
                                type="checkbox"
                                role="switch"
                                class="vp:toggle vp:toggle-sm"
                                checked={f.dnd}
                                onchange={(e: Event) => (f.dnd = (e.target as HTMLInputElement).checked)}
                            />
                            {tx("Do not disturb")}
                        </label>
                        {f.dnd && (
                            <label class="vp:flex vp:items-center vp:justify-between vp:gap-2 vp:text-sm">
                                {tx("Do not disturb for")}
                                <select
                                    data-status-dnd-for
                                    class="vp:select vp:select-bordered vp:select-sm"
                                    value={f.dndFor}
                                    onchange={(e: Event) => (f.dndFor = (e.target as HTMLSelectElement).value)}
                                >
                                    <option value="30">{tx("30 minutes")}</option>
                                    <option value="60">{tx("1 hour")}</option>
                                    <option value="120">{tx("2 hours")}</option>
                                    <option value="tomorrow">{tx("Until tomorrow 9:00")}</option>
                                    <option value="off">{tx("Until I turn it off")}</option>
                                </select>
                            </label>
                        )}
                        <p class="vp:text-xs vp:opacity-70">
                            {tx("People who message you see you are not to be disturbed. Messages still arrive; they just don't notify you, and a mention is always marked.")}
                        </p>
                        <label class="vp:flex vp:items-center vp:gap-2 vp:text-sm" data-calendar-status>
                            <input
                                data-calendar-status-switch
                                type="checkbox"
                                role="switch"
                                class="vp:toggle vp:toggle-sm"
                                checked={focus.mine.calendarStatus}
                                onchange={(e: Event) => void focus.setCalendar((e.target as HTMLInputElement).checked).catch(fail)}
                            />
                            {tx("Show “In a meeting” while a calendar event is running (never its title)")}
                        </label>
                        <div class="vp:flex vp:justify-end vp:gap-2">
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={close}>
                                {tx("Cancel")}
                            </button>
                            <button
                                type="button"
                                data-status-clear-btn
                                class="vp:btn vp:btn-sm"
                                onclick={async () => {
                                    try {
                                        await focus.clearStatus();
                                        close();
                                    } catch (e) {
                                        fail(e);
                                    }
                                }}
                            >
                                {tx("Clear status")}
                            </button>
                            <button type="submit" data-status-save class="vp:btn vp:btn-sm vp:btn-primary" disabled={f.busy}>
                                {tx("Save")}
                            </button>
                        </div>
                    </form>
                </div>
            );
        },
    };
};

// ---- the channel menu: level, star, section ----

export const ChannelMenu: m.ClosureComponent<{ channelId: string }> = () => {
    let open = false;
    return {
        view: ({ attrs: { channelId } }) => {
            const level = focus.level(channelId);
            const starred = focus.isStarred(channelId);
            const sections = focus.mine?.sections ?? [];
            const here = focus.sectionOf(channelId);
            return (
                <span class="vp:relative" onkeydown={(e: KeyboardEvent) => void (e.key == "Escape" && open && ((open = false), m.redraw()))}>
                    <button
                        type="button"
                        data-channel-menu-btn
                        class="vp:btn vp:btn-sm vp:btn-ghost"
                        aria-haspopup="menu"
                        aria-expanded={open}
                        title={tx("Notifications, star and section")}
                        onclick={() => (open = !open)}
                    >
                        <span aria-hidden="true">{starred ? "★" : "☆"}</span>
                        {level == "muted" ? "🔕" : level == "mentions" ? "@" : "🔔"}
                    </button>
                    {open && (
                        <div
                            role="menu"
                            data-channel-menu
                            class="vp:absolute vp:right-0 vp:top-full vp:z-40 vp:mt-1 vp:w-72 vp:rounded-lg vp:border vp:border-base-300 vp:bg-base-100 vp:p-2 vp:shadow-lg"
                        >
                            <div role="radiogroup" aria-label={tx("Notifications")}>
                                {(Object.keys(levelRule) as Array<Level>).map((l) => (
                                    <button
                                        type="button"
                                        role="menuitemradio"
                                        aria-checked={level == l}
                                        data-level={l}
                                        data-plain
                                        class="vp:block vp:h-auto vp:w-full vp:rounded vp:px-2 vp:py-1 vp:text-left hover:vp:bg-base-200"
                                        onclick={() => focus.setLevel(channelId, l)}
                                    >
                                        <b>
                                            {level == l ? "✓ " : ""}
                                            {levelRule[l][0]}
                                        </b>
                                        <small class="vp:block vp:opacity-70">{levelRule[l][1]}</small>
                                    </button>
                                ))}
                            </div>
                            <hr class="vp:my-1" />
                            <button
                                type="button"
                                role="menuitem"
                                data-star-toggle
                                data-plain
                                class="vp:block vp:h-auto vp:w-full vp:rounded vp:px-2 vp:py-1 vp:text-left hover:vp:bg-base-200"
                                onclick={() => focus.setStar(channelId, !starred)}
                            >
                                {starred ? tx("★ Unstar") : tx("☆ Star")}
                            </button>
                            <label class="vp:block vp:px-2 vp:py-1 vp:text-sm">
                                {tx("Section")}
                                <select
                                    data-section-pick
                                    class="vp:select vp:select-bordered vp:select-sm vp:w-full"
                                    value={String(here?.id ?? "")}
                                    onchange={(e: Event) => {
                                        const v = (e.target as HTMLSelectElement).value;
                                        void focus.move(channelId, v ? Number(v) : null);
                                    }}
                                >
                                    <option value="">{tx("None")}</option>
                                    {sections.map((s) => (
                                        <option value={String(s.id)} selected={here?.id == s.id}>
                                            {s.name}
                                        </option>
                                    ))}
                                </select>
                            </label>
                            <button
                                type="button"
                                role="menuitem"
                                data-section-new
                                data-plain
                                class="vp:block vp:h-auto vp:w-full vp:rounded vp:px-2 vp:py-1 vp:text-left hover:vp:bg-base-200"
                                onclick={async () => {
                                    const name = prompt(tx("Name the new section"));
                                    if (!name?.trim()) return;
                                    const s = await focus.createSection(name.trim());
                                    if (s) await focus.move(channelId, s.id);
                                }}
                            >
                                {tx("+ New section…")}
                            </button>
                        </div>
                    )}
                </span>
            );
        },
    };
};

// ---- Unreads: every unread conversation in one scroll ----

const noisy = (c: Collab.Channel) => {
    const l = focus.level(c.id);
    // a muted or mentions-only conversation shows up only for a mention; a direct message counts every message
    return l == "all" ? c.unread > 0 || c.mentions > 0 : c.mentions > 0;
};
export const unreadChannels = (channels: Array<Collab.Channel>) => channels.filter(noisy);

interface UnreadsAttrs {
    channels: Array<Collab.Channel>;
    onOpen: (c: Collab.Channel) => void;
    onMarkRead: (c: Collab.Channel) => void;
}

export const UnreadsPanel: m.ClosureComponent<UnreadsAttrs> = () => {
    let cursor = 0;
    return {
        view: ({ attrs }) => {
            const all = unreadChannels(attrs.channels);
            const groups: Array<{ name: string; items: Array<Collab.Channel> }> = [];
            const taken = new Set<string>();
            const add = (name: string, ids: (c: Collab.Channel) => boolean) => {
                const items = all.filter((c) => !taken.has(c.id) && ids(c));
                items.forEach((c) => taken.add(c.id));
                if (items.length) groups.push({ name, items });
            };
            add(tx("Starred"), (c) => focus.isStarred(c.id));
            for (const s of focus.mine?.sections ?? []) add(s.name, (c) => s.channels.includes(c.id));
            add(tx("Channels"), (c) => c.kind == "channel");
            add(tx("Direct messages"), (c) => c.kind == "dm");
            add(tx("Meetings"), () => true);
            const flat = groups.flatMap((g) => g.items);
            if (cursor >= flat.length) cursor = Math.max(0, flat.length - 1);
            const markRead = (c: Collab.Channel) => attrs.onMarkRead(c);
            return (
                <main
                    data-chat-main
                    data-unreads-panel
                    tabindex={0}
                    aria-label={tx("Unreads")}
                    oncreate={({ dom }) => (dom as HTMLElement).focus()}
                    onkeydown={(e: KeyboardEvent) => {
                        const t = e.target as HTMLElement;
                        if (/^(INPUT|TEXTAREA|SELECT)$/.test(t.tagName)) return;
                        const k = e.key.toLowerCase();
                        if (k == "j") (e.preventDefault(), (cursor = Math.min(flat.length - 1, cursor + 1)));
                        else if (k == "k") (e.preventDefault(), (cursor = Math.max(0, cursor - 1)));
                        else if (k == "e" && flat[cursor]) (e.preventDefault(), markRead(flat[cursor]!));
                        else if (k == "enter" && flat[cursor] && t.tagName != "BUTTON") (e.preventDefault(), attrs.onOpen(flat[cursor]!));
                        else return;
                        m.redraw();
                        requestAnimationFrame(() => document.querySelector("[data-unread-row][data-current='true']")?.scrollIntoView({ block: "nearest" }));
                    }}
                >
                    <header>
                        <div>
                            <h3>{tx("Unreads")}</h3>
                            <small>{tx("J and K move, E marks read, Enter opens.")}</small>
                        </div>
                    </header>
                    <div class="vp:overflow-y-auto vp:p-3" data-unreads-list>
                        {flat.length == 0 ? (
                            <div data-collab-empty>
                                <p>{tx("You're all caught up.")}</p>
                            </div>
                        ) : (
                            groups.map((g) => (
                                <section>
                                    <h4 class="vp:mt-2 vp:text-xs vp:font-semibold vp:uppercase vp:opacity-60">{g.name}</h4>
                                    {g.items.map((c) => (
                                        <div
                                            data-unread-row
                                            data-current={flat[cursor]?.id == c.id}
                                            class={`vp:flex vp:items-center vp:gap-2 vp:rounded-lg vp:border vp:p-2 vp:my-1 ${flat[cursor]?.id == c.id ? "vp:border-primary" : "vp:border-base-300"}`}
                                        >
                                            <button type="button" class="vp:flex-1 vp:text-left" onclick={() => attrs.onOpen(c)}>
                                                <b>{c.kind == "channel" ? `#${c.name}` : c.name}</b>{" "}
                                                {c.mentions > 0 ? (
                                                    <span data-mention-count class="vp:badge vp:badge-error vp:badge-sm">
                                                        {c.mentions} {c.mentions == 1 ? tx("mention") : tx("mentions")}
                                                    </span>
                                                ) : (
                                                    <span class="vp:badge vp:badge-sm">
                                                        {c.unread} {tx("unread")}
                                                    </span>
                                                )}
                                            </button>
                                            <button type="button" data-mark-read class="vp:btn vp:btn-xs" onclick={() => markRead(c)}>
                                                {tx("Mark read")}
                                            </button>
                                        </div>
                                    ))}
                                </section>
                            ))
                        )}
                    </div>
                </main>
            );
        },
    };
};
