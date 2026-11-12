import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { sentenceText } from "@modules/repositories/ProfileAdd";
import { openInvestigate } from "@modules/repositories/QualityInvestigate";

type Check = { column: string; columnId: string; type: string; conditions: Record<string, any>; severity: string; reason?: string };
type Finding = { kind: string; column?: string; level: string; title: string; detail: string; check?: Check };
type Report = { runs: number; findings: Finding[]; learned: Check[] };

const ICON: Record<string, string> = {
    volume: "vp:i-[tabler--chart-bar]",
    blanks: "vp:i-[tabler--square-dashed]",
    range: "vp:i-[tabler--arrows-vertical]",
    values: "vp:i-[tabler--tags]",
    freshness: "vp:i-[tabler--clock-pause]",
};

const dismissedKey = (tableId: any) => `vp.dq.dismissed.${tableId}`;
const readDismissed = (tableId: any): string[] => {
    try {
        return JSON.parse(localStorage.getItem(dismissedKey(tableId)) ?? "[]");
    } catch {
        return [];
    }
};

/**
 * The quality agent: it has watched every run of this table. It says what changed in the latest run (row count,
 * blanks, new highs and lows, new category values, data that stopped refreshing) and proposes the check that would
 * catch it next time; it also learned each number's normal range, so thresholds don't have to be typed.
 */
export const QualityAgent: m.ClosureComponent<{ entity: { id: any }; canEdit: boolean; onChange?: () => void }> = ({ attrs }) => {
    let report: Report | undefined,
        busy = "",
        dismissed = readDismissed(attrs.entity.id);
    const load = () =>
            $U.http
                .query({ url: $V.api.endpoints.repository.checksWatch, params: { id: attrs.entity.id }, background: true } as any)
                .then((r: any) => (report = r?.data ?? r))
                .catch(() => undefined)
                .finally(() => m.redraw()),
        adopt = (checks: Check[], key: string) => {
            busy = key;
            Promise.all(
                checks.map((c) =>
                    $U.http.query({ method: "POST", url: $V.api.endpoints.repository.checksAdopt, params: { id: attrs.entity.id }, body: c, background: true } as any),
                ),
            )
                .then(() => {
                    $U.toast.open({ type: "success", message: checks.length == 1 ? $L.l1588 : $L.l1589.replace("%n%", String(checks.length)) });
                    attrs.onChange?.();
                    return load();
                })
                .catch((e: any) => $U.toast.open({ type: "warning", message: e?.response?.message ?? $L.l104 }))
                .finally(() => ((busy = ""), m.redraw()));
        },
        dismiss = (f: Finding) => {
            dismissed = [...dismissed, f.title];
            try {
                localStorage.setItem(dismissedKey(attrs.entity.id), JSON.stringify(dismissed.slice(-50)));
            } catch {
                /* the dismissal still applies to this view */
            }
        };
    load();
    return {
        view: ({ attrs: { canEdit } }) => {
            if (!report || report.runs < 2) return null;
            const findings = report.findings.filter((f) => !dismissed.includes(f.title));
            return (
                <section data-quality-agent>
                    <header>
                        <i class="vp:i-[tabler--sparkles]" />
                        <div>
                            <b>{$L.l1580}</b>
                            <small>
                                {$L.l1581.replace("%n%", String(report.runs))}
                                {findings.length ? "" : ` · ${$L.l1582}`}
                            </small>
                        </div>
                        {canEdit && report.learned.length > 0 && (
                            <details data-learned>
                                <summary>{$L.l1583.replace("%n%", String(report.learned.length))}</summary>
                                <ul>
                                    {report.learned.map((c) => (
                                        <li>
                                            <span>{sentenceText(c as any)}</span>
                                            <small>{c.reason}</small>
                                        </li>
                                    ))}
                                </ul>
                                <button type="button" class="vp:btn vp:btn-xs vp:btn-primary" disabled={!!busy} onclick={() => adopt(report!.learned, "learned")}>
                                    <i class={busy == "learned" ? "vp:loading vp:loading-spinner vp:loading-xs" : "vp:i-[tabler--check]"} />
                                    {$L.l1584}
                                </button>
                            </details>
                        )}
                    </header>
                    {findings.length > 0 && (
                        <ul data-findings>
                            {findings.map((f) => (
                                <li data-level={f.level}>
                                    <i class={ICON[f.kind] ?? "vp:i-[tabler--eye]"} />
                                    <span>
                                        <b>{f.title}</b>
                                        <span>{f.detail}</span>
                                        {f.check && <small>{$L.l1585.replace("%c%", sentenceText(f.check as any))}</small>}
                                    </span>
                                    <span data-actions>
                                        {canEdit && f.check && (
                                            <button type="button" class="vp:btn vp:btn-xs" disabled={!!busy} onclick={() => adopt([f.check!], f.title)}>
                                                <i class={busy == f.title ? "vp:loading vp:loading-spinner vp:loading-xs" : "vp:i-[tabler--plus]"} />
                                                {$L.l1586}
                                            </button>
                                        )}
                                        {f.check && (
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-xs vp:btn-ghost"
                                                onclick={() => openInvestigate(attrs.entity, f.check!, attrs.onChange)}
                                            >
                                                <i class="vp:i-[tabler--search]" />
                                                {$L.l1618}
                                            </button>
                                        )}
                                        <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" onclick={() => dismiss(f)}>
                                            {$L.l1587}
                                        </button>
                                    </span>
                                </li>
                            ))}
                        </ul>
                    )}
                </section>
            );
        },
    };
};
