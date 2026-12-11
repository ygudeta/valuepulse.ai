import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { openInvestigate } from "@modules/repositories/QualityInvestigate";
import { QualityIssue } from "@modules/repositories/QualityIssue";

type Quality = VPTypeRepositories.RepositoryQuality;
type Check = NonNullable<Quality["checks"]>[number];

/**
 * fit: everything passed · caution: a warning failed (or a check couldn't run) · stop: a blocking check failed ·
 * failed: the last run itself failed
 */
export const qualityVerdict = (q: Quality): "fit" | "caution" | "stop" | "failed" => {
    const r = q.lastRun;
    if (!r) return "caution";
    if (r.status == "failed") return "failed";
    if (r.blockingFailed > 0) return "stop";
    if (r.failed > 0 || r.errors > 0) return "caution";
    return "fit";
};

const VERDICT: Record<string, [string, string]> = {
    fit: ["vp:i-[tabler--circle-check-filled]", $L.l1544],
    caution: ["vp:i-[tabler--alert-triangle-filled]", $L.l1545],
    stop: ["vp:i-[tabler--circle-x-filled]", $L.l1546],
    failed: ["vp:i-[tabler--plug-connected-x]", $L.l1547],
};

const TYPE_LABEL: Record<string, string> = {
    completeness: $L.l1490,
    uniqueness: $L.l1491,
    plausibility: $L.l1492,
    accuracy: $L.l1492,
    conformity: $L.l1493,
    timeliness: $L.l1495,
    validity: $L.l1496,
    integrity: $L.l1496,
};

const CheckRow = (c: Check, why?: (c: Check) => void, tableId?: any, onChange?: () => void) => (
    <li data-check={c.status} data-sev={c.severity}>
        <i
            class={
                c.status == "Success"
                    ? "vp:i-[tabler--check]"
                    : c.status == "Failed"
                      ? "vp:i-[tabler--x]"
                      : c.status == "Error"
                        ? "vp:i-[tabler--alert-circle]"
                        : "vp:i-[tabler--minus]"
            }
        />
        <span>
            <b>{c.column}</b> <small>{TYPE_LABEL[c.type] ?? c.type}</small>
            {c.severity == "blocking" && <em>{$L.l1528}</em>}
            <span>{c.detail}</span>
            {tableId != null && m(QualityIssue, { check: c, tableId, onChange })}
        </span>
        {why && c.status == "Failed" && (
            <button type="button" class="vp:btn vp:btn-xs" data-why onclick={() => why(c)}>
                <i class="vp:i-[tabler--sparkles]" />
                {$L.l1617}
            </button>
        )}
    </li>
);

/**
 * The answer first: can this table be used? Then what failed, in plain words, worst first; what passed folds away.
 */
export const QualityVerdict: m.ClosureComponent<{ quality: Quality; entity: { id: any }; onEdit?: () => void; onRan?: () => void; compact?: boolean }> = () => {
    let running = false;
    return {
        view: ({ attrs: { quality: q, entity, onEdit, onRan, compact } }) => {
            const v = qualityVerdict(q),
                r = q.lastRun!,
                checks = q.checks ?? [],
                problems = checks.filter((c) => c.status == "Failed" || c.status == "Error"),
                passed = checks.filter((c) => c.status == "Success"),
                accepted = checks.filter((c) => c.status == "Accepted"),
                other = checks.filter((c) => c.status == "Unsupported" || c.status == "Skipped"),
                run = () => {
                    running = true;
                    $U.http
                        .query({ method: "POST", url: $V.api.endpoints.repository.checksRun, params: { id: entity.id }, background: true } as any)
                        .then(() => {
                            $U.toast.open({ type: "success", message: $L.l1548 });
                            // the run is queued; refresh once it has had time to finish
                            setTimeout(() => onRan?.(), 15000);
                        })
                        .catch((e: any) => $U.toast.open({ type: "warning", message: e?.response?.message ?? $L.l104 }))
                        .finally(() => ((running = false), m.redraw()));
                };
            return (
                <section data-quality-verdict={v} data-compact={compact ? "true" : undefined}>
                    {!compact && (                    <header>
                        <i class={VERDICT[v][0]} />
                        <div>
                            <b>{VERDICT[v][1]}</b>
                            <small>
                                {r.status == "failed"
                                    ? r.error || $L.l1549
                                    : $L.l1550
                                          .replace("%p%", String(r.passed))
                                          .replace("%t%", String(r.passed + r.failed + r.errors))
                                          .replace("%rows%", (r.rows ?? 0).toLocaleString())}
                                {" · "}
                                {$L.l1551.replace("%when%", $U.date.humanized(r.at))}
                            </small>
                        </div>
                        {onEdit && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={onEdit}>
                                <i class="vp:i-[tabler--list-check]" />
                                {$L.l1552}
                            </button>
                        )}
                        <button type="button" class="vp:btn vp:btn-sm" disabled={running} onclick={run}>
                            <i class={running ? "vp:loading vp:loading-spinner vp:loading-xs" : "vp:i-[tabler--player-play]"} />
                            {$L.l1553}
                        </button>
                    </header>
                    )}
                    {problems.length > 0 && (
                        <ul data-checks-list>
                            {problems.map((c) =>
                                CheckRow(
                                    c,
                                    (x) =>
                                        openInvestigate(
                                            entity,
                                            { column: x.column, columnId: x.columnId, type: x.type, conditions: x.conditions, severity: x.severity },
                                            onRan,
                                        ),
                                    entity.id,
                                    onRan,
                                ),
                            )}
                        </ul>
                    )}
                    {accepted.length > 0 && (
                        <details data-checks-passed>
                            <summary>{$L.l1633.replace("%n%", String(accepted.length))}</summary>
                            <ul data-checks-list>{accepted.map((c) => CheckRow(c, undefined, entity.id, onRan))}</ul>
                        </details>
                    )}
                    {passed.length > 0 && (
                        <details data-checks-passed>
                            <summary>{passed.length == 1 ? $L.l1579 : $L.l1554.replace("%n%", String(passed.length))}</summary>
                            <ul data-checks-list>{passed.map((c) => CheckRow(c))}</ul>
                        </details>
                    )}
                    {other.length > 0 && (
                        <details data-checks-passed>
                            <summary>{$L.l1555.replace("%n%", String(other.length))}</summary>
                            <ul data-checks-list>{other.map((c) => CheckRow(c))}</ul>
                        </details>
                    )}
                </section>
            );
        },
    };
};
