import m from "mithril";
import { isPaused, readSchedules, scheduleText, type StoredSchedule } from "@core/schedule";
import { ScheduleStatus } from "@elements/ScheduleStatus";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { ProfileAdd } from "@modules/repositories/ProfileAdd";
import { QualityVerdict } from "./QualityVerdict";
import { QualityReportLoader } from "./QualityReport";
import { QualityTrends } from "./QualityTrends";

interface RepositoryQuality {
    entity: VPTypeRepositories.RepositoryCompound;
    state: VPTypeApp.ArchetypeState<VPTypeRepositories.RepositoryQuality>;
    dialog: VPTypeApp.DialogAttributes;
}

type Summary = {
    key: string;
    createdAt: string;
    status: string;
    verdict: "usable" | "caution" | "stop";
    text: string;
    rows: number;
    previousRows?: number;
    checks: { passed: number; failed: number; blockingFailed: number; accepted: number };
    drift: number;
};
type Reports = {
    definition: null | {
        key: string;
        name: string;
        purpose?: string;
        audience?: string;
        schedule?: StoredSchedule | null;
        schedules?: Array<StoredSchedule & { id?: string }> | null;
        owner?: string;
        nextRun?: string;
        retention: { summaryDays: number; detailDays: number };
    };
    reports: Summary[];
};

/** "Every day at 6:00 AM" from the schedule (the same sentence the schedule picker shows). */
export const cadenceText = (cron?: string, timezone?: string) => (cron ? scheduleText(cron, timezone) : $L.l1680);

/**
 * The Quality tab: the table's quality report. Its definition (what, for whom, when) on top; on the left the history
 * of reports, each with its bottom line; on the right the selected report. The latest report also lists the live
 * checks, with Why?, Assign and Accept.
 */
export const RepositoryQuality: m.ClosureComponent<RepositoryQuality> = ({ attrs }) => {
    const { state, entity } = attrs;
    let reports: Reports | undefined,
        selected = "",
        mode: "" | "trends" | "reports" = "",
        running = false;
    const loadReports = () =>
            $U.http
                .query({ url: $V.api.endpoints.repository.reports, params: { id: entity.id }, background: true } as any)
                .then((r: any) => {
                    reports = r?.data ?? r;
                    if (!reports!.reports.some((x) => x.key == selected)) selected = reports!.reports[0]?.key ?? "";
                })
                .catch(() => (reports = { definition: null, reports: [] }))
                .finally(() => m.redraw()),
        refresh = () => (state.get(), loadReports()),
        run = () => {
            running = true;
            $U.http
                .query({ method: "POST", url: $V.api.endpoints.repository.checksRun, params: { id: entity.id }, background: true } as any)
                .then(() => {
                    $U.toast.open({ type: "success", message: $L.l1682 });
                    setTimeout(refresh, 30000);
                })
                .catch((e: any) => $U.toast.open({ type: "warning", message: e?.response?.message ?? $L.l104 }))
                .finally(() => ((running = false), m.redraw()));
        };
    state.touched || state.get();
    loadReports();
    return {
        view: () => {
            const quality = state.data;
            if (!state.touched || !reports) return m(SkeletonRecord);
            if (!quality) return m(NoData, { state });
            const canAdd = $U.auth.can($A.permissions.repositoryQualityProfileCreate, $A.scopes.repositories, entity),
                openWizard = () => $U.dialog.open(ProfileAdd, { entity, callback: refresh }),
                def = reports.definition,
                list = reports.reports,
                current = list.find((x) => x.key == selected) ?? list[0],
                isLatest = !!current && current.key == list[0]?.key,
                // across runs first once there is something to compare; one report otherwise
                view = mode || (list.filter((x) => x.status != "failed").length >= 2 ? "trends" : "reports");

            // no report yet: one next step
            if (!def)
                return (
                    <div data-quality-empty>
                        <i class="vp:i-[tabler--report-analytics]" />
                        <b>{$L.l1683}</b>
                        <p>{$L.l1684}</p>
                        {canAdd && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" onclick={openWizard}>
                                <i class="vp:i-[tabler--plus]" />
                                {$L.l1685}
                            </button>
                        )}
                    </div>
                );

            return (
                <div class="vp:sh-record-grid" data-quality-reports>
                    {/** the report definition */}
                    <header data-report-def>
                        <div>
                            <b>{def.name}</b>
                            <small>
                                {m(ScheduleStatus, {
                                    item: def,
                                    // Pause / Resume one of this report's schedules
                                    save: canAdd
                                        ? (schedules) =>
                                              $U.http.query({
                                                  method: "PUT",
                                                  url: $V.api.endpoints.repository.profileSchedules,
                                                  params: { id: entity.id, profileId: def.key },
                                                  body: { schedules },
                                                  background: true,
                                              } as any)
                                        : undefined,
                                    onSaved: () => loadReports(),
                                })}
                                {def.nextRun && readSchedules(def).some((s) => !isPaused(s)) && ` · ${$L.l1686.replace("%t%", new Date(def.nextRun).toLocaleString())}`}
                                {def.owner && ` · ${$L.l1625.replace("%n%", def.owner)}`}
                                {def.audience && ` · ${$L.l1687.replace("%a%", def.audience)}`}
                            </small>
                            {def.purpose && <p>{def.purpose}</p>}
                        </div>
                        {list.length > 0 && (
                            <div class="vp:join" data-view-switch>
                                {(["trends", "reports"] as const).map((v) => (
                                    <button
                                        type="button"
                                        class="vp:join-item vp:btn vp:btn-sm"
                                        aria-pressed={view == v ? "true" : "false"}
                                        onclick={() => (mode = v)}
                                    >
                                        <i class={v == "trends" ? "vp:i-[tabler--chart-line]" : "vp:i-[tabler--file-report]"} />
                                        {v == "trends" ? $L.l1763 : $L.l1764}
                                    </button>
                                ))}
                            </div>
                        )}
                        {canAdd && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={openWizard}>
                                <i class="vp:i-[tabler--settings]" />
                                {$L.l1688}
                            </button>
                        )}
                        <button type="button" class="vp:btn vp:btn-sm" disabled={running} onclick={run}>
                            <i class={running ? "vp:loading vp:loading-spinner vp:loading-xs" : "vp:i-[tabler--player-play]"} />
                            {$L.l1689}
                        </button>
                    </header>

                    {!list.length ? (
                        <p data-checks-empty>{$L.l1690}</p>
                    ) : view == "trends" ? (
                        <div data-trends-wrap>{m(QualityTrends, { tableId: entity.id, onOpen: (k: string) => ((selected = k), (mode = "reports")) })}</div>
                    ) : (
                        <div data-report-layout>
                            {/** history: one line per report, its bottom line */}
                            <nav data-report-history>
                                <h5>{$L.l1691.replace("%n%", String(list.length))}</h5>
                                <ol>
                                    {list.map((r, i) => {
                                        const d = r.previousRows != null ? r.rows - r.previousRows : null;
                                        return (
                                            <li>
                                                <button
                                                    type="button"
                                                    data-verdict={r.status == "failed" ? "failed" : r.verdict}
                                                    aria-current={current?.key == r.key ? "true" : undefined}
                                                    onclick={() => (selected = r.key)}
                                                >
                                                    <i />
                                                    <span>
                                                        <b>
                                                            {new Date(r.createdAt).toLocaleDateString(undefined, { month: "short", day: "numeric" })}{" "}
                                                            <small>{new Date(r.createdAt).toLocaleTimeString(undefined, { hour: "2-digit", minute: "2-digit" })}</small>
                                                            {i == 0 && <em>{$L.l1692}</em>}
                                                        </b>
                                                        <small>{r.text}</small>
                                                        <small data-meta>
                                                            {r.rows.toLocaleString()} {$L.l1693}
                                                            {d ? ` (${d > 0 ? "+" : "−"}${Math.abs(d).toLocaleString()})` : ""}
                                                            {r.drift ? ` · ${$L.l1694.replace("%n%", String(r.drift))}` : ""}
                                                            {r.checks.failed ? ` · ${$L.l1657.replace("%n%", String(r.checks.failed))}` : ""}
                                                        </small>
                                                    </span>
                                                </button>
                                            </li>
                                        );
                                    })}
                                </ol>
                            </nav>
                            {/** the selected report */}
                            <div data-report-main>
                                {current &&
                                    m(QualityReportLoader, {
                                        tableId: entity.id,
                                        reportKey: current.key,
                                        history: list.filter((x) => x.status != "failed").map((x) => ({ createdAt: x.createdAt, rows: x.rows })),
                                    })}
                                {/** the live checks (latest report only): Why?, Assign, Accept */}
                                {isLatest && quality.lastRun && (
                                    <section data-report-section>
                                        <h5>{$L.l1695}</h5>
                                        {m(QualityVerdict, { quality, entity, onRan: refresh, compact: true })}
                                    </section>
                                )}
                            </div>
                        </div>
                    )}
                </div>
            );
        },
    };
};
