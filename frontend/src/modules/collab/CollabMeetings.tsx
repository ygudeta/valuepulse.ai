import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import type { Collab } from "./collab";
import { RepeatField } from "./CollabRepeat";
import { AgentReceipts } from "@elements/AgentReceipts";
import { collabApi, clock, copyText, dayKey, pad, zone } from "./collab";

const dayLabel = (d: Date) => {
    if (dayKey(d) == dayKey(new Date())) return $L.l1983;
    if (dayKey(d) == dayKey(new Date(Date.now() + 86400000))) return $L.l3188;
    return d.toLocaleDateString([], { weekday: "long", month: "long", day: "numeric" });
};
const minutesUntil = (iso: string) => (new Date(iso).getTime() - Date.now()) / 60000;
/** The CollabIQ meeting page for a video link (a new tab): join screen, then the call with PulseIQ notes. */
export const meetPage = (url: string) =>
    `${location.origin}/collab/meet?room=${encodeURIComponent(new URL(url, location.href).pathname.replace(/^\/+|\/+$/g, ""))}`;
export const joinMeeting = (url: string) => window.open(meetPage(url), "_blank", "noopener");

/** Open (or create) the meeting's chat thread in the Chat app. */
export const openThread = async (meetingId: string) => {
    const { id } = await collabApi.meetingThread(meetingId);
    m.route.set(`/collab/chat?c=${id}`);
};

// ---- New meeting dialog ----

interface NewAttrs extends VPTypeApp.DialogAttributes {
    done: (mt: Collab.Meeting | null) => void;
    start?: Date;
    /** pre-filled from an email or a chat ("turn this into a meeting") */
    prefill?: { title?: string; people?: Array<string>; agenda?: string };
}

const NewMeetingDialog: m.ClosureComponent<NewAttrs> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "medium";
    const next = attrs.start ?? new Date(Math.ceil((Date.now() + 15 * 60000) / (30 * 60000)) * 30 * 60000);
    const form = {
        title: attrs.prefill?.title ?? "",
        date: dayKey(next),
        start: `${pad(next.getHours())}:${pad(next.getMinutes())}`,
        minutes: 30,
        rule: "",
        agenda: attrs.prefill?.agenda ?? "",
        draft: "",
        people: [...(attrs.prefill?.people ?? [])] as Array<string>,
    };
    let saving = false,
        answered = false;
    const finish = (mt: Collab.Meeting | null) => {
        if (answered) return;
        answered = true;
        attrs.done(mt);
        $U.dialog.close(attrs);
    };
    const addPeople = (text: string) => {
        for (const raw of text.split(/[,;\n]+/)) {
            const s = raw.trim();
            if (s && !form.people.includes(s)) form.people.push(s);
        }
        form.draft = "";
    };
    const valid = () => form.title.trim() && form.date && form.start && !saving;
    const save = async () => {
        if (!valid()) return;
        if (form.draft.trim()) addPeople(form.draft);
        saving = true;
        try {
            const mt = await collabApi.createMeeting({
                title: form.title.trim(),
                agenda: form.agenda.trim() || null,
                startsAt: new Date(`${form.date}T${form.start}:00`).toISOString(),
                minutes: form.minutes,
                timeZone: zone(),
                attendees: form.people,
                ...(form.rule ? { rule: form.rule } : {}),
            });
            finish(mt);
        } catch {
            saving = false;
            m.redraw();
        }
    };
    return {
        onremove: () => answered || ((answered = true), attrs.done(null)),
        view: () => (
            <article data-collab-new role="dialog" aria-modal="true" aria-labelledby="collab-new-meeting-title">
                <h3 id="collab-new-meeting-title">{$L.l3189}</h3>
                <label>
                    <span>{$L.l3190}</span>
                    <input
                        type="text"
                        value={form.title}
                        placeholder={$L.l3191}
                        oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                        oninput={(e: Event) => (form.title = (e.target as HTMLInputElement).value)}
                    />
                </label>
                <div data-collab-when>
                    <label>
                        <span>{$L.l2691}</span>
                        <input
                            type="date"
                            value={form.date}
                            oninput={(e: Event) => (form.date = (e.target as HTMLInputElement).value)}
                        />
                    </label>
                    <label>
                        <span>{$L.l3073}</span>
                        <input
                            type="time"
                            step={300}
                            value={form.start}
                            oninput={(e: Event) => (form.start = (e.target as HTMLInputElement).value)}
                        />
                    </label>
                    <label>
                        <span>{$L.l3192}</span>
                        <select
                            value={String(form.minutes)}
                            onchange={(e: Event) => (form.minutes = Number((e.target as HTMLSelectElement).value))}
                        >
                            {[15, 30, 45, 60, 90, 120].map((n) => (
                                <option value={String(n)}>
                                    {n < 60 ? `${n} min` : `${n / 60} h`.replace(".5 h", "½ h")}
                                </option>
                            ))}
                        </select>
                    </label>
                </div>
                <label data-collab-repeat>
                    <span>{$L.l3613}</span>
                    {m(RepeatField, {
                        start: new Date(`${form.date}T${form.start || "09:00"}:00`),
                        value: form.rule,
                        onchange: (r: string) => (form.rule = r),
                    })}
                </label>
                <small data-collab-zone>{zone()}</small>
                <label>
                    <span>{$L.l3193}</span>
                    <div
                        data-collab-people
                        onclick={(e: Event) => (e.currentTarget as HTMLElement).querySelector("input")?.focus()}
                    >
                        {form.people.map((p) => (
                            <span data-chip>
                                {p}
                                <button
                                    type="button"
                                    aria-label={$L.l2838}
                                    onclick={() => (form.people = form.people.filter((x) => x != p))}
                                >
                                    <i class="vp:i-[solar--close-circle-linear]" />
                                </button>
                            </span>
                        ))}
                        <input
                            type="text"
                            value={form.draft}
                            placeholder={form.people.length ? "" : $L.l3194}
                            oninput={(e: Event) => {
                                const v = (e.target as HTMLInputElement).value;
                                if (/[,;]\s*$/.test(v)) addPeople(v);
                                else form.draft = v;
                            }}
                            onkeydown={(e: KeyboardEvent) => {
                                if (e.key == "Enter" && form.draft.trim()) (e.preventDefault(), addPeople(form.draft));
                                if (e.key == "Backspace" && !form.draft && form.people.length) form.people.pop();
                            }}
                            onblur={() => form.draft.trim() && addPeople(form.draft)}
                        />
                    </div>
                </label>
                <label>
                    <span>{$L.l3195}</span>
                    <textarea
                        rows={4}
                        value={form.agenda}
                        placeholder={$L.l3196}
                        oninput={(e: Event) => (form.agenda = (e.target as HTMLTextAreaElement).value)}
                    />
                </label>
                <div data-ask-actions>
                    <button type="button" onclick={() => finish(null)}>
                        {$L.l2733}
                    </button>
                    <button type="button" data-primary disabled={!valid()} onclick={save}>
                        {saving ? $L.l3197 : form.people.length || form.draft.trim() ? $L.l3198 : $L.l1705}
                    </button>
                </div>
            </article>
        ),
    };
};

/**
 * The invite delivery log ("Email sent to 2. 2 address(es) outside collab.local weren't emailed (no outbound relay).
 * Added to 3 calendar(s).") is for the server log, not people: a short status, and only when something needs a look
 * (someone wasn't emailed, or delivery failed). Null when everything went out.
 */
export const inviteStatus = (log?: string | null): string | null => {
    if (!log) return null;
    const parts: Array<string> = [];
    const outside = Number(/(\d+) address\(es\) (?:are )?outside/.exec(log)?.[1] ?? 0);
    if (/Email not sent/i.test(log)) parts.push($L.l6152);
    else if (/Email sent to \d+/i.test(log)) parts.push($L.l6150);
    if (outside > 0) parts.push(`${outside} ${$L.l6151}`);
    if (/Calendars not updated/i.test(log)) parts.push($L.l6153);
    // all sent and filed: nothing worth saying on the card
    return outside > 0 || /not (sent|updated)/i.test(log) ? parts.join(" · ") : null;
};

/** Schedule a meeting; resolves with it (toast shown), or null when cancelled. */
export const newMeeting = (start?: Date, prefill?: NewAttrs["prefill"]) =>
    new Promise<Collab.Meeting | null>((done) =>
        $U.dialog.open(NewMeetingDialog, { done, start, prefill } as NewAttrs),
    ).then((mt) => {
        if (mt) $U.toast.open({ type: "success", message: `${$L.l3199}: ${mt.title}. ${inviteStatus(mt.inviteLog) ?? ""}`.trim() });
        return mt;
    });

/** An instant meeting: opens the room in a new tab and copies the link. */
export const meetNow = async () => {
    const tab = window.open("about:blank", "_blank");
    try {
        const mt = await collabApi.createMeeting({ title: "", minutes: 60, timeZone: zone(), attendees: [] });
        if (tab) tab.location.href = meetPage(mt.joinUrl);
        else joinMeeting(mt.joinUrl);
        copyText(mt.joinUrl, $L.l3200);
        return mt;
    } catch {
        tab?.close();
        return null;
    }
};

// ---- Meetings app ----

export const CollabMeetings: m.ClosureComponent = () => {
    const state = {
        view: "upcoming" as "upcoming" | "past",
        meetings: null as Array<Collab.Meeting> | null,
        /** the meeting whose cancel is being confirmed in place (no browser confirm()) */
        confirming: "" as string,
    };
    const load = async () => {
        try {
            state.meetings = await collabApi.meetings(state.view);
        } catch {
            state.meetings = [];
        }
        m.redraw();
    };
    const setView = (v: typeof state.view) => {
        if (state.view == v) return;
        state.view = v;
        state.meetings = null;
        load();
    };
    const cancel = async (mt: Collab.Meeting) => {
        state.confirming = "";
        try {
            const out = await collabApi.cancelMeeting(mt.id);
            $U.toast.open({ type: "success", message: `${$L.l3202}. ${inviteStatus(out.inviteLog) ?? ""}`.trim() });
            load();
        } catch {
            /* shown by the request */
        }
    };
    const card = (mt: Collab.Meeting) => {
        const s = new Date(mt.startsAt),
            e = new Date(mt.endsAt);
        const soon = minutesUntil(mt.startsAt);
        const live = soon <= 0 && minutesUntil(mt.endsAt) > 0;
        const cancelled = mt.status == "cancelled";
        return (
            <li data-collab-meeting key={mt.id} data-live={live} data-cancelled={cancelled}>
                <div data-collab-time>
                    <b>{clock(s)}</b>
                    <small>{clock(e)}</small>
                </div>
                <div data-collab-body>
                    <h4>
                        {mt.title}
                        {live && <em data-badge="live">{$L.l3203}</em>}
                        {!live && !cancelled && soon > 0 && soon <= 15 && (
                            <em data-badge="soon">
                                {$L.l3204} {Math.max(1, Math.round(soon))} min
                            </em>
                        )}
                        {cancelled && <em data-badge="cancelled">{$L.l3202}</em>}
                    </h4>
                    <p>
                        {mt.isOrganizer ? $L.l3205 : `${$L.l3206} ${mt.organizer ?? "—"}`}
                        {mt.attendees.length > 0 && (
                            <>
                                {" · "}
                                <span
                                    title={mt.attendees
                                        .map((a) => (a.name ? `${a.name} <${a.email}>` : a.email))
                                        .join("\n")}
                                >
                                    {mt.attendees.length} {mt.attendees.length == 1 ? $L.l3207 : $L.l3208}
                                </span>
                            </>
                        )}
                    </p>
                    {mt.agenda && <p data-collab-agenda>{mt.agenda}</p>}
                    {m(AgentReceipts, { kind: "meeting", refId: mt.id })}
                    {mt.isOrganizer && !cancelled && inviteStatus(mt.inviteLog) && (
                        <small data-collab-log title={mt.inviteLog ?? ""}>
                            {inviteStatus(mt.inviteLog)}
                        </small>
                    )}
                    {state.confirming == mt.id && (
                        <div data-collab-confirm class="vp:flex vp:flex-wrap vp:items-center vp:gap-2 vp:text-sm" role="alert">
                            <span>
                                {$L.l6154}
                                {mt.attendees.length > 0 && ` ${mt.attendees.length} ${$L.l3201}`}
                            </span>
                            <button type="button" class="vp:btn vp:btn-error vp:btn-xs" onclick={() => cancel(mt)}>
                                {$L.l3212}
                            </button>
                            <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => (state.confirming = "")}>
                                {$L.l6155}
                            </button>
                        </div>
                    )}
                </div>
                <div data-collab-actions>
                    {!cancelled && state.view == "upcoming" && (
                        <button type="button" data-primary={live || soon <= 15} onclick={() => joinMeeting(mt.joinUrl)}>
                            <i class="vp:i-[solar--videocamera-record-bold]" />
                            {$L.l3209}
                        </button>
                    )}
                    <button type="button" title={$L.l3257} onclick={() => openThread(mt.id)}>
                        <i class="vp:i-[solar--chat-round-dots-linear]" />
                    </button>
                    {!cancelled && (
                        <button type="button" title={$L.l3210} onclick={() => copyText(mt.joinUrl, $L.l3211)}>
                            <i class="vp:i-[solar--link-round-linear]" />
                        </button>
                    )}
                    {!cancelled && mt.isOrganizer && state.view == "upcoming" && (
                        <button type="button" title={$L.l3212} aria-label={$L.l3212} onclick={() => (state.confirming = mt.id)}>
                            <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                        </button>
                    )}
                </div>
            </li>
        );
    };
    const list = () => {
        if (state.meetings == null) return <p data-collab-empty>{$L.l2811}</p>;
        if (!state.meetings.length)
            return (
                <div data-collab-empty>
                    <i class="vp:i-[solar--calendar-minimalistic-bold-duotone]" />
                    <p>{state.view == "upcoming" ? $L.l3213 : $L.l3214}</p>
                </div>
            );
        const groups = new Map<string, Array<Collab.Meeting>>();
        for (const mt of state.meetings) {
            const k = dayKey(new Date(mt.startsAt));
            groups.set(k, [...(groups.get(k) ?? []), mt]);
        }
        return [...groups.values()].map((items) => (
            <section data-collab-day key={dayKey(new Date(items[0]!.startsAt))}>
                <h3>{dayLabel(new Date(items[0]!.startsAt))}</h3>
                <ul>{items.map(card)}</ul>
            </section>
        ));
    };
    let timer: number | undefined;
    return {
        oninit: () => {
            load();
            timer = window.setInterval(() => m.redraw(), 30000);
        },
        onremove: () => clearInterval(timer),
        view: () => (
            <div data-collab-app="meetings">
                <header data-app-head>
                    <h2>{$L.l3234}</h2>
                    <div data-app-actions>
                        <button type="button" onclick={() => meetNow().then((mt) => mt && load())}>
                            <i class="vp:i-[solar--videocamera-add-bold]" />
                            {$L.l3217}
                        </button>
                        <button
                            type="button"
                            data-primary
                            onclick={() => newMeeting().then((mt) => mt && ((state.view = "upcoming"), load()))}
                        >
                            <i class="vp:i-[solar--calendar-add-bold]" />
                            {$L.l3189}
                        </button>
                    </div>
                </header>
                <nav data-collab-tabs>
                    <button type="button" data-active={state.view == "upcoming"} onclick={() => setView("upcoming")}>
                        {$L.l3218}
                    </button>
                    <button type="button" data-active={state.view == "past"} onclick={() => setView("past")}>
                        {$L.l3219}
                    </button>
                </nav>
                <main data-collab-list>{list()}</main>
            </div>
        ),
    };
};
