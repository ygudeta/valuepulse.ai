import m from "mithril";
import { $L } from "@core/locales";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";
import type { Collab } from "./collab";
import { collabApi, collabLive, clock, dayKey, duration, hue, initials, shortDate } from "./collab";
import { CollabMail, ComposeDock } from "./CollabMail";
import { CollabMeet } from "./CollabMeet";
import { CollabCalendar } from "./CollabCalendar";
import { CollabCeremonies } from "./CollabCeremonies";
import { CollabChat } from "./CollabChat";
import { CollabOrg, ProfileCardHost } from "./CollabOrg";
import { CollabMeetings, joinMeeting, meetNow, newMeeting } from "./CollabMeetings";
import { CollabRecordings, RecordingBar, newRecording } from "./CollabRecordings";

type App = { key: string; name: string; icon: string; color: string; about: string; view: m.ComponentTypes };

const APPS: Array<App> = [
    {
        key: "ceremonies",
        name: "Ceremonies",
        icon: "vp:i-[solar--users-group-rounded-bold-duotone]",
        color: "#7c3aed",
        about: "Stand-ups, design sessions and retros with your agents",
        view: CollabCeremonies,
    },
    {
        key: "mail",
        name: $L.l3220,
        icon: "vp:i-[solar--letter-bold-duotone]",
        color: "#2563eb",
        about: $L.l3231,
        view: CollabMail,
    },
    {
        key: "calendar",
        name: $L.l3223,
        icon: "vp:i-[solar--calendar-bold-duotone]",
        color: "#0d9488",
        about: $L.l3232,
        view: CollabCalendar,
    },
    {
        key: "chat",
        name: $L.l2919,
        icon: "vp:i-[solar--chat-round-dots-bold-duotone]",
        color: "#7c3aed",
        about: $L.l3233,
        view: CollabChat,
    },
    {
        key: "meetings",
        name: $L.l3234,
        icon: "vp:i-[solar--videocamera-bold-duotone]",
        color: "#db2777",
        about: $L.l3235,
        view: CollabMeetings,
    },
    {
        key: "recordings",
        name: $L.l3236,
        icon: "vp:i-[solar--videocamera-record-bold-duotone]",
        color: "#ea580c",
        about: $L.l3384,
        view: CollabRecordings,
    },
    {
        key: "org",
        name: "Org chart",
        icon: "vp:i-[solar--structure-bold-duotone]",
        color: "#0891b2",
        about: "Who is who: people and AI agents, by team",
        view: CollabOrg,
    },
];

/** in-app link: client-side navigation, ⌘/Ctrl-click still opens a new tab */
const go = (e: MouseEvent) => {
    if (e.metaKey || e.ctrlKey || e.shiftKey) return;
    e.preventDefault();
    m.route.set((e.currentTarget as HTMLAnchorElement).getAttribute("href")!);
};
const myId = () => Number(($V.user.me as any)?.id ?? 0);

/** The home page: what's next, the apps, today's agenda, recent recordings and unread conversations. */
const Launcher: m.ClosureComponent = () => {
    const s = {
        o: null as Collab.Overview | null,
        status: null as Collab.Status | null,
        meetings: [] as Array<Collab.Meeting>,
        recordings: [] as Array<Collab.RecordingRow>,
        channels: [] as Array<Collab.Channel>,
        now: Date.now(),
    };
    // each panel fills in as soon as its data arrives (the mail check is the slowest)
    const load = () => {
        const set =
            <K extends keyof typeof s>(k: K) =>
            (v: (typeof s)[K]) => ((s[k] = v), m.redraw());
        collabApi
            .overview()
            .then(set("o"))
            .catch(() => {});
        collabApi
            .status()
            .then(set("status"))
            .catch(() => {});
        collabApi
            .meetings("upcoming")
            .then(set("meetings"))
            .catch(() => {});
        collabApi
            .recordings()
            .then(set("recordings"))
            .catch(() => {});
        collabApi
            .channels()
            .then(set("channels"))
            .catch(() => {});
    };
    // the chat count is the server's (it follows Do not disturb, Muted and Mentions only), so a new message re-reads it
    let recount: number | undefined;
    const off = collabLive.on((e) => {
        if (e.changed || e.message.userId == myId()) return;
        clearTimeout(recount);
        recount = window.setTimeout(
            () =>
                collabApi
                    .overview()
                    .then((o) => (s.o && (s.o.unreadChat = o.unreadChat), m.redraw()))
                    .catch(() => {}),
            400,
        );
        const c = s.channels.find((x) => x.id == e.channelId);
        if (c && !e.message.parentId) c.unread++;
    });
    let tick: number | undefined;
    const hello = () => {
        const h = new Date().getHours();
        const name = String(($V.user.me as any)?.name ?? "").split(" ")[0];
        return `${h < 12 ? $L.l2792 : h < 18 ? $L.l2793 : $L.l2791}${name ? `, ${name}` : ""}`;
    };
    const line = (key: string): string => {
        const o = s.o;
        if (!o) return " ";
        if (key == "mail") return !o.mailbox ? $L.l3238 : o.unreadMail ? `${o.unreadMail} ${$L.l3239}` : $L.l3240;
        if (key == "chat") return o.unreadChat ? `${o.unreadChat} ${$L.l3239}` : $L.l3241;
        if (key == "recordings")
            return o.recordings ? `${o.recordings} ${o.recordings == 1 ? $L.l3385 : $L.l3386}` : $L.l3387;
        if (key == "meetings") return o.upcoming ? `${o.upcoming} ${$L.l3388}` : $L.l3245;
        if (key == "org") return "People and AI agents";
        if (!o.next) return $L.l3389;
        return `${$L.l2340} ${clock(new Date(o.next.startsAt))}`;
    };
    const badge = (key: string) => (key == "mail" ? s.o?.unreadMail : key == "chat" ? s.o?.unreadChat : 0) || 0;

    const hero = () => {
        const next = s.o?.next;
        const st = next ? new Date(next.startsAt).getTime() : 0;
        const live = next && st <= s.now && new Date(next.endsAt).getTime() > s.now;
        const mins = next ? Math.round((st - s.now) / 60000) : 0;
        return (
            <header data-hero>
                <div data-hero-text>
                    <small>
                        {new Date().toLocaleDateString([], { weekday: "long", month: "long", day: "numeric" })}
                    </small>
                    <h2>{hello()}</h2>
                    <p>{$L.l3246}</p>
                    <div data-hero-actions>
                        <button
                            type="button"
                            data-hero-primary
                            onclick={() => newRecording((r) => m.route.set(`/collab/recordings?r=${r.id}`))}
                        >
                            <i class="vp:i-[solar--record-circle-bold]" /> {$L.l3390}
                        </button>
                        <button type="button" onclick={() => meetNow()}>
                            <i class="vp:i-[solar--videocamera-add-bold]" /> {$L.l3217}
                        </button>
                        <button type="button" onclick={() => newMeeting().then(() => load())}>
                            <i class="vp:i-[solar--calendar-add-bold]" /> {$L.l1705}
                        </button>
                    </div>
                </div>
                <div data-hero-card data-live={!!live}>
                    {next ? (
                        <>
                            <small>
                                {live ? $L.l3247 : mins < 60 ? `${$L.l3204} ${Math.max(1, mins)} min` : $L.l3391}
                            </small>
                            <b>{next.title}</b>
                            <span>
                                {new Date(next.startsAt).toLocaleDateString([], { weekday: "short" })} ·{" "}
                                {clock(new Date(next.startsAt))}–{clock(new Date(next.endsAt))}
                            </span>
                            {next.attendees.length > 0 && (
                                <span data-faces>
                                    {next.attendees.slice(0, 5).map((a) => (
                                        <span
                                            data-avatar
                                            data-small
                                            style={`--h:${hue(a.email)}`}
                                            title={a.name ?? a.email}
                                        >
                                            {initials(a.name ?? a.email)}
                                        </span>
                                    ))}
                                    {next.attendees.length > 5 && <em>+{next.attendees.length - 5}</em>}
                                </span>
                            )}
                            <button type="button" onclick={() => joinMeeting(next.joinUrl)}>
                                <i class="vp:i-[solar--videocamera-record-bold]" /> {$L.l3209}
                            </button>
                        </>
                    ) : (
                        <>
                            <small>{$L.l3391}</small>
                            <b>{$L.l3392}</b>
                            <span>{$L.l3393}</span>
                        </>
                    )}
                </div>
            </header>
        );
    };

    const agenda = () => {
        const today = dayKey(new Date()),
            tomorrow = dayKey(new Date(Date.now() + 86400000));
        const items = s.meetings.filter((x) => [today, tomorrow].includes(dayKey(new Date(x.startsAt)))).slice(0, 6);
        return (
            <section data-panel>
                <h3>
                    <i class="vp:i-[solar--calendar-bold-duotone]" style="color:#0d9488" /> {$L.l3394}
                    <a href="/collab/calendar" onclick={go}>
                        {$L.l3223} <i class="vp:i-[solar--alt-arrow-right-linear]" />
                    </a>
                </h3>
                {items.length == 0 ? (
                    <p data-none>{$L.l3395}</p>
                ) : (
                    <ul data-agenda>
                        {items.map((x) => {
                            const st = new Date(x.startsAt),
                                en = new Date(x.endsAt);
                            const live = +st <= s.now && +en > s.now;
                            return (
                                <li data-live={live}>
                                    <time>
                                        <b>{clock(st)}</b>
                                        <small>{dayKey(st) == today ? $L.l1983 : $L.l3188}</small>
                                    </time>
                                    <span data-agenda-bar />
                                    <div>
                                        <b>{x.title}</b>
                                        <small>
                                            {x.isOrganizer ? $L.l3205 : x.organizer} · {x.attendees.length}{" "}
                                            {x.attendees.length == 1 ? $L.l3207 : $L.l3208}
                                        </small>
                                    </div>
                                    <button type="button" data-join={live} onclick={() => joinMeeting(x.joinUrl)}>
                                        {$L.l3209}
                                    </button>
                                </li>
                            );
                        })}
                    </ul>
                )}
            </section>
        );
    };

    const recent = () => (
        <section data-panel>
            <h3>
                <i class="vp:i-[solar--videocamera-record-bold-duotone]" style="color:#ea580c" /> {$L.l3396}
                <a href="/collab/recordings" onclick={go}>
                    {$L.l2675} <i class="vp:i-[solar--alt-arrow-right-linear]" />
                </a>
            </h3>
            {s.recordings.length == 0 ? (
                <div data-none>
                    <p>{$L.l3397}</p>
                    <button
                        type="button"
                        data-primary
                        onclick={() => newRecording((r) => m.route.set(`/collab/recordings?r=${r.id}`))}
                    >
                        <i class="vp:i-[solar--record-circle-bold]" /> {$L.l3390}
                    </button>
                </div>
            ) : (
                <ul data-recent-recs>
                    {s.recordings.slice(0, 4).map(({ recording: r, owner, mine }) => (
                        <li>
                            <a href={`/collab/recordings?r=${r.id}`} onclick={go}>
                                <span data-thumb style={`--h:${hue(r.title)}`}>
                                    {r.hasThumb ? (
                                        <img src={collabApi.thumbUrl(r.id)} alt="" loading="lazy" />
                                    ) : (
                                        <b>{initials(r.title)}</b>
                                    )}
                                    <em>{duration(r.durationSeconds)}</em>
                                </span>
                                <b>{r.title}</b>
                                <small>
                                    {mine ? $L.l3398 : owner} · {shortDate(r.startedAt)}
                                </small>
                            </a>
                        </li>
                    ))}
                </ul>
            )}
        </section>
    );

    const conversations = () => {
        const items = [...s.channels]
            .sort(
                (a, b) =>
                    b.unread + b.mentions * 10 - (a.unread + a.mentions * 10) ||
                    +new Date(b.lastMessageAt) - +new Date(a.lastMessageAt),
            )
            .slice(0, 5);
        return (
            <section data-panel>
                <h3>
                    <i class="vp:i-[solar--chat-round-dots-bold-duotone]" style="color:#7c3aed" /> {$L.l3399}
                    <a href="/collab/chat" onclick={go}>
                        {$L.l2919} <i class="vp:i-[solar--alt-arrow-right-linear]" />
                    </a>
                </h3>
                <ul data-convos>
                    {items.map((c) => (
                        <li>
                            <a
                                href={`/collab/chat?c=${c.id}`}
                                onclick={go}
                                data-unread={c.unread > 0 || c.mentions > 0}
                            >
                                <i
                                    class={
                                        c.kind == "dm"
                                            ? "vp:i-[solar--user-linear]"
                                            : c.kind == "meeting"
                                              ? "vp:i-[solar--videocamera-linear]"
                                              : c.private
                                                ? "vp:i-[solar--lock-keyhole-minimalistic-linear]"
                                                : "vp:i-[solar--hashtag-linear]"
                                    }
                                />
                                <span>{c.name}</span>
                                {c.mentions > 0 ? (
                                    <b data-mention>@{c.mentions}</b>
                                ) : c.unread > 0 ? (
                                    <b>{c.unread}</b>
                                ) : (
                                    <small>{shortDate(c.lastMessageAt)}</small>
                                )}
                            </a>
                        </li>
                    ))}
                </ul>
            </section>
        );
    };

    return {
        oninit: () => {
            load();
            tick = window.setInterval(() => ((s.now = Date.now()), m.redraw()), 30000);
        },
        onremove: () => (off(), clearInterval(tick), clearTimeout(recount)),
        view: () => (
            <div data-collab-launcher>
                {hero()}
                <ul data-dock>
                    {APPS.map((a) => (
                        <li>
                            <a href={`/collab/${a.key}`} onclick={go} data-tile style={`--c:${a.color}`}>
                                <span data-tile-icon>
                                    <i class={a.icon} />
                                    {badge(a.key) > 0 && <b>{badge(a.key) > 99 ? "99+" : badge(a.key)}</b>}
                                </span>
                                <span data-tile-text>
                                    <strong>{a.name}</strong>
                                    <em>{line(a.key)}</em>
                                </span>
                            </a>
                        </li>
                    ))}
                </ul>
                <div data-panels>
                    {agenda()}
                    {recent()}
                    {conversations()}
                </div>
                {s.status && s.status.configured && (
                    <footer data-collab-services>
                        {(
                            [
                                [s.status.mail, $L.l3252],
                                [s.status.calendar, $L.l3253],
                                [s.status.meet, $L.l3254],
                            ] as Array<[boolean, string]>
                        ).map(([ok, label]) => (
                            <span data-collab-service data-ok={ok}>
                                <i
                                    class={ok ? "vp:i-[solar--check-circle-bold]" : "vp:i-[solar--danger-circle-bold]"}
                                />
                                {label}
                            </span>
                        ))}
                        {s.status.webmailUrl && (
                            <a href={s.status.webmailUrl} target="_blank" rel="noopener">
                                {$L.l3229} <i class="vp:i-[solar--arrow-right-up-linear]" />
                            </a>
                        )}
                    </footer>
                )}
            </div>
        ),
    };
};

/** CollabIQ: /collab is the home page; /collab/:app opens an app with the app rail on the left. */
export const CollabPage: m.ClosureComponent = () => {
    const counts = { mail: 0, chat: 0 };
    const refresh = () =>
        collabApi
            .overview()
            .then((o) => ((counts.mail = o.unreadMail ?? 0), (counts.chat = o.unreadChat), m.redraw()))
            .catch(() => {});
    let timer: number | undefined;
    // re-read rather than count up: the server's count leaves out what Do not disturb, Muted or Mentions only silence
    let recount: number | undefined;
    const off = collabLive.on((e) => {
        if (m.route.param("app") == "chat" || e.changed || e.message.userId == myId()) return;
        clearTimeout(recount);
        recount = window.setTimeout(refresh, 400);
    });
    return {
        oninit: () => {
            document.title = "CollabIQ";
            refresh();
            timer = window.setInterval(() => !document.hidden && refresh(), 60000);
        },
        onremove: () => (clearInterval(timer), clearTimeout(recount), off()),
        view: () => {
            const key = m.route.param("app") as string | undefined;
            const app = APPS.find((a) => a.key == key);
            if (key == "chat") counts.chat = 0;
            // a video meeting takes the whole window, like Google Meet
            if (key == "meet")
                return m(
                    PageWrapper,
                    { className: "CollabPageWrap" },
                    m(CollabMeet, { key: `meet-${m.route.param("room")}` }),
                );
            return m(
                PageWrapper,
                { className: "CollabPageWrap" },
                <div class="CollabPage" data-in-app={!!app}>
                    <nav data-app-rail>
                        <a href="/collab" onclick={go} data-active={!app} title={$L.l2257}>
                            <i class="vp:i-[solar--home-smile-bold-duotone]" />
                            <span>{$L.l2257}</span>
                        </a>
                        {APPS.map((a) => {
                            const n = a.key == "mail" ? counts.mail : a.key == "chat" ? counts.chat : 0;
                            return (
                                <a
                                    href={`/collab/${a.key}`}
                                    onclick={go}
                                    data-active={key == a.key}
                                    style={`--c:${a.color}`}
                                    title={a.about}
                                >
                                    <i class={a.icon} />
                                    <span>{a.name}</span>
                                    {n > 0 && <b>{n > 99 ? "99+" : n}</b>}
                                </a>
                            );
                        })}
                    </nav>
                    <div data-app-stage>{[app ? m(app.view, { key: app.key }) : m(Launcher, { key: "home" })]}</div>
                    {m(RecordingBar)}
                    {m(ComposeDock)}
                    {m(ProfileCardHost)}
                </div>,
            );
        },
    };
};
