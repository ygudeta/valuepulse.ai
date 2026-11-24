import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { BIOntologyGraph, BIOntologyModel } from "@modules/bi/BIOntologyGraph";

const tx = (s: string) => s;

/**
 * "How this dashboard was built" — the business-user view of dashboard generation. The backend sends one
 * structured stage at a time (ReceiveFlowState, status "trace"): request -> data -> definitions -> model -> plan
 * -> results. Each stage is one plain sentence; opening it shows what a business reader wants to check: the
 * business metrics with their formulas and where they are defined (glossary, saved KPI, semantic layer, or
 * composed by AI), the glossary rules applied, definition conflicts, and how the ontology entities connect.
 * The model's own step-by-step notes stay available under "AI notes".
 */

export type TraceStageName = "request" | "data" | "definitions" | "model" | "plan" | "analysis" | "results" | "migration";

type Stage = { stage: TraceStageName; summary?: string; title?: string } & Record<string, any>;

export type BuildTrace = {
    stages: Partial<Record<TraceStageName, Stage>>;
    notes: Array<{ title: string; items: Array<string> }>;
    error?: string;
};

export const newBuildTrace = (): BuildTrace => ({ stages: {}, notes: [] });

/** Feed one ReceiveFlowState message; returns true when it was a trace event. */
export const recordTrace = (trace: BuildTrace, response: any) => {
    const data = response?.data;
    if (response?.status == "trace" && data?.stage) {
        trace.stages[data.stage as TraceStageName] = { ...data, title: response.step };
        return true;
    }
    if (response?.status == "error") trace.error = typeof data == "string" ? data : response.step;
    else if (Array.isArray(data) && data.every((x: any) => typeof x == "string") && data.length)
        trace.notes.push({ title: response.step, items: data });
    return false;
};

const order: Array<TraceStageName> = ["request", "data", "definitions", "model", "plan", "analysis", "results", "migration"];
const working: Record<TraceStageName, () => string> = {
    request: () => $L.l1042,
    data: () => $L.l1043,
    definitions: () => $L.l1044,
    model: () => $L.l1045,
    plan: () => $L.l1046,
    analysis: () => $L.l1090,
    results: () => $L.l1047,
    migration: () => tx("Checking the rebuild against your dashboard…"),
};
const icons: Record<TraceStageName, string> = {
    request: "vp:i-[hugeicons--target-02]",
    data: "vp:i-[hugeicons--database-02]",
    definitions: "vp:i-[hugeicons--book-open-02]",
    model: "vp:i-[hugeicons--hierarchy-square-03]",
    plan: "vp:i-[hugeicons--dashboard-square-02]",
    analysis: "vp:i-[hugeicons--analytics-01]",
    results: "vp:i-[hugeicons--chart-line-data-02]",
    migration: "vp:i-[hugeicons--arrow-data-transfer-horizontal]",
};

const plural = (n: number, one: string, many: string) => (n == 1 ? one : many.replace("%n%", String(n)));

const Chip: m.Component<{ tone?: "business" | "semantic" | "composed" | "warn" | "muted" }> = {
    view: ({ attrs: { tone }, children }) => <span data-chip={tone ?? ""}>{children}</span>,
};

/* ---------------------------------------------------------------- stage details */

const RequestDetail = (s: Stage) => (
    <div data-detail>
        {s.goal && s.goal != s.summary && <p data-goal>{s.goal}</p>}
        <dl>
            {s.audience && (
                <>
                    <dt>{$L.l1049}</dt>
                    <dd>{s.audience}</dd>
                </>
            )}
            {s.metric && (
                <>
                    <dt>{$L.l1050}</dt>
                    <dd>{m(Chip, { tone: "business" }, s.metric)}</dd>
                </>
            )}
            {!!s.breakdowns?.length && (
                <>
                    <dt>{$L.l1051}</dt>
                    <dd>{s.breakdowns.map((b: string) => m(Chip, {}, b))}</dd>
                </>
            )}
            <dt>{$L.l1052}</dt>
            <dd>
                {s.period}
                {s.periodAssumed && m(Chip, { tone: "warn" }, $L.l1053)}
            </dd>
            {!!s.filters?.length && (
                <>
                    <dt>{$L.l1054}</dt>
                    <dd>{s.filters.map((f: string) => m(Chip, {}, f))}</dd>
                </>
            )}
        </dl>
        {!!s.assumptions?.length && (
            <div data-callout="info">
                <b>{$L.l1055}</b>
                <ul>
                    {s.assumptions.map((a: string) => (
                        <li>{a}</li>
                    ))}
                </ul>
            </div>
        )}
    </div>
);

const DataDetail = (s: Stage) => (
    <div data-detail>
        <div data-chips>
            {(s.sources ?? []).map((x: any) => (
                <span data-chip="entity" title={x.name}>
                    <i class="vp:i-[hugeicons--database-02]" />
                    {x.entity}
                </span>
            ))}
        </div>
        <div data-callout="business">
            <b>{$L.l1056}</b>
            <ul>
                {s.businessMetrics > 0 && (
                    <li>{$L.l1057.replace("%n%", s.businessMetrics).replace("%f%", s.withFormula)}</li>
                )}
                {s.glossaries > 0 && <li>{$L.l1058.replace("%n%", s.glossaries)}</li>}
                {s.ontology && <li>{$L.l1059.replace("%s%", s.ontology)}</li>}
            </ul>
        </div>
    </div>
);

const kindLabel = (kind: string) => (kind == "business" ? $L.l1060 : kind == "semantic" ? $L.l1061 : $L.l1062);
const kindIcon = (kind: string) =>
    kind == "business"
        ? "vp:i-[hugeicons--checkmark-badge-01]"
        : kind == "semantic"
          ? "vp:i-[hugeicons--layers-01]"
          : "vp:i-[hugeicons--ai-magic]";

const MetricCard: m.ClosureComponent<{ metric: any }> = () => {
    let showFormula = false;
    return {
        view: ({ attrs: { metric } }) => (
            <li data-metric={metric.kind}>
                <header>
                    <i class={kindIcon(metric.kind)} />
                    <b>{metric.name}</b>
                    {m(Chip, { tone: metric.kind }, kindLabel(metric.kind))}
                </header>
                {metric.meaning && <p>{metric.meaning}</p>}
                <small>
                    {$L.l1077} {metric.source}
                    {metric.table ? ` · ${metric.table}` : ""}
                    {/* dashboards say which widgets use it; a chat answer has none */}
                    {!!metric.usedIn?.length && ` · ${plural(metric.usedIn.length, $L.l1065, $L.l1064)}`}
                </small>
                {metric.kind == "composed" && <small data-warn>{$L.l1078}</small>}
                {metric.formula &&
                    (showFormula ? (
                        <code onclick={() => (showFormula = false)}>{metric.formula}</code>
                    ) : (
                        <button type="button" data-link onclick={() => (showFormula = true)}>
                            <i class="vp:i-[hugeicons--function]" />
                            {$L.l1076}
                        </button>
                    ))}
            </li>
        ),
    };
};

const DefinitionsDetail = (s: Stage) => {
    const metrics: Array<any> = s.metrics ?? [];
    const rules: Array<any> = s.rules ?? [];
    const byTable = rules.reduce((acc: Record<string, Array<string>>, r: any) => {
        (acc[r.table] ??= []).push(r.text);
        return acc;
    }, {});
    return (
        <div data-detail>
            {(s.conflicts ?? []).map((c: any) => (
                <div data-callout="warn">
                    <b>{$L.l1067.replace("%metric%", c.metric)}</b>
                    <p>{$L.l1068}</p>
                    <code>{c.used}</code>
                    <p>{$L.l1069.replace("%where%", c.other).replace("%name%", c.otherName)}</p>
                    <code>{c.otherFormula}</code>
                    <small>{$L.l1081}</small>
                </div>
            ))}
            {!metrics.some((x) => x.kind == "business") && <p data-muted>{$L.l1079}</p>}
            <ul data-metrics>{metrics.map((metric) => m(MetricCard, { key: metric.name, metric }))}</ul>
            {!!rules.length && (
                <div data-rules>
                    <b>{$L.l1066}</b>
                    {Object.entries(byTable).map(([table, texts]) => (
                        <div>
                            <small>{table}</small>
                            <ul>
                                {(texts as Array<string>).map((t) => (
                                    <li>{t}</li>
                                ))}
                            </ul>
                        </div>
                    ))}
                </div>
            )}
        </div>
    );
};

const ModelDetail = (s: Stage) => (
    <div data-detail>
        <div data-model-head>
            {m(Chip, { tone: s.certified ? "business" : "warn" }, s.certified ? $L.l1070 : $L.l1071)}
            {s.domain && <small>{s.domain}</small>}
        </div>
        {(() => {
            const graph = {
                entities: s.entities ?? [],
                relationships: s.relationships ?? [],
                // expanded: "Airline 360 ontology · Airlines & Aviation" (the step's own title on older traces)
                title: [s.productName ? $L.l1396.replace("%p%", s.productName) : (s.title ?? $L.l1045), s.domain]
                    .filter(Boolean)
                    .join(" · "),
            };
            // the product's own ontology view (same layout as its Ontology tab); the light graph is the fallback
            return s.productId
                ? [
                      // keyed (reloads for another product/entity set): alone in its own array
                      m(BIOntologyModel, {
                          key: `${s.productId}:${graph.entities.map((e: any) => e.name).join(",")}`,
                          productId: s.productId,
                          names: graph.entities.map((e: any) => e.name),
                          title: graph.title,
                          fallback: graph,
                      }),
                  ]
                : m(BIOntologyGraph, graph);
        })()}
        <small data-muted data-legend>
            <span data-dot="used" />
            {$L.l1072}
            <span data-dot="related" />
            {$L.l1073}
            {/* the full product model is shown: the rest of it is drawn faint */}
            {s.productId && [<span data-dot="other" />, $L.l1395]}
        </small>
    </div>
);

const PlanDetail = (s: Stage, kinds: Record<string, string> = {}) => (
    <div data-detail>
        {(s.sections ?? []).map((section: any) => (
            <div data-section>
                <small>{section.name}</small>
                <ul>
                    {section.widgets.map((w: any) => (
                        <li>
                            <b>{w.title}</b>
                            <span>
                                {(w.metrics ?? [])
                                    // a headline KPI titled after its metric doesn't need the metric repeated
                                    .filter((x: string) => !(w.metrics.length == 1 && x == w.title))
                                    .map((x: string) => m(Chip, { tone: (kinds[x] ?? "business") as any }, x))}
                                {(w.breakdowns ?? []).slice(0, 3).map((x: string) => m(Chip, { tone: "muted" }, x))}
                            </span>
                        </li>
                    ))}
                </ul>
            </div>
        ))}
    </div>
);

const ResultsDetail = (s: Stage) =>
    !!s.skipped?.length && (
        <div data-detail>
            <div data-callout="warn">
                <b>{$L.l1074}</b>
                <ul>
                    {s.skipped.map((x: any) => (
                        <li>
                            <b>{x.title}</b>: {x.reason}
                        </li>
                    ))}
                </ul>
            </div>
        </div>
    );

const AnalysisDetail = (s: Stage) => (
    <div data-detail>
        {s.headline && <p data-goal>{s.headline}</p>}
        {(s.warnings ?? []).map((w: any) => (
            <div data-callout="warn">
                <b>{w.title}</b>
                {w.detail && <p>{w.detail}</p>}
                <small>
                    {w.likelyCause == "data feed" ? $L.l1092 : w.likelyCause == "real change" ? $L.l1093 : $L.l1094}
                </small>
            </div>
        ))}
        {!!s.findings?.length && (
            <ul data-findings-list>
                {s.findings.map((f: string) => (
                    <li>{f}</li>
                ))}
            </ul>
        )}
        {!!s.checks?.length && (
            <div data-rules>
                <b>{$L.l1097}</b>
                <ul>
                    {s.checks.map((c: string) => (
                        <li>{c}</li>
                    ))}
                </ul>
            </div>
        )}
    </div>
);

/** Migration: each visual of the attached dashboard, the widget that rebuilds it, and how its fields map. */
const MigrationDetail = (s: Stage) => (
    <div data-migration>
        <p data-goal>
            <b>
                {s.built} / {s.visuals}
            </b>{" "}
            {tx("visuals rebuilt from")} <b>{s.source}</b>
            {s.formulas ? ` · ${s.formulas} ${tx("formulas translated to SQL")}` : ""}
        </p>
        <ul data-mig-rows>
            {(s.rows ?? []).map((r: any) => (
                <li data-status={r.status}>
                    <div data-mig-head>
                        <i
                            data-mig-icon={r.status}
                            class={
                                r.status == "built"
                                    ? "vp:i-[hugeicons--checkmark-circle-02]"
                                    : r.status == "empty"
                                      ? "vp:i-[hugeicons--alert-circle]"
                                      : "vp:i-[hugeicons--cancel-circle]"
                            }
                        />
                        <span>
                            <b>{r.sourceTitle}</b>
                            <small>
                                {r.sourceType}
                                {r.page ? ` · ${r.page}` : ""}
                            </small>
                        </span>
                    </div>
                    <p data-mig-built>
                        → {r.widget ?? tx("Not rebuilt")}
                        {r.reason && <small>{r.reason}</small>}
                    </p>
                    {!!r.fields?.length && (
                        <ul data-mig-fields>
                            {r.fields.map((f: any) => (
                                <li title={f.note ?? ""}>
                                    <span>{f.from}</span> <i class="vp:i-[hugeicons--arrow-right-02]" /> <code>{f.to}</code>
                                    {f.note && !/^exact/i.test(f.note) && <em>{f.note.split(/[:(]/)[0].trim()}</em>}
                                </li>
                            ))}
                        </ul>
                    )}
                </li>
            ))}
        </ul>
        {!!s.notes?.length && (
            <div data-rules>
                <ul>
                    {s.notes.map((n: string) => (
                        <li>{n}</li>
                    ))}
                </ul>
            </div>
        )}
    </div>
);

const details: Record<TraceStageName, (s: Stage) => any> = {
    request: RequestDetail,
    data: DataDetail,
    definitions: DefinitionsDetail,
    model: ModelDetail,
    plan: PlanDetail,
    analysis: AnalysisDetail,
    results: ResultsDetail,
    migration: MigrationDetail,
};

/* ---------------------------------------------------------------- component */

export const BIBuildTrace: m.ClosureComponent<{
    trace: BuildTrace;
    working?: boolean;
    collapsed?: boolean;
    heading?: string;
    /** a failed build: run the same request again */
    onRetry?: () => void;
}> = ({ attrs }) => {
    // a chat answer shows its reasoning as one line until opened; a dashboard build shows it open
    let collapsed = !!attrs.collapsed,
        showNotes = false;
    const open = new Set<TraceStageName>();
    return {
        view: ({ attrs: { trace, working } }) => {
            const received = order.filter((name) => trace.stages[name]);
            // the stage still being worked on: the first one not received yet (the ontology stage is optional,
            // and once the plan is in, a missing ontology stage means there is none)
            const pending = working
                ? order.find(
                      (name) =>
                          !trace.stages[name] && !(name == "model" && (trace.stages.plan || !trace.stages.definitions)),
                  )
                : undefined;
            const done = !working && !!trace.stages.results;
            // while working, the header says what is happening overall; the list below names the current step
            // (repeating that step's name in the header showed it twice)
            const headline = trace.error
                ? trace.error
                : working
                  ? $L.l1394
                        .replace("%n%", String(Math.min(received.length + 1, order.length)))
                        .replace("%t%", String(order.length))
                  : (trace.stages.results?.summary ?? $L.l1041);
            if (!received.length && !working && !trace.error) return null;
            return (
                <section class="BIBuildTrace" data-working={working} data-error={!!trace.error}>
                    <button type="button" data-head onclick={() => (collapsed = !collapsed)}>
                        <i
                            class={
                                working
                                    ? $A.icons.ui.spinnerRing
                                    : trace.error
                                      ? "vp:i-[hugeicons--alert-02]"
                                      : done
                                        ? "vp:i-[hugeicons--checkmark-circle-02]"
                                        : $A.icons.ui.aiLine
                            }
                        />
                        <span>
                            {attrs.heading && <b data-trace-heading>{attrs.heading}</b>}
                            {headline}
                        </span>
                        <i class={collapsed ? $A.icons.ui.chevronRight : $A.icons.ui.chevronDown} />
                    </button>
                    {trace.error && !working && attrs.onRetry && (
                        <div data-trace-retry>
                            <button
                                type="button"
                                class="vp:btn vp:btn-soft vp:btn-error vp:btn-xs"
                                onclick={attrs.onRetry}
                            >
                                <i class="vp:i-[solar--restart-linear]" />
                                {$L.l3120}
                            </button>
                        </div>
                    )}
                    {!collapsed && (
                        <ol>
                            {order
                                .filter((name) => trace.stages[name] || name == pending)
                                .map((name) => {
                                    const stage = trace.stages[name];
                                    const isOpen = !!stage && open.has(name);
                                    const detail =
                                        stage &&
                                        (name == "plan" ? PlanDetail(stage, metricKinds(trace)) : details[name](stage));
                                    return (
                                        <li key={name} data-stage={name} data-state={stage ? "done" : "active"}>
                                            <button
                                                type="button"
                                                disabled={!stage || !detail}
                                                onclick={() => (isOpen ? open.delete(name) : open.add(name))}
                                            >
                                                <i class={stage ? icons[name] : $A.icons.ui.spinnerRing} />
                                                <span>
                                                    <b>{stage?.title ?? working_label(name)}</b>
                                                    {stage?.summary && <small>{stage.summary}</small>}
                                                </span>
                                                {stage && detail && (
                                                    <i
                                                        class={
                                                            isOpen ? $A.icons.ui.chevronDown : $A.icons.ui.chevronRight
                                                        }
                                                    />
                                                )}
                                            </button>
                                            {isOpen && detail}
                                        </li>
                                    );
                                })}
                        </ol>
                    )}
                    {!collapsed && !!trace.notes.length && (
                        <div data-notes>
                            <button type="button" data-link onclick={() => (showNotes = !showNotes)}>
                                <i class={$A.icons.ui.brainCircuit} />
                                {$L.l1075}
                                <i class={showNotes ? $A.icons.ui.chevronDown : $A.icons.ui.chevronRight} />
                            </button>
                            {showNotes &&
                                trace.notes.map((n) => (
                                    <div>
                                        <small>{n.title}</small>
                                        <ul>
                                            {n.items.map((x) => (
                                                <li>{x}</li>
                                            ))}
                                        </ul>
                                    </div>
                                ))}
                        </div>
                    )}
                </section>
            );
        },
    };
};

const working_label = (name: TraceStageName) => working[name]();

/** Metric name -> business | semantic | composed, from the definitions stage (to colour plan chips). */
const metricKinds = (trace: BuildTrace): Record<string, string> =>
    Object.fromEntries((trace.stages.definitions?.metrics ?? []).map((x: any) => [x.name, x.kind]));
