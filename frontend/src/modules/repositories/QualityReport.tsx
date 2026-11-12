import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { CATEGORICAL } from "./QualityTrends";

type Share = { value: string; rows: number; pct: number };
type Col = {
    name: string;
    kind?: string;
    unit?: string;
    blanks: number;
    blankPct: number;
    distinct?: number;
    values?: Share[];
    min?: number;
    max?: number;
    mean?: number;
    quantiles?: Array<number | null>;
    histogramEdges?: number[];
    histogramCounts?: number[];
    minText?: string;
    maxText?: string;
};
type Drift = { kind: string; column?: string; against: string; score: number; level: string; text: string };
export type Report = {
    _key: string;
    createdAt: string;
    status: string;
    error?: string;
    tableName?: string;
    volume: { rows: number; previousRows?: number; baselineRows?: number };
    freshness?: { column: string; newest?: string; ageHours?: number };
    schemaChanges: string[];
    columns: Col[];
    checks: { passed: number; failed: number; blockingFailed: number; accepted: number; errors: number; results: Array<{ column: string; type: string; severity: string; status: string; failingRows?: number; detail?: string }> };
    drift: Drift[];
    bottomLine: { verdict: "usable" | "caution" | "stop"; text: string; source: string; findings: Array<{ title: string; detail: string; level: string }> };
    detailDropped?: boolean;
};
export type Previous = { key: string; createdAt: string; rows: number; columns: Col[] } | null;

const VERDICT: Record<string, [string, string]> = {
    usable: ["vp:i-[tabler--circle-check-filled]", $L.l1640],
    caution: ["vp:i-[tabler--alert-triangle-filled]", $L.l1641],
    stop: ["vp:i-[tabler--circle-x-filled]", $L.l1642],
};
const fmt = (v?: number | null) => (v == null ? "–" : Math.abs(v - Math.round(v)) < 1e-9 ? Math.round(v).toLocaleString() : v.toLocaleString(undefined, { maximumFractionDigits: 2 }));
const pts = (d: number) => `${d >= 0 ? "+" : "−"}${Math.abs(d).toFixed(1)}`;

/** Shares of a category as one stacked bar, then each value with its move since the last report. */
const Distribution = (c: Col, prev?: Col) => {
    const values = c.values ?? [],
        was = (v: string) => prev?.values?.find((x) => x.value == v)?.pct;
    return (
        <div data-dist>
            <div data-dist-bar>
                {values.slice(0, 8).map((v, i) => (
                    <span style={`width:${Math.max(v.pct, 0.5)}%;background:${i < 6 ? CATEGORICAL[i] : "#9AA0A6"}`} title={`${v.value} · ${v.pct.toFixed(1)}%`} />
                ))}
            </div>
            <ul>
                {values.slice(0, 8).map((v, i) => {
                    const w = was(v.value),
                        d = w == null ? null : v.pct - w;
                    return (
                        <li>
                            <i style={`background:${i < 6 ? CATEGORICAL[i] : "#9AA0A6"}`} />
                            <span>{v.value}</span>
                            <b>{v.pct.toFixed(1)}%</b>
                            {prev && (w == null ? <small data-new>{$L.l1643}</small> : Math.abs(d!) >= 0.05 && <small data-move={d! > 0 ? "up" : "down"}>{pts(d!)}</small>)}
                        </li>
                    );
                })}
            </ul>
        </div>
    );
};

/** A number: p5–p95 band with the median, and its histogram on the report's fixed bins. */
const Shape = (c: Col, prev?: Col) => {
    const q = c.quantiles ?? [],
        lo = c.histogramEdges?.[0] ?? c.min ?? 0,
        hi = c.histogramEdges?.[c.histogramEdges.length - 1] ?? c.max ?? 1,
        x = (v?: number | null) => (v == null || hi == lo ? 0 : Math.min(100, Math.max(0, ((v - lo) / (hi - lo)) * 100))),
        counts = c.histogramCounts?.slice(1, -1) ?? [],
        max = Math.max(1, ...counts),
        pm = prev?.quantiles?.[2];
    return (
        <div data-shape>
            {counts.length > 0 && (
                <svg viewBox={`0 0 ${counts.length * 10} 30`} preserveAspectRatio="none" data-hist>
                    {counts.map((n, i) => (
                        <rect x={i * 10 + 1} width="8" y={30 - (n / max) * 28} height={(n / max) * 28 + 0.01} rx="1" />
                    ))}
                </svg>
            )}
            <div data-band>
                <span style={`left:${x(q[0])}%;width:${x(q[4]) - x(q[0])}%`} data-outer />
                <span style={`left:${x(q[1])}%;width:${x(q[3]) - x(q[1])}%`} data-inner />
                <i style={`left:${x(q[2])}%`} title={`median ${fmt(q[2])}`} />
                {pm != null && <i data-prev style={`left:${x(pm)}%`} title={`last median ${fmt(pm)}`} />}
            </div>
            <small>
                {$L.l1644.replace("%m%", fmt(q[2])).replace("%a%", fmt(q[0])).replace("%b%", fmt(q[4]))}
                {c.unit ? ` ${c.unit}` : ""}
                {pm != null && Math.abs((q[2] ?? 0) - pm) > 1e-9 && ` · ${$L.l1645.replace("%v%", fmt(pm))}`}
            </small>
        </div>
    );
};

/**
 * One quality report: the AI's bottom line first, then what the table looked like (volume, freshness, schema,
 * distributions of categories, shapes of numbers, blanks, uniqueness, checks), each against the last report.
 */
export const QualityReportView: m.Component<{ report: Report; previous: Previous; history: Array<{ createdAt: string; rows: number }> }> = {
    view: ({ attrs: { report: r, previous: p, history } }) => {
        const bl = r.bottomLine,
            [icon, label] = VERDICT[bl.verdict] ?? VERDICT.caution,
            prevCol = (name: string) => p?.columns.find((c) => c.name == name),
            cats = r.columns.filter((c) => c.values?.length && c.kind != "datetime"),
            nums = r.columns.filter((c) => c.quantiles?.length),
            blanks = r.columns.filter((c) => c.blankPct > 0),
            ids = r.columns.filter((c) => c.kind == "identifier"),
            drift = r.drift.filter((d) => d.level != "stable"),
            rowsDelta = r.volume.previousRows != null ? r.volume.rows - r.volume.previousRows : null,
            series = [...history].reverse().map((h) => h.rows),
            smax = Math.max(1, ...series),
            smin = Math.min(...series);
        if (r.status == "failed")
            return (
                <section data-report data-verdict="stop">
                    <header data-bottomline>
                        <i class="vp:i-[tabler--plug-connected-x]" />
                        <div>
                            <b>{$L.l1646}</b>
                            <p>{r.error}</p>
                        </div>
                    </header>
                </section>
            );
        return (
            <section data-report data-verdict={bl.verdict}>
                {/** the bottom line */}
                <header data-bottomline>
                    <i class={icon} />
                    <div>
                        <b>{label}</b>
                        <p>{bl.text}</p>
                        <small>
                            {new Date(r.createdAt).toLocaleString()}
                            {p && ` · ${$L.l1647.replace("%d%", new Date(p.createdAt).toLocaleString())}`}
                            {bl.source == "ai" && ` · ${$L.l1648}`}
                        </small>
                    </div>
                </header>
                {/** what needs attention in full; plain notes folded */}
                {bl.findings.some((f) => f.level != "info") && (
                    <ul data-findings-list>
                        {bl.findings
                            .filter((f) => f.level != "info")
                            .map((f) => (
                                <li data-level={f.level}>
                                    <b>{f.title}</b>
                                    {f.detail && <span>{f.detail}</span>}
                                </li>
                            ))}
                    </ul>
                )}
                {bl.findings.some((f) => f.level == "info") && (
                    <details data-findings-notes>
                        <summary>{$L.l1765.replace("%n%", String(bl.findings.filter((f) => f.level == "info").length))}</summary>
                        <ul data-findings-list>
                            {bl.findings
                                .filter((f) => f.level == "info")
                                .map((f) => (
                                    <li data-level={f.level}>
                                        <b>{f.title}</b>
                                        {f.detail && <span>{f.detail}</span>}
                                    </li>
                                ))}
                        </ul>
                    </details>
                )}

                {/** volume, freshness, schema at a glance */}
                <div data-report-tiles>
                    <div>
                        <small>{$L.l1649}</small>
                        <b>{fmt(r.volume.rows)}</b>
                        {rowsDelta != null && (
                            <span data-move={rowsDelta > 0 ? "up" : rowsDelta < 0 ? "down" : undefined}>
                                {rowsDelta == 0 ? $L.l1650 : `${rowsDelta > 0 ? "+" : "−"}${Math.abs(rowsDelta).toLocaleString()} (${pts((rowsDelta / Math.max(1, r.volume.previousRows!)) * 100)}%)`}
                            </span>
                        )}
                        {series.length > 1 && (
                            <svg viewBox={`0 0 ${(series.length - 1) * 10} 20`} preserveAspectRatio="none" data-spark>
                                <polyline
                                    points={series.map((v, i) => `${i * 10},${18 - (smax == smin ? 8 : ((v - smin) / (smax - smin)) * 16)}`).join(" ")}
                                />
                            </svg>
                        )}
                    </div>
                    <div>
                        <small>{$L.l1651}</small>
                        <b>{r.freshness?.ageHours != null ? (r.freshness.ageHours < 48 ? `${Math.round(r.freshness.ageHours)} h` : `${Math.round(r.freshness.ageHours / 24)} d`) : "–"}</b>
                        <span>{r.freshness ? $L.l1652.replace("%c%", r.freshness.column) : $L.l1653}</span>
                    </div>
                    <div>
                        <small>{$L.l1654}</small>
                        <b>{r.schemaChanges.length ? r.schemaChanges.length : "✓"}</b>
                        <span>{r.schemaChanges.length ? r.schemaChanges.join("; ") : $L.l1655}</span>
                    </div>
                    <div>
                        <small>{$L.l1656}</small>
                        <b>
                            {r.checks.passed}/{r.checks.passed + r.checks.failed + r.checks.errors}
                        </b>
                        <span>
                            {r.checks.failed ? $L.l1657.replace("%n%", String(r.checks.failed)) : $L.l1658}
                            {r.checks.accepted ? ` · ${$L.l1659.replace("%n%", String(r.checks.accepted))}` : ""}
                        </span>
                    </div>
                </div>

                {/** what moved */}
                {drift.length > 0 && (
                    <section data-report-section>
                        <h5>{$L.l1660}</h5>
                        <ul data-drift>
                            {drift.map((d) => (
                                <li data-level={d.level}>
                                    <span>{d.level == "watch" ? $L.l1661 : d.level == "drifted" ? $L.l1662 : $L.l1663}</span>
                                    {d.text}
                                    <small>{d.against == "last" ? $L.l1664 : $L.l1665}</small>
                                </li>
                            ))}
                        </ul>
                    </section>
                )}

                {cats.length > 0 && (
                    <section data-report-section>
                        <h5>{$L.l1666}</h5>
                        <div data-report-grid>
                            {cats.map((c) => (
                                <div data-report-card>
                                    <b>{c.name}</b>
                                    {Distribution(c, prevCol(c.name))}
                                </div>
                            ))}
                        </div>
                    </section>
                )}

                {nums.length > 0 && (
                    <section data-report-section>
                        <h5>{$L.l1667}</h5>
                        {r.detailDropped && <small>{$L.l1668}</small>}
                        <div data-report-grid>
                            {nums.map((c) => (
                                <div data-report-card>
                                    <b>
                                        {c.name} <small>{fmt(c.min)} – {fmt(c.max)}</small>
                                    </b>
                                    {Shape(c, prevCol(c.name))}
                                </div>
                            ))}
                        </div>
                    </section>
                )}

                <section data-report-section>
                    <h5>{$L.l1669}</h5>
                    <p data-report-line>
                        {blanks.length == 0
                            ? $L.l1670
                            : blanks.map((c) => {
                                  const w = prevCol(c.name)?.blankPct;
                                  return (
                                      <span>
                                          <b>{c.name}</b> {c.blankPct.toFixed(1)}%{w != null && Math.abs(c.blankPct - w) >= 0.1 && <small> ({pts(c.blankPct - w)} pts)</small>}
                                      </span>
                                  );
                              })}
                    </p>
                    {ids.length > 0 && (
                        <p data-report-line>
                            {ids.map((c) => (
                                <span>
                                    <b>{c.name}</b>{" "}
                                    {c.distinct != null && r.volume.rows
                                        ? c.distinct >= r.volume.rows - c.blanks
                                            ? $L.l1671
                                            : $L.l1672.replace("%n%", (r.volume.rows - c.blanks - c.distinct).toLocaleString())
                                        : "–"}
                                </span>
                            ))}
                        </p>
                    )}
                </section>
            </section>
        );
    },
};

/** Fetches one report (with the previous one for comparison) and shows it. */
export const QualityReportLoader: m.ClosureComponent<{ tableId: any; reportKey: string; history: Array<{ createdAt: string; rows: number }> }> = () => {
    let loaded: { key: string; report?: Report; previous?: Previous } = { key: "" },
        error = "";
    return {
        view: ({ attrs: { tableId, reportKey, history } }) => {
            if (loaded.key != reportKey) {
                loaded = { key: reportKey };
                error = "";
                $U.http
                    .query({ url: $V.api.endpoints.repository.report, params: { id: tableId, reportId: reportKey }, background: true } as any)
                    .then((r: any) => {
                        const d = r?.data ?? r;
                        if (loaded.key == reportKey) loaded = { key: reportKey, report: d.report, previous: d.previous };
                    })
                    .catch(() => (error = $L.l104))
                    .finally(() => m.redraw());
            }
            if (error) return <p data-checks-error>{error}</p>;
            if (!loaded.report) return <span class="vp:loading vp:loading-dots vp:loading-sm" />;
            return m(QualityReportView, { report: loaded.report, previous: loaded.previous ?? null, history });
        },
    };
};
