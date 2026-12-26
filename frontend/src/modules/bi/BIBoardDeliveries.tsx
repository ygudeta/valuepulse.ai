import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";
import { FormSchedule } from "@elements/FormSchedule";
import { ScheduleStatus } from "@elements/ScheduleStatus";
import { summarizeSchedules, type StoredSchedule } from "@core/schedule";
import { viewsApi, type SavedView } from "./BIBoardViews";
import { signedCurrency } from "./headlineValue";

/**
 * A dashboard's email subscriptions and KPI alerts (Tableau "Subscribe" and "data-driven alerts"). Anyone who can
 * open the dashboard sets up their own and sees the others'; the server sends only to people who can open it.
 */

type Person = { id: number; name: string; email?: string };
/** A team (with its sub-teams) or a role, emailed as its members at send time */
export type Group = { id: string; name: string; kind: "team" | "role"; members: number; everyone?: boolean };

export type Subscription = {
    _key?: string;
    enabled: boolean;
    frequency: "daily" | "weekdays" | "weekly" | "monthly";
    hour: number;
    weekday: number;
    day: number;
    timeZone?: string;
    /** the shared schedule model (several, each pausable); older subscriptions use frequency/hour/weekday/day */
    schedules?: Array<StoredSchedule & { id?: string }> | null;
    schedule?: StoredSchedule | null;
    recipients: Array<number>;
    recipientGroups?: Array<string>;
    message?: string | null;
    /** the dashboard deck attached: pdf (PowerPoint when no PDF renderer) | pptx | none */
    attach?: "pdf" | "pptx" | "none";
    /** the creator's saved view whose filters the deck uses (none: the board's default state) */
    viewId?: string | null;
    createdById?: number;
    createdBy?: string;
    nextAt?: string | null;
    lastSentAt?: string | null;
    lastError?: string | null;
};

export type Alert = {
    _key?: string;
    widgetId: string;
    widgetName?: string;
    format?: string | null;
    enabled: boolean;
    op: string;
    threshold: number;
    everyMinutes: number;
    mode: "change" | "always";
    notify: Array<number>;
    notifyGroups?: Array<string>;
    viewId?: string | null;
    createdById?: number;
    createdBy?: string;
    lastRunAt?: string | null;
    lastValue?: number | null;
    state?: "ok" | "firing" | "error" | null;
    lastError?: string | null;
};

type Run = {
    _key: string;
    kind: "alert" | "subscription";
    itemId: string;
    at: string;
    trigger: string;
    value?: number | null;
    met: boolean;
    fired: boolean;
    sent: Array<string>;
    skipped: Array<string>;
    attached?: string | null;
    error?: string | null;
};

export const OPS: Array<[string, string]> = [
    ["<", "below"],
    ["<=", "at or below"],
    [">", "above"],
    [">=", "at or above"],
    ["=", "equal to"],
    ["!=", "not equal to"],
];
export const ALERT_INTERVALS = [15, 30, 60, 180, 360, 720, 1440];
const DAYS = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

/** A KPI's number as its card shows it (percent is stored 0-1). */
export const shown = (v: number | null | undefined, format?: string | null) => {
    if (v == null || Number.isNaN(v)) return "—";
    if (format == "percent") return `${(v * 100).toLocaleString(undefined, { maximumFractionDigits: 1 })}%`;
    if (format == "percent100") return `${v.toLocaleString(undefined, { maximumFractionDigits: 1 })}%`;
    const compact = (n: number) => Intl.NumberFormat(undefined, { notation: "compact", maximumFractionDigits: 1 }).format(n);
    return format == "currency" ? signedCurrency(v, compact) : compact(v);
};
/** The threshold as people type it: "90" for 90% on a 0-1 percent KPI. */
export const toTyped = (v: number, format?: string | null) => (format == "percent" ? +(v * 100).toFixed(6) : v);
export const fromTyped = (v: number, format?: string | null) => (format == "percent" ? v / 100 : v);

/** an older subscription's frequency/hour/weekday/day as the shared schedules (one item) */
export const subscriptionSchedules = (s: Subscription, zone: string): Array<StoredSchedule & { id?: string }> =>
    Array.isArray(s.schedules)
        ? s.schedules
        : [
              {
                  id: "main",
                  cron:
                      s.frequency == "daily"
                          ? `0 ${s.hour} * * *`
                          : s.frequency == "weekdays"
                            ? `0 ${s.hour} * * 1-5`
                            : s.frequency == "monthly"
                              ? `0 ${s.hour} ${s.day} * *`
                              : `0 ${s.hour} * * ${s.weekday}`,
                  timezone: s.timeZone || zone,
                  mode: "simple",
              },
          ];
export const hourLabel = (h: number) => new Date(2000, 0, 1, h).toLocaleTimeString(undefined, { hour: "numeric" });
export const cadence = (s: Pick<Subscription, "frequency" | "hour" | "weekday" | "day">) =>
    s.frequency == "daily"
        ? `${$L.l5361} · ${hourLabel(s.hour)}`
        : s.frequency == "weekdays"
          ? `${$L.l5362} · ${hourLabel(s.hour)}`
          : s.frequency == "monthly"
            ? `${$L.l5364.replace("%d%", String(s.day))} · ${hourLabel(s.hour)}`
            : `${DAYS[s.weekday]} · ${hourLabel(s.hour)}`;
const interval = (min: number) => (min < 60 ? `${min} min` : min < 1440 ? `${min / 60} h` : "1 day");
const when = (iso?: string | null) => (iso ? $U.date.humanized(iso as any) : "—");

/** "Finance analysts · team · 4 people" */
export const groupLabel = (g: Group) =>
    `${g.name} · ${g.kind == "team" ? $L.l5428 : $L.l5429} · ${$L.l5430.replace("%n%", String(g.members))}`;

/** Chips for the chosen people and groups, a search box and matches (teams, roles, people) underneath. */
const People: m.Component<{
    ids: Array<number>;
    groupIds: Array<string>;
    people: Array<Person>;
    groups: Array<Group>;
    search: { text: string };
    onChange: (ids: Array<number>, groupIds: Array<string>) => void;
}> = {
    view: ({ attrs: { ids, groupIds, people, groups, search, onChange } }) => {
        const q = search.text.trim().toLowerCase(),
            groupHits = groups.filter((g) => !groupIds.includes(g.id) && g.name.toLowerCase().includes(q)).slice(0, 5),
            peopleHits = people
                .filter((p) => !ids.includes(p.id))
                .filter((p) => `${p.name} ${p.email ?? ""}`.toLowerCase().includes(q))
                .slice(0, 6);
        return (
            <div data-notify>
                <div data-notify-box>
                    {groupIds.map((id) => {
                        const g = groups.find((x) => x.id == id);
                        return (
                            <span data-chip data-group={g?.kind ?? "team"} title={g ? groupLabel(g) : id}>
                                <i class={g?.kind == "role" ? "vp:i-[hugeicons--user-shield-01]" : "vp:i-[hugeicons--user-group]"} />
                                {g?.name ?? id}
                                {g && <small>{g.members}</small>}
                                <button type="button" aria-label={$L.l045} onclick={() => onChange(ids, groupIds.filter((x) => x != id))}>
                                    <i class="vp:i-[hugeicons--cancel-01]" />
                                </button>
                            </span>
                        );
                    })}
                    {ids.map((id) => {
                        const p = people.find((x) => x.id == id);
                        return (
                            <span data-chip title={p?.email}>
                                {p?.name ?? `#${id}`}
                                <button type="button" aria-label={$L.l045} onclick={() => onChange(ids.filter((x) => x != id), groupIds)}>
                                    <i class="vp:i-[hugeicons--cancel-01]" />
                                </button>
                            </span>
                        );
                    })}
                    <input
                        class="vp:input vp:input-sm"
                        placeholder={$L.l5431}
                        value={search.text}
                        oninput={(e: InputEvent) => (search.text = (e.target as HTMLInputElement).value)}
                    />
                </div>
                {q && (groupHits.length > 0 || peopleHits.length > 0) && (
                    <ul data-notify-results>
                        {groupHits.map((g) => (
                            <li data-group-hit>
                                <button type="button" onclick={() => (onChange(ids, [...groupIds, g.id]), (search.text = ""))}>
                                    <b>
                                        <i class={g.kind == "role" ? "vp:i-[hugeicons--user-shield-01]" : "vp:i-[hugeicons--user-group]"} /> {g.name}
                                    </b>
                                    <small>{groupLabel(g)}</small>
                                </button>
                            </li>
                        ))}
                        {peopleHits.map((p) => (
                            <li>
                                <button type="button" onclick={() => (onChange([...ids, p.id], groupIds), (search.text = ""))}>
                                    <b>{p.name}</b>
                                    {p.email && <small>{p.email}</small>}
                                </button>
                            </li>
                        ))}
                    </ul>
                )}
            </div>
        );
    },
};

export const BIBoardDeliveries: m.ClosureComponent<
    VPTypeApp.DialogAttributes & { board: VPTypeBI.BoardFull; tab?: "subscriptions" | "alerts"; widgetId?: string }
> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        board = attrs.board,
        base = `/bi/${board.id}`,
        kpis = (board.widgets ?? []).filter((w: any) => String(w.type).toLowerCase() == "kpi") as Array<any>,
        me = Number(($V.user.me as any)?.id),
        zone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
    dialog._screen.size = "large";
    let tab: "subscriptions" | "alerts" = attrs.tab ?? (attrs.widgetId ? "alerts" : "subscriptions"),
        alerts: Array<Alert> = [],
        subs: Array<Subscription> = [],
        runs: Array<Run> = [],
        people: Array<Person> = [],
        groups: Array<Group> = [],
        /** the signed-in person's own saved views of this board (the picker offers only these) */
        views: Array<SavedView> = [],
        loading = true,
        busy = "",
        error = "",
        sub: Subscription | null = null,
        alert: Alert | null = null,
        current: { value: number | null; format?: string | null; loading: boolean } | null = null;
    const search = { text: "" },
        fail = (e: any) => ((error = e?.response?.message || e?.message || $L.l104), m.redraw()),
        load = () =>
            $U.http
                .query<any>({ url: `${base}/deliveries`, background: true } as any)
                .then((r: any) => {
                    const d = r?.data ?? r;
                    alerts = d.alerts ?? [];
                    subs = d.subscriptions ?? [];
                    runs = d.runs ?? [];
                })
                .catch(fail)
                .finally(() => ((loading = false), m.redraw())),
        nameOf = (id: number) => people.find((p) => p.id == id)?.name ?? (id == me ? ($V.user.me as any)?.name : `#${id}`),
        groupOf = (id: string) => groups.find((g) => g.id == id)?.name ?? id,
        /** "Finance analysts (team), Ana, Tom" */
        audience = (ids: Array<number>, groupIds?: Array<string>) =>
            [...(groupIds ?? []).map(groupOf), ...ids.map(nameOf)].join(", "),
        valueOf = (widgetId: string) => {
            current = { value: null, loading: true };
            m.redraw();
            $U.http
                .query<any>({ url: `${base}/widgets/${encodeURIComponent(widgetId)}/value`, background: true } as any)
                .then((r: any) => (current = { value: (r?.data ?? r)?.value ?? null, format: (r?.data ?? r)?.format, loading: false }))
                .catch(() => (current = { value: null, loading: false }))
                .finally(m.redraw);
        },
        newSub = (): Subscription => ({
            enabled: true,
            frequency: "weekly",
            hour: 8,
            weekday: 1,
            day: 1,
            schedules: [{ id: "main", cron: "0 8 * * 1", timezone: zone, mode: "simple" }],
            recipients: [me],
            recipientGroups: [],
            message: "",
            attach: "pdf",
        }),
        newAlert = (widgetId?: string): Alert => {
            const w = kpis.find((k) => k.id == widgetId) ?? kpis[0];
            const v = Number(w?.option?.value);
            return {
                widgetId: w?.id ?? "",
                widgetName: w?.name,
                format: w?.option?.format,
                enabled: true,
                op: "<",
                threshold: Number.isFinite(v) ? v : 0,
                everyMinutes: 60,
                mode: "change",
                notify: [],
                notifyGroups: [],
            };
        },
        act = async (label: string, run: () => Promise<unknown>) => {
            busy = label;
            error = "";
            m.redraw();
            try {
                await run();
                await load();
            } catch (e) {
                fail(e);
            } finally {
                busy = "";
                m.redraw();
            }
        },
        saveSub = () =>
            act("save", async () => {
                const s = sub!;
                await $U.http.query({
                    url: s._key ? `${base}/subscriptions/${s._key}` : `${base}/subscriptions`,
                    method: s._key ? "PUT" : "POST",
                    body: { ...s, timeZone: zone },
                } as any);
                sub = null;
                $U.toast.open({ type: "success", message: $L.l5370 });
            }),
        saveAlert = () =>
            act("save", async () => {
                const a = alert!;
                await $U.http.query({
                    url: a._key ? `${base}/alerts/${a._key}` : `${base}/alerts`,
                    method: a._key ? "PUT" : "POST",
                    body: a,
                } as any);
                alert = null;
                $U.toast.open({ type: "success", message: $L.l5370 });
            }),
        remove = (kind: "alerts" | "subscriptions", key: string) =>
            act("delete", () => $U.http.query({ url: `${base}/${kind}/${key}`, method: "DELETE" } as any)),
        sendNow = (key: string) =>
            act(`send:${key}`, async () => {
                const r: any = await $U.http.query({ url: `${base}/subscriptions/${key}/send`, method: "POST" } as any);
                const d = r?.data ?? r;
                $U.toast.open(
                    d?.error
                        ? { type: "error", message: d.error }
                        : { type: "success", message: $L.l5371.replace("%who%", (d?.sent ?? []).join(", ") || "—") },
                );
            }),
        checkNow = (key: string) =>
            act(`run:${key}`, async () => {
                const r: any = await $U.http.query({ url: `${base}/alerts/${key}/run`, method: "POST" } as any);
                const d = r?.data ?? r;
                $U.toast.open(
                    d?.error
                        ? { type: "error", message: d.error }
                        : { type: d?.fired ? "warning" : "success", message: d?.fired ? $L.l5372 : $L.l5373 },
                );
            });

    $U.http
        .query<any>({ url: "/users", params: { limit: 500 }, background: true } as any)
        .then((u: any) => {
            people = ((u?.data ?? u ?? []) as Array<any>)
                .filter((x) => x.status != "inactive")
                .map((x) => ({ id: Number(x.id), name: x.name, email: x.email }));
        })
        .catch(() => undefined)
        .finally(m.redraw);
    $U.http
        .query<any>({ url: `${base}/delivery-groups`, background: true } as any)
        .then((r: any) => {
            const d = r?.data ?? r;
            groups = [...(d?.teams ?? []), ...(d?.roles ?? [])];
        })
        .catch(() => undefined)
        .finally(m.redraw);
    viewsApi
        .list(board)
        .then((v) => (views = v))
        .catch(() => undefined)
        .finally(m.redraw);
    load();
    if (attrs.widgetId) {
        alert = newAlert(attrs.widgetId);
        valueOf(alert.widgetId);
    }

    const history = (kind: Run["kind"], key?: string) =>
        runs
            .filter((r) => r.kind == kind && r.itemId == key)
            .slice(0, 3)
            .map((r) => (
                <li data-run data-error={r.error ? "" : undefined}>
                    <span>{when(r.at)}</span>
                    {r.error ? (
                        <span>{r.error}</span>
                    ) : kind == "alert" ? (
                        <span>
                            {shown(r.value, alerts.find((a) => a._key == r.itemId)?.format)} ·{" "}
                            {r.fired ? $L.l5374.replace("%who%", r.sent.join(", ") || "—") : r.met ? $L.l5375 : $L.l5376}
                        </span>
                    ) : (
                        <span>
                            {$L.l5374.replace("%who%", r.sent.join(", ") || "—")}
                            {r.attached ? ` · 📎 ${r.attached}` : ""}
                        </span>
                    )}
                    {r.skipped?.length > 0 && <small>{$L.l5377.replace("%who%", r.skipped.join(", "))}</small>}
                </li>
            ));

    /** "Saved view": the person's own views; none chosen = the board's default state */
    const viewPicker = (item: { viewId?: string | null }) => (
        <label data-wide data-view-picker>
            <span>{$L.l14426}</span>
            <select
                class="vp:select vp:select-sm"
                value={item.viewId ?? ""}
                onchange={(e: Event) => (item.viewId = (e.target as HTMLSelectElement).value || null)}
            >
                <option value="">{$L.l14427}</option>
                {views.map((v) => (
                    <option value={v.id}>{v.name}</option>
                ))}
            </select>
        </label>
    );

    const subEditor = (s: Subscription) => (
        <form
            data-delivery-editor
            onsubmit={(e: Event) => {
                e.preventDefault();
                saveSub();
            }}
        >
            {/** when it is sent: the same schedule picker as everything else (several schedules, each pausable) */}
            <div data-wide>{m(FormSchedule, { title: $L.l5378, target: s, field: "schedule", initial: "0 8 * * 1" })}</div>
            <div data-wide>
                <span>
                    {$L.l5382} <small>{$L.l5383}</small>
                </span>
                {m(People, {
                    ids: s.recipients,
                    groupIds: s.recipientGroups ?? [],
                    people,
                    groups,
                    search,
                    onChange: (ids, g) => ((s.recipients = ids), (s.recipientGroups = g)),
                })}
            </div>
            <label>
                <span>{$L.l5434}</span>
                <select class="vp:select vp:select-sm" value={s.attach ?? "pdf"} onchange={(e: Event) => (s.attach = (e.target as HTMLSelectElement).value as any)}>
                    <option value="pdf">{$L.l5435}</option>
                    <option value="pptx">{$L.l5436}</option>
                    <option value="none">{$L.l5437}</option>
                </select>
            </label>
            {viewPicker(s)}
            <label data-wide>
                <span>{$L.l5384}</span>
                <textarea
                    class="vp:textarea vp:textarea-sm"
                    rows={2}
                    maxlength={1000}
                    value={s.message ?? ""}
                    oninput={(e: InputEvent) => (s.message = (e.target as HTMLTextAreaElement).value)}
                />
            </label>
            <footer data-wide>
                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (sub = null)}>
                    {$L.l080}
                </button>
                <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" disabled={!!busy || !(s.recipients.length || s.recipientGroups?.length)}>
                    {$L.l5385}
                </button>
            </footer>
        </form>
    );

    const alertEditor = (a: Alert) => {
        const typed = toTyped(a.threshold, a.format);
        return (
            <form
                data-delivery-editor
                onsubmit={(e: Event) => {
                    e.preventDefault();
                    saveAlert();
                }}
            >
                <label data-wide>
                    <span>{$L.l5386}</span>
                    <select
                        class="vp:select vp:select-sm"
                        value={a.widgetId}
                        onchange={(e: Event) => {
                            const w = kpis.find((k) => k.id == (e.target as HTMLSelectElement).value);
                            a.widgetId = w?.id;
                            a.widgetName = w?.name;
                            a.format = w?.option?.format;
                            const v = Number(w?.option?.value);
                            if (Number.isFinite(v)) a.threshold = v;
                            valueOf(a.widgetId);
                        }}
                    >
                        {kpis.map((k) => (
                            <option value={k.id}>{k.name}</option>
                        ))}
                    </select>
                    <small data-current>
                        {current?.loading
                            ? $L.l5387
                            : current
                              ? $L.l5388.replace("%v%", shown(current.value, current.format ?? a.format))
                              : ""}
                    </small>
                </label>
                <label>
                    <span>{$L.l5389}</span>
                    <select class="vp:select vp:select-sm" value={a.op} onchange={(e: Event) => (a.op = (e.target as HTMLSelectElement).value)}>
                        {OPS.map(([op, words]) => (
                            <option value={op}>{words}</option>
                        ))}
                    </select>
                </label>
                <label>
                    <span>
                        {$L.l5390} {a.format?.startsWith("percent") && <small>%</small>}
                    </span>
                    <input
                        type="number"
                        step="any"
                        class="vp:input vp:input-sm"
                        value={String(typed)}
                        oninput={(e: InputEvent) => {
                            const v = Number((e.target as HTMLInputElement).value);
                            if (Number.isFinite(v)) a.threshold = fromTyped(v, a.format);
                        }}
                    />
                </label>
                <label>
                    <span>{$L.l5391}</span>
                    <select class="vp:select vp:select-sm" value={String(a.everyMinutes)} onchange={(e: Event) => (a.everyMinutes = Number((e.target as HTMLSelectElement).value))}>
                        {ALERT_INTERVALS.map((n) => (
                            <option value={String(n)}>{interval(n)}</option>
                        ))}
                    </select>
                </label>
                <label>
                    <span>{$L.l5392}</span>
                    <select class="vp:select vp:select-sm" value={a.mode} onchange={(e: Event) => (a.mode = (e.target as HTMLSelectElement).value as any)}>
                        <option value="change">{$L.l5393}</option>
                        <option value="always">{$L.l5394}</option>
                    </select>
                </label>
                <div data-wide>
                    <span>
                        {$L.l5382} <small>{$L.l5395}</small>
                    </span>
                    {m(People, {
                        ids: a.notify,
                        groupIds: a.notifyGroups ?? [],
                        people,
                        groups,
                        search,
                        onChange: (ids, g) => ((a.notify = ids), (a.notifyGroups = g)),
                    })}
                </div>
                {viewPicker(a)}
                <p data-wide data-summary>
                    {$L.l5396
                        .replace("%kpi%", a.widgetName ?? "")
                        .replace("%op%", OPS.find((o) => o[0] == a.op)?.[1] ?? a.op)
                        .replace("%v%", shown(a.threshold, a.format))
                        .replace("%every%", interval(a.everyMinutes))}
                </p>
                <footer data-wide>
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (alert = null)}>
                        {$L.l080}
                    </button>
                    <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" disabled={!!busy || !a.widgetId}>
                        {$L.l5385}
                    </button>
                </footer>
            </form>
        );
    };

    return {
        view: () => (
            <article class="BIBoardDeliveries" data-loading={loading ? "" : undefined}>
                <header>
                    <div>
                        <h3>{$L.l5359}</h3>
                        <small>{board.name}</small>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div data-delivery-body>
                    <nav role="tablist" data-delivery-tabs>
                        {(["subscriptions", "alerts"] as const).map((t) => (
                            <button type="button" role="tab" aria-selected={String(tab == t)} onclick={() => ((tab = t), (error = ""))}>
                                <i class={t == "subscriptions" ? "vp:i-[hugeicons--mail-send-01]" : "vp:i-[hugeicons--notification-03]"} />
                                {t == "subscriptions" ? $L.l5360 : $L.l5366}
                                <small>{t == "subscriptions" ? subs.length : alerts.length}</small>
                            </button>
                        ))}
                    </nav>
                    {error && <p data-delivery-error>{error}</p>}

                    {tab == "subscriptions" && [
                        <p data-delivery-hint>{$L.l5367}</p>,
                        sub ? (
                            subEditor(sub)
                        ) : (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-new-subscription onclick={() => ((sub = newSub()), (error = ""))}>
                                <i class="vp:i-[hugeicons--add-01]" />
                                {$L.l5368}
                            </button>
                        ),
                        <ul data-delivery-list>
                            {subs.map((s) => {
                                const mine = s.createdById == me;
                                return (
                                    <li data-delivery data-subscription data-paused={s.enabled ? undefined : ""}>
                                        <div data-delivery-head>
                                            <b>
                                                {mine
                                                    ? m(ScheduleStatus, {
                                                          item: { schedules: subscriptionSchedules(s, zone) },
                                                          // Pause / Resume one schedule of this subscription
                                                          save: (schedules) =>
                                                              $U.http.query({
                                                                  url: `${base}/subscriptions/${s._key}`,
                                                                  method: "PUT",
                                                                  body: { ...s, schedules, timeZone: zone },
                                                                  background: true,
                                                              } as any),
                                                          onSaved: () => load(),
                                                      })
                                                    : Array.isArray(s.schedules)
                                                      ? summarizeSchedules(s.schedules)
                                                      : cadence(s)}
                                            </b>
                                            {!s.enabled && <span data-badge>{$L.l5397}</span>}
                                            <span data-spacer />
                                            {mine && [
                                                <button type="button" class="vp:btn vp:btn-xs" disabled={!!busy} onclick={() => sendNow(s._key!)}>
                                                    {busy == `send:${s._key}` ? <i class="vp:i-[svg-spinners--ring-resize]" /> : <i class="vp:i-[hugeicons--mail-send-01]" />}
                                                    {$L.l5398}
                                                </button>,
                                                <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" onclick={() => (
                                                        (sub = {
                                                            ...s,
                                                            schedules: subscriptionSchedules(s, zone).map((x) => ({ ...x })),
                                                            recipients: [...s.recipients],
                                                            recipientGroups: [...(s.recipientGroups ?? [])],
                                                        }),
                                                        (error = "")
                                                    )}>
                                                    {$L.l044}
                                                </button>,
                                                <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost vp:text-error" disabled={!!busy} onclick={() => remove("subscriptions", s._key!)}>
                                                    {$L.l045}
                                                </button>,
                                            ]}
                                        </div>
                                        <small>
                                            {$L.l5399.replace("%who%", audience(s.recipients, s.recipientGroups))}
                                            {s.nextAt && s.enabled && ` · ${$L.l5400.replace("%when%", new Date(s.nextAt).toLocaleString(undefined, { weekday: "short", month: "short", day: "numeric", hour: "numeric", minute: "2-digit" }))}`}
                                            {` · ${$L.l5401.replace("%who%", s.createdBy ?? "")}`}
                                        </small>
                                        {s.message && <q>{s.message}</q>}
                                        {s.lastError && <p data-delivery-error>{s.lastError}</p>}
                                        <ul data-runs>{history("subscription", s._key)}</ul>
                                    </li>
                                );
                            })}
                        </ul>,
                    ]}

                    {tab == "alerts" && [
                        <p data-delivery-hint>{$L.l5369}</p>,
                        !kpis.length ? (
                            <p data-delivery-hint>{$L.l5402}</p>
                        ) : alert ? (
                            alertEditor(alert)
                        ) : (
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm vp:btn-primary"
                                data-new-alert
                                onclick={() => {
                                    alert = newAlert();
                                    error = "";
                                    valueOf(alert.widgetId);
                                }}
                            >
                                <i class="vp:i-[hugeicons--add-01]" />
                                {$L.l5403}
                            </button>
                        ),
                        <ul data-delivery-list>
                            {alerts.map((a) => {
                                const mine = a.createdById == me;
                                return (
                                    <li data-delivery data-alert data-state={a.state ?? "new"} data-paused={a.enabled ? undefined : ""}>
                                        <div data-delivery-head>
                                            <span data-state-dot />
                                            <b>
                                                {a.widgetName} {OPS.find((o) => o[0] == a.op)?.[1]} {shown(a.threshold, a.format)}
                                            </b>
                                            {a.lastValue != null && <span data-badge>{$L.l5404.replace("%v%", shown(a.lastValue, a.format))}</span>}
                                            {!a.enabled && <span data-badge>{$L.l5397}</span>}
                                            <span data-spacer />
                                            {mine && [
                                                <button type="button" class="vp:btn vp:btn-xs" disabled={!!busy} onclick={() => checkNow(a._key!)}>
                                                    {busy == `run:${a._key}` ? <i class="vp:i-[svg-spinners--ring-resize]" /> : <i class="vp:i-[hugeicons--play]" />}
                                                    {$L.l5405}
                                                </button>,
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-xs vp:btn-ghost"
                                                    onclick={() => {
                                                        alert = { ...a, notify: [...a.notify], notifyGroups: [...(a.notifyGroups ?? [])] };
                                                        error = "";
                                                        valueOf(a.widgetId);
                                                    }}
                                                >
                                                    {$L.l044}
                                                </button>,
                                                <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost vp:text-error" disabled={!!busy} onclick={() => remove("alerts", a._key!)}>
                                                    {$L.l045}
                                                </button>,
                                            ]}
                                        </div>
                                        <small>
                                            {$L.l5406.replace("%every%", interval(a.everyMinutes)).replace("%when%", when(a.lastRunAt))} ·{" "}
                                            {$L.l5399.replace(
                                                "%who%",
                                                a.notify.length || a.notifyGroups?.length ? audience(a.notify, a.notifyGroups) : nameOf(a.createdById!),
                                            )}{" "}
                                            ·{" "}
                                            {$L.l5401.replace("%who%", a.createdBy ?? "")}
                                        </small>
                                        {a.lastError && <p data-delivery-error>{a.lastError}</p>}
                                        <ul data-runs>{history("alert", a._key)}</ul>
                                    </li>
                                );
                            })}
                        </ul>,
                    ]}
                </div>
            </article>
        ),
    };
};
