import m from "mithril";
import { $U } from "@core/utilities";
import { NoData } from "@elements/NoData";
import { SkeletonRecord } from "@elements/SkeletonRecord";

type Incident = { id: number; kind: string; status: string; openedAt: string; lastSeenAt: string; closedAt?: string; breaches: number; detail?: string; snoozedUntil?: string | null };
type Check = { checkedAt: string; ageMinutes?: number | null; rowCount?: number | null; maxAgeMinutes?: number | null; lowRows?: number | null; highRows?: number | null; freshnessBreach: boolean; volumeBreach: boolean; error?: string | null };
type MonitorState = {
    platform: string;
    metadataAvailable: boolean;
    cost?: { checksPerDay: number; unit: string; perDay: number; note: string } | null;
    monitor?: { id: number; freshnessOn: boolean; freshnessColumn?: string | null; maxAgeMinutes: number; volumeOn: boolean; volumeMode: string; minRows?: number | null; maxRows?: number | null; scheduleMinutes: number; lastCheckedAt?: string | null } | null;
    incidents: Incident[];
    history: Check[];
};
type Overview = { canEdit: boolean; table: { key: string; name: string; path?: string }; state: MonitorState };

const when = (s?: string | null) => (s ? new Date(s.endsWith("Z") ? s : s + "Z").toLocaleString() : "");
const SCHEDULES = [
    [5, "Every 5 minutes"],
    [15, "Every 15 minutes"],
    [60, "Every hour"],
    [360, "Every 6 hours"],
    [1440, "Every day"],
] as const;
const SNOOZES = [
    [1, "1 hour"],
    [4, "4 hours"],
    [24, "24 hours"],
    [168, "1 week"],
] as const;
const kindName = (k: string) => (k == "freshness" ? "Data freshness" : "Row volume");
const human = (min: number) => (min < 90 ? `${Math.round(min)} min` : min < 2880 ? `${Math.round(min / 6) / 10} h` : `${Math.round(min / 144) / 10} days`);

/** A small line chart of one measure against its limit(s): drawn from stored numbers only. */
const Chart = (title: string, unit: string, points: Array<{ at: number; v: number | null; lo?: number | null; hi?: number | null; bad: boolean }>) => {
    const real = points.filter((p) => p.v != null);
    if (real.length < 1) return <p class="vp:text-sm vp:opacity-70">{title}: no checks yet</p>;
    const W = 520,
        H = 130,
        P = 28;
    const xs = points.map((p) => p.at);
    const [x0, x1] = [Math.min(...xs), Math.max(...xs)];
    const vals = real.map((p) => p.v!).concat(points.flatMap((p) => [p.lo, p.hi].filter((x): x is number => x != null)));
    const y1 = Math.max(...vals, 1) * 1.1;
    const X = (t: number) => P + (x1 == x0 ? (W - 2 * P) / 2 : ((t - x0) / (x1 - x0)) * (W - 2 * P));
    const Y = (v: number) => H - P - (v / y1) * (H - 2 * P);
    const line = real.map((p, i) => `${i ? "L" : "M"}${X(p.at).toFixed(1)},${Y(p.v!).toFixed(1)}`).join(" ");
    const limit = (key: "lo" | "hi") => {
        const ps = points.filter((p) => p[key] != null);
        return ps.length ? ps.map((p, i) => `${i ? "L" : "M"}${X(p.at).toFixed(1)},${Y(p[key]!).toFixed(1)}`).join(" ") : "";
    };
    const last = real[real.length - 1];
    const breaches = points.filter((p) => p.bad).length;
    return (
        <figure class="vp:block" data-monitor-chart={title}>
            <figcaption class="vp:text-sm vp:font-semibold">{title}</figcaption>
            <svg viewBox={`0 0 ${W} ${H}`} role="img" class="vp:w-full" aria-label={`${title}: ${real.length} checks, latest ${Math.round(last.v!)} ${unit}, ${breaches} outside the limits`}>
                <title>{title}</title>
                <line x1={P} y1={H - P} x2={W - P} y2={H - P} stroke="currentColor" opacity="0.3" />
                {limit("hi") && <path d={limit("hi")} fill="none" stroke="#c2410c" stroke-width="1.5" stroke-dasharray="5 3" data-limit="high" />}
                {limit("lo") && <path d={limit("lo")} fill="none" stroke="#c2410c" stroke-width="1.5" stroke-dasharray="5 3" data-limit="low" />}
                <path d={line} fill="none" stroke="#1d4ed8" stroke-width="2" />
                {real.map((p) => (
                    <circle cx={X(p.at)} cy={Y(p.v!)} r={p.bad ? 4 : 2.5} fill={p.bad ? "#b91c1c" : "#1d4ed8"} data-point={p.bad ? "breach" : "ok"} />
                ))}
                <text x={P} y={12} font-size="10" fill="currentColor" opacity="0.7">{`${Math.round(y1)} ${unit}`}</text>
            </svg>
            <p class="vp:text-xs vp:opacity-60">Dashed line: the limit. Red points: outside it.</p>
        </figure>
    );
};

/** Table › Monitor: freshness and row volume checks, their incidents and history. */
export const RepositoryMonitor: m.ClosureComponent<{ state: VPTypeApp.ArchetypeState<Overview>; entity: { id: string } }> = ({ attrs }) => {
    const { state, entity } = attrs;
    let busy = false,
        message = "",
        ready = false;
    const f = { freshnessOn: true, source: "column", column: "", ageValue: 24, ageUnit: 60, volumeOn: true, volumeMode: "learned", minRows: "", maxRows: "", schedule: 60 };
    const load = () => state.get({ options: { background: true } } as any).catch(() => null);
    state.touched || load();

    const fill = (s: MonitorState) => {
        const mon = s.monitor;
        if (!mon) {
            f.source = s.metadataAvailable ? "metadata" : "column";
            return;
        }
        f.freshnessOn = mon.freshnessOn;
        f.source = mon.freshnessColumn ? "column" : "metadata";
        f.column = mon.freshnessColumn ?? "";
        const unit = mon.maxAgeMinutes % 1440 == 0 ? 1440 : mon.maxAgeMinutes % 60 == 0 ? 60 : 1;
        [f.ageUnit, f.ageValue] = [unit, mon.maxAgeMinutes / unit];
        f.volumeOn = mon.volumeOn;
        f.volumeMode = mon.volumeMode;
        f.minRows = mon.minRows?.toString() ?? "";
        f.maxRows = mon.maxRows?.toString() ?? "";
        f.schedule = mon.scheduleMinutes;
    };
    const call = (method: string, url: string, params: any, body?: any) =>
        $U.http.query<any>({ method, url, params, body, background: true } as any).then((r: any) => r?.data ?? r);
    const done = async (text: string) => {
        await load();
        message = text;
        busy = false;
        m.redraw();
    };
    const fail = (e: any) => {
        const said = [e?.response?.message, e?.response?.error, e?.message].find((x) => typeof x == "string" && x);
        message = said ?? "That did not work.";
        busy = false;
        m.redraw();
    };
    const save = async () => {
        busy = true;
        message = "";
        m.redraw();
        try {
            await call("PUT", "/monitors/table/:id", { id: entity.id }, {
                freshnessOn: f.freshnessOn,
                freshnessColumn: f.freshnessOn && f.source == "column" ? f.column.trim() : null,
                maxAgeMinutes: Math.round(Number(f.ageValue) * f.ageUnit),
                volumeOn: f.volumeOn,
                volumeMode: f.volumeMode,
                minRows: f.volumeMode == "fixed" && f.minRows !== "" ? Number(f.minRows) : null,
                maxRows: f.volumeMode == "fixed" && f.maxRows !== "" ? Number(f.maxRows) : null,
                scheduleMinutes: f.schedule,
            });
            const r = await call("POST", "/monitors/table/:id/run", { id: entity.id });
            await done(r?.error ? `Saved. The first check could not run: ${r.error}` : "Saved. The first check ran.");
        } catch (e) {
            fail(e);
        }
    };
    const runNow = () => {
        busy = true;
        call("POST", "/monitors/table/:id/run", { id: entity.id }).then((r) => done(r?.error ? `The check could not run: ${r.error}` : "Checked just now.")).catch(fail);
    };
    const off = () => {
        busy = true;
        call("DELETE", "/monitors/table/:id", { id: entity.id }).then(() => (ready = false, done("Monitor is off."))).catch(fail);
    };
    const snooze = (i: Incident, hours: number) => {
        busy = true;
        call("POST", "/monitors/table/:id/incidents/:incident/snooze", { id: entity.id, incident: i.id }, { hours }).then(() => done(`Snoozed for ${SNOOZES.find((s) => s[0] == hours)?.[1]}.`)).catch(fail);
    };

    return {
        view: () => {
            const data = state.data as Overview | undefined | null;
            if (!state.touched) return m(SkeletonRecord);
            if (!data) return m(NoData, { state });
            const s = data.state;
            if (!ready) (fill(s), (ready = true));
            const mon = s.monitor;
            const can = data.canEdit;
            const cost = s.cost ? { per: s.cost.perDay / s.cost.checksPerDay, checks: Math.max(1, Math.floor(1440 / f.schedule)), unit: s.cost.unit, note: s.cost.note } : null;
            const hist = s.history.map((c) => ({ at: +new Date(c.checkedAt.endsWith("Z") ? c.checkedAt : c.checkedAt + "Z"), c }));
            const ok = hist.filter((h) => !h.c.error);
            return (
                <div class="vp:flex vp:flex-col vp:gap-4 vp:p-5" data-monitor>
                    <div class="vp:flex vp:items-center vp:gap-2">
                        <h3 class="vp:font-bold vp:mr-auto">Monitor</h3>
                        {mon && <span class="vp:badge vp:badge-sm vp:badge-success" data-monitor-on>On</span>}
                        {mon?.lastCheckedAt && <span class="vp:text-xs vp:opacity-70">Last check {when(mon.lastCheckedAt)}</span>}
                    </div>
                    {!can && (
                        <p class="vp:text-sm vp:opacity-80" data-monitor-readonly>
                            You can see this monitor but not change it. Ask the table's owner.
                        </p>
                    )}
                    {message && (
                        <p class="vp:text-sm" role="status" data-monitor-message>
                            {message}
                        </p>
                    )}
                    {can && (
                        <div class="vp:border vp:rounded vp:p-3 vp:block" data-monitor-form>
                            <label class="vp:flex vp:items-center vp:gap-2 vp:text-sm vp:font-semibold">
                                <input type="checkbox" class="vp:checkbox vp:checkbox-sm" data-freshness-on checked={f.freshnessOn} onchange={(e: any) => (f.freshnessOn = e.target.checked)} />
                                Freshness: warn when the newest data is older than
                            </label>
                            {f.freshnessOn && (
                                <div class="vp:flex vp:gap-2 vp:items-end vp:flex-wrap vp:mt-2">
                                    <label class="vp:flex vp:flex-col vp:text-sm">
                                        Maximum age
                                        <span class="vp:flex vp:gap-1">
                                            <input type="number" min="1" class="vp:input vp:input-sm vp:w-24" data-max-age value={f.ageValue} oninput={(e: any) => (f.ageValue = e.target.value)} />
                                            <select class="vp:select vp:select-sm" data-max-age-unit onchange={(e: any) => (f.ageUnit = Number(e.target.value))}>
                                                <option value="1" selected={f.ageUnit == 1}>minutes</option>
                                                <option value="60" selected={f.ageUnit == 60}>hours</option>
                                                <option value="1440" selected={f.ageUnit == 1440}>days</option>
                                            </select>
                                        </span>
                                    </label>
                                    <label class="vp:flex vp:flex-col vp:text-sm">
                                        Measured from
                                        <select class="vp:select vp:select-sm" data-freshness-source onchange={(e: any) => (f.source = e.target.value)}>
                                            <option value="column" selected={f.source == "column"}>A timestamp column</option>
                                            {s.metadataAvailable && (
                                                <option value="metadata" selected={f.source == "metadata"}>
                                                    Platform metadata
                                                </option>
                                            )}
                                        </select>
                                    </label>
                                    {f.source == "column" && (
                                        <label class="vp:flex vp:flex-col vp:text-sm">
                                            Column
                                            <input class="vp:input vp:input-sm" data-freshness-column placeholder="loaded_at" value={f.column} oninput={(e: any) => (f.column = e.target.value)} />
                                        </label>
                                    )}
                                </div>
                            )}
                            {!s.metadataAvailable && f.freshnessOn && <p class="vp:text-xs vp:opacity-60 vp:mt-1">Platform metadata is not available for this source, so freshness uses a timestamp column.</p>}
                            <label class="vp:flex vp:items-center vp:gap-2 vp:text-sm vp:font-semibold vp:mt-4">
                                <input type="checkbox" class="vp:checkbox vp:checkbox-sm" data-volume-on checked={f.volumeOn} onchange={(e: any) => (f.volumeOn = e.target.checked)} />
                                Row volume: warn when the row count leaves its range
                            </label>
                            {f.volumeOn && (
                                <div class="vp:flex vp:gap-2 vp:items-end vp:flex-wrap vp:mt-2">
                                    <label class="vp:flex vp:flex-col vp:text-sm">
                                        Range
                                        <select class="vp:select vp:select-sm" data-volume-mode onchange={(e: any) => (f.volumeMode = e.target.value)}>
                                            <option value="learned" selected={f.volumeMode == "learned"}>Learned from past checks</option>
                                            <option value="fixed" selected={f.volumeMode == "fixed"}>Fixed minimum and maximum</option>
                                        </select>
                                    </label>
                                    {f.volumeMode == "fixed" && (
                                        <>
                                            <label class="vp:flex vp:flex-col vp:text-sm">
                                                Minimum rows
                                                <input type="number" min="0" class="vp:input vp:input-sm vp:w-32" data-min-rows value={f.minRows} oninput={(e: any) => (f.minRows = e.target.value)} />
                                            </label>
                                            <label class="vp:flex vp:flex-col vp:text-sm">
                                                Maximum rows
                                                <input type="number" min="0" class="vp:input vp:input-sm vp:w-32" data-max-rows value={f.maxRows} oninput={(e: any) => (f.maxRows = e.target.value)} />
                                            </label>
                                        </>
                                    )}
                                </div>
                            )}
                            {f.volumeOn && f.volumeMode == "learned" && <p class="vp:text-xs vp:opacity-60 vp:mt-1">Learned ranges start after 5 checks.</p>}
                            <label class="vp:flex vp:flex-col vp:text-sm vp:mt-4 vp:w-60">
                                Check
                                <select class="vp:select vp:select-sm" data-schedule onchange={(e: any) => (f.schedule = Number(e.target.value))}>
                                    {SCHEDULES.map(([v, l]) => (
                                        <option value={v} selected={f.schedule == v}>
                                            {l}
                                        </option>
                                    ))}
                                </select>
                            </label>
                            {cost && (
                                <div class="vp:alert vp:mt-3 vp:block" data-monitor-cost>
                                    <strong>
                                        Estimated cost: about {Math.round(cost.per * cost.checks * 1000) / 1000} {cost.unit}
                                    </strong>
                                    <span class="vp:block vp:text-sm">
                                        {cost.checks} checks a day. {cost.note}
                                    </span>
                                </div>
                            )}
                            <div class="vp:flex vp:gap-2 vp:mt-3">
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-monitor-enable disabled={busy || (!f.freshnessOn && !f.volumeOn)} onclick={save}>
                                    {mon ? "Save changes" : "Enable"}
                                </button>
                                {mon && (
                                    <>
                                        <button type="button" class="vp:btn vp:btn-sm" data-monitor-run disabled={busy} onclick={runNow}>
                                            Check now
                                        </button>
                                        <button type="button" class="vp:btn vp:btn-sm" data-monitor-off disabled={busy} onclick={off}>
                                            Turn off
                                        </button>
                                    </>
                                )}
                            </div>
                        </div>
                    )}
                    {mon && (
                        <section data-monitor-incidents>
                            <h4 class="vp:font-semibold vp:mb-2">Incidents</h4>
                            {s.incidents.length == 0 ? (
                                <p class="vp:text-sm vp:opacity-70" data-no-incidents>
                                    No incidents. The data is within its limits.
                                </p>
                            ) : (
                                s.incidents.map((i) => (
                                    <div class="vp:border vp:rounded vp:p-3 vp:block vp:mb-2" data-incident data-incident-kind={i.kind} data-incident-status={i.status}>
                                        <div class="vp:flex vp:items-center vp:gap-2 vp:flex-wrap">
                                            <strong>{kindName(i.kind)}</strong>
                                            <span class={`vp:badge vp:badge-sm ${i.status == "Open" ? "vp:badge-warning" : "vp:badge-success"}`}>{i.status == "Open" ? "Open" : "Closed on recovery"}</span>
                                            <span class="vp:text-xs vp:opacity-70">
                                                Since {when(i.openedAt)} · {i.breaches} breaching check{i.breaches == 1 ? "" : "s"}
                                                {i.closedAt ? ` · closed ${when(i.closedAt)}` : ""}
                                            </span>
                                            {i.status == "Open" && can && (
                                                <label class="vp:ml-auto vp:flex vp:items-center vp:gap-1 vp:text-sm">
                                                    Snooze
                                                    <select class="vp:select vp:select-xs" data-snooze disabled={busy} onchange={(e: any) => e.target.value && snooze(i, Number(e.target.value))}>
                                                        <option value="">…</option>
                                                        {SNOOZES.map(([v, l]) => (
                                                            <option value={v}>{l}</option>
                                                        ))}
                                                    </select>
                                                </label>
                                            )}
                                        </div>
                                        {i.detail && <p class="vp:text-sm vp:mt-1">{i.detail}</p>}
                                        {i.status == "Open" && i.snoozedUntil && (
                                            <p class="vp:text-sm vp:mt-1" data-snoozed-until>
                                                Snoozed until {when(i.snoozedUntil)}. No notices until then; the warning stays on boards while the data is stale.
                                            </p>
                                        )}
                                    </div>
                                ))
                            )}
                        </section>
                    )}
                    {mon && (
                        <section data-monitor-history class="vp:flex vp:flex-col vp:gap-3">
                            <h4 class="vp:font-semibold">History</h4>
                            {Chart(
                                "Data age (minutes)",
                                "min",
                                ok.map((h) => ({ at: h.at, v: h.c.ageMinutes ?? null, hi: h.c.maxAgeMinutes, bad: h.c.freshnessBreach })),
                            )}
                            {Chart(
                                "Row count",
                                "rows",
                                ok.map((h) => ({ at: h.at, v: h.c.rowCount ?? null, lo: h.c.lowRows, hi: h.c.highRows, bad: h.c.volumeBreach })),
                            )}
                            {s.history.some((c) => c.error) && <p class="vp:text-xs vp:opacity-70">{s.history.filter((c) => c.error).length} check(s) could not read the source and are not drawn. Latest age: {ok.length && ok[ok.length - 1].c.ageMinutes != null ? human(ok[ok.length - 1].c.ageMinutes!) : "unknown"}.</p>}
                        </section>
                    )}
                </div>
            );
        },
    };
};
