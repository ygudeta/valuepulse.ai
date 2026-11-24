import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";
import { sentenceText } from "@modules/repositories/ProfileAdd";

export type InvestigateCheck = { column: string; columnId?: string; type: string; conditions?: Record<string, any>; severity?: string };

interface QualityInvestigate extends VPTypeApp.DialogAttributes {
    entity: { id: any; name?: string };
    check: InvestigateCheck;
    /** called after the check was changed from here (the tab reloads) */
    onChange?: () => void;
}

type Result = {
    investigation: {
        total: number;
        failing?: number;
        newest?: string;
        rows: string[][];
        columns: string[];
        patterns: Array<{ text: string }>;
        values: Array<{ value: string; rows: number }>;
        explanation: string;
        cause?: string;
        proposal?: { kind: "fix-data" | "change-check" | "accept"; text: string; conditions?: Record<string, any> };
    };
    impact: Array<{ id: string; name: string; products: string[]; widgets: string[] }>;
};

/**
 * "Why did this fail?": the agent reads the failing rows in the warehouse, says what they share, names the values
 * that broke a list, explains it in plain words, proposes a fix (applied in one click when it's a change to the check),
 * and lists the dashboards that read this data.
 */
export const QualityInvestigate: m.ClosureComponent<QualityInvestigate> = ({ attrs }) => {
    let result: Result | undefined,
        error = "",
        applying = false,
        applied = false;
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "large";
    $U.http
        .query({
            method: "POST",
            url: $V.api.endpoints.repository.checksInvestigate,
            params: { id: attrs.entity.id },
            body: { column: attrs.check.column, type: attrs.check.type, conditions: attrs.check.conditions ?? {} },
            background: true,
        } as any)
        .then((r: any) => (result = r?.data ?? r))
        .catch((e: any) => (error = e?.response?.message ?? $L.l104))
        .finally(() => m.redraw());

    const apply = (conditions: Record<string, any>) => {
        if (!attrs.check.columnId) return;
        applying = true;
        $U.http
            .query({
                method: "POST",
                url: $V.api.endpoints.repository.checksAdopt,
                params: { id: attrs.entity.id },
                body: { column: attrs.check.column, columnId: attrs.check.columnId, type: attrs.check.type, conditions, severity: attrs.check.severity ?? "warning", reason: "Changed after investigating a failure" },
                background: true,
            } as any)
            .then(() => {
                applied = true;
                $U.toast.open({ type: "success", message: $L.l1600 });
                attrs.onChange?.();
            })
            .catch((e: any) => $U.toast.open({ type: "warning", message: e?.response?.message ?? $L.l104 }))
            .finally(() => ((applying = false), m.redraw()));
    };

    return {
        view: () => {
            const c = attrs.check,
                inv = result?.investigation,
                p = inv?.proposal,
                usesColumn = (result?.impact ?? []).filter((b) => b.widgets.length),
                readsTable = (result?.impact ?? []).filter((b) => !b.widgets.length);
            return (
                <article data-investigate>
                    <header>
                        <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l1601}</h3>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <div data-investigate-body>
                        <p data-investigate-check>
                            <i class="vp:i-[tabler--x]" />
                            {sentenceText({ column: c.column, type: c.type, conditions: c.conditions ?? {} })}
                        </p>
                        {!result && !error && (
                            <p data-investigate-wait>
                                <span class="vp:loading vp:loading-dots vp:loading-sm" />
                                {$L.l1602}
                            </p>
                        )}
                        {error && <p data-checks-error>{error}</p>}
                        {inv && (
                            <>
                                {/** The agent's read, then its proposal */}
                                <section data-investigate-answer>
                                    <i class="vp:i-[tabler--sparkles]" />
                                    <div>
                                        <p>{inv.explanation}</p>
                                        {inv.cause && (
                                            <p>
                                                <b>{$L.l1603}</b> {inv.cause}
                                            </p>
                                        )}
                                        {p && (
                                            <div data-proposal={p.kind}>
                                                <b>{p.kind == "change-check" ? $L.l1604 : p.kind == "fix-data" ? $L.l1605 : $L.l1606}</b>
                                                <span>{p.text}</span>
                                                {p.kind == "change-check" && p.conditions && c.columnId && (
                                                    <span data-proposal-actions>
                                                        <small>{$L.l1607.replace("%c%", sentenceText({ column: c.column, type: c.type, conditions: p.conditions }))}</small>
                                                        <button
                                                            type="button"
                                                            class="vp:btn vp:btn-xs vp:btn-primary"
                                                            disabled={applying || applied}
                                                            onclick={() => apply(p.conditions!)}
                                                        >
                                                            <i class={applied ? "vp:i-[tabler--check]" : "vp:i-[tabler--pencil]"} />
                                                            {applied ? $L.l1608 : $L.l1609}
                                                        </button>
                                                    </span>
                                                )}
                                            </div>
                                        )}
                                    </div>
                                </section>

                                {/** The evidence: how many, what they share, which values */}
                                <section data-investigate-facts>
                                    {inv.failing != null && (
                                        <span>
                                            <b>{inv.failing.toLocaleString()}</b> {$L.l1610.replace("%t%", inv.total.toLocaleString())}
                                        </span>
                                    )}
                                    {inv.newest && (
                                        <span>
                                            {$L.l1611} <b>{inv.newest}</b>
                                        </span>
                                    )}
                                    {inv.patterns.map((x) => (
                                        <span>{x.text}</span>
                                    ))}
                                    {inv.values.length > 0 && (
                                        <span>
                                            {$L.l1612}{" "}
                                            {inv.values.map((v, i) => (
                                                <>
                                                    {i > 0 && ", "}
                                                    <code>{v.value}</code> <small>({v.rows.toLocaleString()})</small>
                                                </>
                                            ))}
                                        </span>
                                    )}
                                </section>

                                {/** Who sees it */}
                                {(result!.impact ?? []).length > 0 && (
                                    <section data-investigate-impact>
                                        <h5>{$L.l1613}</h5>
                                        <ul>
                                            {usesColumn.map((b) => (
                                                <li>
                                                    {m(m.route.Link, { href: $V.routes.list.biboard, params: { id: b.id }, onclick: () => $U.dialog.close(attrs) }, b.name)}
                                                    <small>{$L.l1614.replace("%w%", b.widgets.join(", "))}</small>
                                                </li>
                                            ))}
                                        </ul>
                                        {readsTable.length > 0 && (
                                            <details>
                                                <summary>{$L.l1615.replace("%n%", String(readsTable.length)).replace("%p%", readsTable[0].products.join(", "))}</summary>
                                                <ul>
                                                    {readsTable.map((b) => (
                                                        <li>
                                                            {m(m.route.Link, { href: $V.routes.list.biboard, params: { id: b.id }, onclick: () => $U.dialog.close(attrs) }, b.name)}
                                                        </li>
                                                    ))}
                                                </ul>
                                            </details>
                                        )}
                                    </section>
                                )}

                                {/** The failing rows themselves (sensitive columns masked) */}
                                {inv.rows.length > 0 && (
                                    <details data-investigate-rows open>
                                        <summary>{$L.l1616.replace("%n%", String(inv.rows.length))}</summary>
                                        <div>
                                            <table class="vp:table vp:table-xs">
                                                <thead>
                                                    <tr>
                                                        {inv.columns.map((h) => (
                                                            <th data-focus={h == c.column ? "true" : undefined}>{h}</th>
                                                        ))}
                                                    </tr>
                                                </thead>
                                                <tbody>
                                                    {inv.rows.map((r) => (
                                                        <tr>
                                                            {r.map((v, i) => (
                                                                <td data-focus={inv.columns[i] == c.column ? "true" : undefined}>{v}</td>
                                                            ))}
                                                        </tr>
                                                    ))}
                                                </tbody>
                                            </table>
                                        </div>
                                    </details>
                                )}
                            </>
                        )}
                    </div>
                </article>
            );
        },
    };
};

export const openInvestigate = (entity: { id: any }, check: InvestigateCheck, onChange?: () => void) =>
    $U.dialog.open(QualityInvestigate, { entity, check, onChange } as any);
