import m from "mithril";
import { $U } from "@core/utilities";
import type { Collab } from "./collab";
import { chatWork, openCreateFromMessage } from "./CollabWorkItems";

/**
 * Chat follow-ups: save for later, reminders, mark unread, scheduled messages and drafts that follow the person to
 * another browser. Everything here is private to the signed-in person (the API scopes by user).
 */

const tx = (s: string) => s;
const q = <T,>(method: string, url: string, body?: object) =>
    $U.http.query<T>({ method, url, ...(body ? { body } : {}), background: true } as any);
const zone = () => Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
const plain = (t: string) => t.replace(/@\[([^\]]+)\]\((?:user|product):\d+\)/g, "@$1");
const fail = (e: any) => $U.toast.open({ type: "error", message: e?.message || tx("Something went wrong.") });
const ok = (message: string) => $U.toast.open({ type: "success", message });
/** value for a datetime-local input, in the person's own zone */
const localInput = (d: Date) => new Date(d.getTime() - d.getTimezoneOffset() * 60000).toISOString().slice(0, 16);

export type LaterItem = {
    id: number;
    kind: "saved" | "reminder";
    status: string;
    messageId: number;
    channelId: string;
    channelName: string;
    dueAt?: string | null;
    label?: string | null;
    accessible: boolean;
    note?: string | null;
    message?: Collab.ChatMessage | null;
};
export type ScheduledItem = {
    id: number;
    channelId: string;
    channelName: string;
    body: string;
    sendAt: string;
    label: string;
    timeZone?: string | null;
};
type Draft = { channelId: string; body: string; reason?: string | null };
type Mark = { channelId: string; drafts: number; scheduled: number };

/** what the chat page shows: which messages are saved, channels with a draft or scheduled message, drafts */
export const follow = {
    loaded: false,
    later: [] as Array<LaterItem>,
    drafts: new Map<string, Draft>(),
    marks: new Map<string, Mark>(),
    isSaved: (id: number) => follow.later.some((x) => x.messageId == id),
    marked: (channelId: string) => follow.marks.has(channelId),
    async refresh() {
        try {
            const [later, drafts] = await Promise.all([
                q<{ items: Array<LaterItem> }>("GET", "/collab/chat/later"),
                q<{ drafts: Array<Draft>; marks: Array<Mark> }>("GET", "/collab/chat/drafts"),
            ]);
            follow.later = later.items;
            follow.drafts = new Map(drafts.drafts.map((d) => [d.channelId, d]));
            follow.marks = new Map(drafts.marks.map((x) => [x.channelId, x]));
        } catch {
            /* the lists stay as they were */
        }
        follow.loaded = true;
        m.redraw();
    },
    async saveDraft(channelId: string, body: string) {
        try {
            await q("PUT", `/collab/chat/channels/${channelId}/draft`, { body });
            const had = follow.marks.get(channelId);
            if (body.trim()) {
                follow.drafts.set(channelId, { channelId, body });
                follow.marks.set(channelId, { channelId, drafts: 1, scheduled: had?.scheduled ?? 0 });
            } else {
                follow.drafts.delete(channelId);
                if (had && had.scheduled > 0) follow.marks.set(channelId, { ...had, drafts: 0 });
                else follow.marks.delete(channelId);
            }
            m.redraw();
        } catch {
            /* a failed autosave is retried on the next keystroke */
        }
    },
};

const PRESETS: Array<[string, string]> = [
    ["1h", tx("In 1 hour")],
    ["tomorrow", tx("Tomorrow 9:00")],
    ["nextweek", tx("Next week (Monday 9:00)")],
];

// ---- a small menu that works from the keyboard: Enter/Space opens, Tab moves, Escape closes and returns focus ----

interface TimePickAttrs {
    presets: Array<[string, string]>;
    custom: string;
    onPick: (preset: string, at?: string) => void;
    onClose: () => void;
}

const TimePick: m.ClosureComponent<TimePickAttrs> = () => {
    let picking = false;
    let value = "";
    return {
        view: ({ attrs }) => (
            <div role="group" aria-label={attrs.custom}>
                {attrs.presets.map(([k, label]) => (
                    <button type="button" role="menuitem" class="vp:block vp:w-full vp:rounded vp:px-3 vp:py-2 vp:text-left vp:text-sm vp:hover:bg-base-200" onclick={() => attrs.onPick(k)}>
                        {label}
                    </button>
                ))}
                {!picking ? (
                    <button type="button" role="menuitem" class="vp:block vp:w-full vp:rounded vp:px-3 vp:py-2 vp:text-left vp:text-sm vp:hover:bg-base-200" onclick={() => ((picking = true), (value = localInput(new Date(Date.now() + 3600000))))}>
                        {tx("Pick a time")}
                    </button>
                ) : (
                    <div class="vp:flex vp:flex-col vp:gap-2 vp:p-2">
                        <label class="vp:text-xs">
                            {tx("Date and time")} ({zone()})
                            <input
                                type="datetime-local"
                                class="vp:input vp:input-sm vp:mt-1 vp:w-full"
                                value={value}
                                min={localInput(new Date())}
                                oninput={(e: Event) => (value = (e.target as HTMLInputElement).value)}
                            />
                        </label>
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            disabled={!value}
                            onclick={() => attrs.onPick("custom", new Date(value).toISOString())}
                        >
                            {tx("Confirm")}
                        </button>
                    </div>
                )}
            </div>
        ),
    };
};

// ---- message "More actions" ----

interface MoreAttrs {
    msg: Collab.ChatMessage;
    channelId?: string;
    onUnread: (res: { channelId: string; unread: number; lastReadAt: string }) => void;
}

export const MoreActions: m.ClosureComponent<MoreAttrs> = () => {
    let open = false;
    let reminding = false;
    let up = false;
    let button: HTMLElement | null = null;
    const close = (refocus = true) => {
        open = reminding = false;
        if (refocus) button?.focus();
        m.redraw();
    };
    return {
        view: ({ attrs: { msg, onUnread, channelId } }) => {
            const saved = follow.later.find((x) => x.messageId == msg.id && x.kind == "saved");
            const item = "vp:block vp:w-full vp:rounded vp:px-3 vp:py-2 vp:text-left vp:text-sm vp:hover:bg-base-200";
            return (
                <span class="vp:relative" onkeydown={(e: KeyboardEvent) => void (e.key == "Escape" && open && (e.stopPropagation(), close()))}>
                    <button
                        type="button"
                        data-more
                        title={tx("More actions")}
                        aria-label={tx("More actions")}
                        aria-haspopup="menu"
                        aria-expanded={open}
                        oncreate={({ dom }) => (button = dom as HTMLElement)}
                        onclick={() => {
                            open = !open;
                            reminding = false;
                            // near the bottom of the list the menu opens upward so it is not cut off
                            up = (button?.getBoundingClientRect().top ?? 0) > window.innerHeight / 2;
                        }}
                    >
                        <i class="vp:i-[solar--menu-dots-bold]" />
                    </button>
                    {open && (
                        <div
                            role="menu"
                            data-menu
                            aria-label={tx("Message actions")}
                            class={`vp:absolute vp:right-0 ${up ? "vp:bottom-full vp:mb-1" : "vp:top-full vp:mt-1"} vp:z-40 vp:w-56 vp:rounded-lg vp:border vp:border-base-300 vp:bg-base-100 vp:p-1 vp:shadow-lg`}
                            oncreate={({ dom }) => (dom.querySelector("button") as HTMLElement | null)?.focus()}
                        >
                            {!reminding ? (
                                <>
                                    <button
                                        type="button"
                                        role="menuitem"
                                        class={item}
                                        onclick={async () => {
                                            try {
                                                if (saved) {
                                                    await q("POST", `/collab/chat/later/${saved.id}/done`);
                                                    ok(tx("Removed from Later."));
                                                } else {
                                                    await q("POST", `/collab/chat/messages/${msg.id}/save`);
                                                    ok(tx("Saved for later."));
                                                }
                                                await follow.refresh();
                                            } catch (e) {
                                                fail(e);
                                            }
                                            close();
                                        }}
                                    >
                                        <i class="vp:i-[solar--bookmark-linear] vp:mr-2" />
                                        {saved ? tx("Remove from Later") : tx("Save for later")}
                                    </button>
                                    <button type="button" role="menuitem" class={item} aria-haspopup="menu" onclick={() => (reminding = true)}>
                                        <i class="vp:i-[solar--bell-linear] vp:mr-2" />
                                        {tx("Remind me…")}
                                    </button>
                                    {chatWork.canCreate && !chatWork.has(msg.id) && (
                                        <button
                                            type="button"
                                            role="menuitem"
                                            class={item}
                                            data-create-item
                                            onclick={() => {
                                                const where = channelId;
                                                close(false);
                                                void openCreateFromMessage(msg.id, () => where && chatWork.again(where, msg.id));
                                            }}
                                        >
                                            <i class="vp:i-[solar--checklist-minimalistic-linear] vp:mr-2" />
                                            {tx("Create item")}
                                        </button>
                                    )}
                                    <button
                                        type="button"
                                        role="menuitem"
                                        class={item}
                                        onclick={async () => {
                                            try {
                                                onUnread(await q("POST", `/collab/chat/messages/${msg.id}/unread`));
                                                ok(tx("Marked unread from here."));
                                            } catch (e) {
                                                fail(e);
                                            }
                                            close(false);
                                        }}
                                    >
                                        <i class="vp:i-[solar--letter-unread-linear] vp:mr-2" />
                                        {tx("Mark unread from here")}
                                    </button>
                                </>
                            ) : (
                                m(TimePick, {
                                    presets: PRESETS,
                                    custom: tx("Remind me"),
                                    onClose: () => close(),
                                    onPick: async (preset: string, at?: string) => {
                                        try {
                                            const r = await q<{ label: string }>("POST", `/collab/chat/messages/${msg.id}/remind`, { preset, at, timeZone: zone() });
                                            ok(`${tx("Reminder set for")} ${r.label}`);
                                            await follow.refresh();
                                        } catch (e) {
                                            fail(e);
                                        }
                                        close();
                                    },
                                })
                            )}
                        </div>
                    )}
                </span>
            );
        },
    };
};

// ---- composer: Send later ----

interface SendLaterAttrs {
    channelId: string;
    disabled: boolean;
    getBody: () => string;
    onScheduled: () => void;
}

export const SendLater: m.ClosureComponent<SendLaterAttrs> = () => {
    let open = false;
    let button: HTMLElement | null = null;
    const close = () => ((open = false), button?.focus(), m.redraw());
    return {
        view: ({ attrs: a }) => (
            <span class="vp:relative" onkeydown={(e: KeyboardEvent) => void (e.key == "Escape" && open && (e.stopPropagation(), close()))}>
                <button
                    type="button"
                    data-plain
                    data-send-later
                    title={tx("Send later")}
                    aria-label={tx("Send later")}
                    aria-haspopup="menu"
                    aria-expanded={open}
                    disabled={a.disabled}
                    oncreate={({ dom }) => (button = dom as HTMLElement)}
                    onclick={() => (open = !open)}
                >
                    <i class="vp:i-[solar--clock-circle-linear]" />
                </button>
                {open && (
                    <div
                        role="menu"
                        data-menu
                        aria-label={tx("Send later")}
                        class="vp:absolute vp:bottom-full vp:right-0 vp:z-40 vp:mb-1 vp:w-60 vp:rounded-lg vp:border vp:border-base-300 vp:bg-base-100 vp:p-1 vp:shadow-lg"
                        oncreate={({ dom }) => (dom.querySelector("button") as HTMLElement | null)?.focus()}
                    >
                        {m(TimePick, {
                            presets: PRESETS,
                            custom: tx("Send later"),
                            onClose: close,
                            onPick: async (preset: string, at?: string) => {
                                try {
                                    const r = await q<ScheduledItem>("POST", `/collab/chat/channels/${a.channelId}/scheduled`, { body: a.getBody(), preset, at, timeZone: zone() });
                                    ok(`${tx("Scheduled for")} ${r.label}`);
                                    a.onScheduled();
                                    await follow.refresh();
                                } catch (e) {
                                    fail(e);
                                }
                                close();
                            },
                        })}
                    </div>
                )}
            </span>
        ),
    };
};

// ---- Later and Scheduled views ----

const btn = "vp:btn vp:btn-sm";

export const LaterPanel: m.ClosureComponent<{ onOpen: (channelId: string, messageId: number) => void }> = () => ({
    oninit: () => void follow.refresh(),
    view: ({ attrs }) => {
        const rows = follow.later;
        if (!follow.loaded) return <p data-collab-empty><span data-spinner /></p>;
        if (!rows.length)
            return (
                <div data-collab-empty>
                    <i class="vp:i-[solar--bookmark-bold-duotone]" />
                    <p>{tx("Nothing saved yet. Use More actions on a message to save it or be reminded.")}</p>
                </div>
            );
        const part = (title: string, items: Array<LaterItem>) =>
            items.length > 0 && (
                <section aria-label={title} class="vp:mb-4">
                    <h4 class="vp:mb-1 vp:px-1 vp:text-sm vp:font-semibold">{title}</h4>
                    <ul data-later-list class="vp:flex vp:flex-col vp:gap-2">
                        {items.map((x) => (
                            <li key={x.id} data-later-item data-kind={x.kind} class="vp:rounded-lg vp:border vp:border-base-300 vp:p-3">
                                <small class="vp:text-base-content/70">
                                    {x.channelName}
                                    {x.label && (
                                        <>
                                            {" · "}
                                            <time>{x.status == "fired" ? `${tx("Due")} ${x.label}` : x.label}</time>
                                        </>
                                    )}
                                </small>
                                {x.accessible && x.message ? (
                                    <p class="vp:my-1">
                                        <b>{x.message.author}</b> {plain(x.message.body).slice(0, 240)}
                                    </p>
                                ) : (
                                    <p class="vp:my-1 vp:italic" data-no-access>
                                        {x.note || tx("You no longer have access to this channel")}
                                    </p>
                                )}
                                <div class="vp:flex vp:gap-2">
                                    {x.accessible && (
                                        <button type="button" class={btn} aria-label={`${tx("Open in channel")}: ${x.channelName}`} onclick={() => attrs.onOpen(x.channelId, x.messageId)}>
                                            {tx("Open in channel")}
                                        </button>
                                    )}
                                    <button
                                        type="button"
                                        class={`${btn} vp:btn-primary`}
                                        aria-label={`${tx("Done")}: ${x.channelName}`}
                                        onclick={async () => {
                                            try {
                                                await q("POST", `/collab/chat/later/${x.id}/done`);
                                                await follow.refresh();
                                            } catch (e) {
                                                fail(e);
                                            }
                                        }}
                                    >
                                        {tx("Done")}
                                    </button>
                                </div>
                            </li>
                        ))}
                    </ul>
                </section>
            );
        return (
            <div data-later>
                {part(tx("Reminders"), rows.filter((x) => x.kind == "reminder"))}
                {part(tx("Saved"), rows.filter((x) => x.kind == "saved"))}
            </div>
        );
    },
});

export const ScheduledPanel: m.ClosureComponent = () => {
    let items: Array<ScheduledItem> | null = null;
    let editing = 0;
    let text = "";
    let when = "";
    const load = async () => {
        try {
            items = (await q<{ items: Array<ScheduledItem> }>("GET", "/collab/chat/scheduled")).items;
        } catch {
            items = [];
        }
        await follow.refresh();
    };
    return {
        oninit: () => void load(),
        view: () => {
            if (items == null) return <p data-collab-empty><span data-spinner /></p>;
            if (!items.length)
                return (
                    <div data-collab-empty>
                        <i class="vp:i-[solar--clock-circle-bold-duotone]" />
                        <p>{tx("No scheduled messages. Use Send later in the message box.")}</p>
                    </div>
                );
            const act = (fn: () => Promise<unknown>, done?: string) => async () => {
                try {
                    await fn();
                    if (done) ok(done);
                } catch (e) {
                    fail(e);
                }
                editing = 0;
                await load();
            };
            return (
                <ul data-scheduled-list class="vp:flex vp:flex-col vp:gap-2">
                    {items.map((x) => (
                        <li key={x.id} data-scheduled-item class="vp:rounded-lg vp:border vp:border-base-300 vp:p-3">
                            <small class="vp:text-base-content/70">
                                {x.channelName} · <time>{x.label}</time>
                            </small>
                            {editing == x.id ? (
                                <div class="vp:my-2 vp:flex vp:flex-col vp:gap-2">
                                    <textarea
                                        class="vp:textarea vp:w-full"
                                        aria-label={tx("Message text")}
                                        value={text}
                                        oninput={(e: Event) => (text = (e.target as HTMLTextAreaElement).value)}
                                    />
                                    <label class="vp:text-xs">
                                        {tx("Date and time")} ({zone()})
                                        <input type="datetime-local" class="vp:input vp:input-sm vp:mt-1 vp:w-full" value={when} min={localInput(new Date())} oninput={(e: Event) => (when = (e.target as HTMLInputElement).value)} />
                                    </label>
                                    <div class="vp:flex vp:gap-2">
                                        <button
                                            type="button"
                                            class={`${btn} vp:btn-primary`}
                                            onclick={act(
                                                () => q("PUT", `/collab/chat/scheduled/${x.id}`, { body: text, preset: "custom", at: when ? new Date(when).toISOString() : undefined, timeZone: zone() }),
                                                tx("Scheduled message updated."),
                                            )}
                                        >
                                            {tx("Save")}
                                        </button>
                                        <button type="button" class={btn} onclick={() => (editing = 0)}>
                                            {tx("Cancel editing")}
                                        </button>
                                    </div>
                                </div>
                            ) : (
                                <p class="vp:my-1 vp:whitespace-pre-wrap">{plain(x.body)}</p>
                            )}
                            {editing != x.id && (
                                <div class="vp:flex vp:gap-2">
                                    <button type="button" class={btn} aria-label={`${tx("Edit")}: ${x.channelName}`} onclick={() => ((editing = x.id), (text = x.body), (when = localInput(new Date(x.sendAt))))}>
                                        {tx("Edit")}
                                    </button>
                                    <button type="button" class={`${btn} vp:btn-primary`} aria-label={`${tx("Send now")}: ${x.channelName}`} onclick={act(() => q("POST", `/collab/chat/scheduled/${x.id}/send`), tx("Sent."))}>
                                        {tx("Send now")}
                                    </button>
                                    <button type="button" class={btn} aria-label={`${tx("Cancel")}: ${x.channelName}`} onclick={act(() => q("DELETE", `/collab/chat/scheduled/${x.id}`), tx("Scheduled message cancelled."))}>
                                        {tx("Cancel")}
                                    </button>
                                </div>
                            )}
                        </li>
                    ))}
                </ul>
            );
        },
    };
};
