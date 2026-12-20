import m from "mithril";
import { ontologyEngine } from "@modules/products/OntologyEngine";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListPaginate } from "@elements/ListPaginate";
import { SkeletonTable } from "@elements/SkeletonTable";
import { FloatingPopper } from "@elements/FloatingPopper";
import { MapBoard } from "@elements/lazyViews";
import { ExpanderPanel } from "@elements/ExpanderPanel";

/**
 * Investigations: a question answered as a path through the ontology
 * (e.g. disruptions at SLC → flights hit → bookings → passengers). Rendered for business readers:
 * the bottom line first, the path as number cards you can open, then what stands out and what to ask next.
 */

type Result = VPTypeProducts.InvestigationResult;
type Step = VPTypeProducts.InvestigationStep;

/** "airport" → "airports", "city" → "cities" (a ranking names what it lists in the plural) */
const pluralName = (word: string, n: number) =>
    !word || n == 1 || /s$/i.test(word) ? word : /[^aeiou]y$/i.test(word) ? word.slice(0, -1) + "ies" : /(x|ch|sh)$/i.test(word) ? word + "es" : word + "s";

export const investigate = (
    productId: string | number,
    question: string,
    entity?: string,
    rows?: number,
): Promise<Result> =>
    $U.http
        .query<Result>({
            url: $V.api.endpoints.products.ontologyInvestigate,
            method: "POST",
            params: { id: productId, ...ontologyEngine.params(productId) },
            body: { question, entity, rows },
            background: true,
        })
        .then((res: any) => (res?.data ?? res) as Result);

const fmt = (n?: number | null) => (n == null ? "?" : Math.round(n).toLocaleString());

/** 15,434 -> "15.4K", keeps cards readable at any magnitude. */
const compact = (n?: number | null) =>
    n == null
        ? "?"
        : Math.abs(n) >= 10_000
          ? Intl.NumberFormat(undefined, { notation: "compact", maximumFractionDigits: 1 }).format(n)
          : fmt(n);

/** share of the whole table; hidden when it rounds to 0% (2 of 2.7M flights says nothing) */
const share = (step: Step) => {
    // a partial (linked-only) count is not a share of the table: "7 of 806" when 80 match reads as a total
    if (step.count == null || !step.tableTotal || step.coverage) return null;
    const pct = Math.min(100, Math.round((step.count / step.tableTotal) * 100));
    return pct >= 1 ? pct : null;
};

/** The full list behind one step, paged like the Data tab. */
const StepList: m.ClosureComponent<{ productId: string | number; investigation: string; step: Step }> = ({ attrs }) => {
    const state = $U.http.collection<VPTypeProducts.OntologyItemNode>({
        path: $V.api.endpoints.products.ontologyInvestigationStep,
        params: {
            id: attrs.productId,
            investigation: attrs.investigation,
            step: attrs.step.index,
            limit: 20,
            ...ontologyEngine.params(attrs.productId),
        },
    });
    // quietly: an answer saved long ago may no longer be rebuildable, which is said inline, not as an error toast
    state.get({ drop: true, reset: false, background: true } as any).catch(() => undefined);
    return {
        view: ({ attrs: { step } }) => (
            <div data-investigation-list>
                {!state.touched ? (
                    m(SkeletonTable, { plain: true })
                ) : (state.error as any)?.code == 410 ? (
                    <p data-investigation-expired>
                        {(state.error as any)?.response?.message ?? $L.l5354}
                    </p>
                ) : !state.data?.length ? (
                    m(NoData, { state, mini: true })
                ) : (
                    <div data-table-scroll>
                        <table class="vp:table-pin-rows vp:table vp:table-xs">
                            <thead>
                                <tr>
                                    <th>{step.entityName}</th>
                                    {step.columns.map((c) => (
                                        <td>{c}</td>
                                    ))}
                                </tr>
                            </thead>
                            <tbody>
                                {state.data.map((row) => (
                                    <tr>
                                        <th>{row.name}</th>
                                        {step.columns.map((_, i) => (
                                            <td>{row.values?.[i] as any}</td>
                                        ))}
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    </div>
                )}
                {m(ListPaginate, { state, mode: "virtual", compact: true, className: "vp:!py-0" })}
            </div>
        ),
    };
};

/** What's behind the selected card: how it was reached, its numbers, splits and the full list. */
const StepDetail: m.ClosureComponent<{ productId: string | number; result: Result; step: Step }> = () => {
    let listOpen = false;
    return {
        view: ({ attrs: { productId, result, step } }) => {
            const pct = share(step);
            return (
                <div data-step-detail>
                    <header>
                        <b>
                            {step.caveat ? `${$L.l846} ` : ""}
                            {fmt(step.count)} {step.entityName}
                        </b>
                        {step.via && <small>{step.via}</small>}
                    </header>
                    {(step.measures.some((x) => x.value != null) || pct != null) && (
                        <div data-kpis>
                            {pct != null && (
                                <div>
                                    <small>{$L.l847}</small>
                                    <b>{pct}%</b>
                                    <em>{$L.l842.replace("%total%", fmt(step.tableTotal))}</em>
                                </div>
                            )}
                            {step.measures
                                .filter((x) => x.value != null)
                                .map((x) => (
                                    <div>
                                        <small>{x.label}</small>
                                        <b>{compact(x.value)}</b>
                                        {/* the figure rests on only some rows (the rest are empty): say so */}
                                        {x.recorded != null && step.count != null && x.recorded < step.count && (
                                            <em data-partial>
                                                {$L.l5235
                                                    .replace("%n%", fmt(x.recorded))
                                                    .replace("%total%", fmt(step.count))}
                                            </em>
                                        )}
                                    </div>
                                ))}
                        </div>
                    )}
                    {step.caveat && (
                        <p data-callout="warning">
                            <i class="vp:i-[hugeicons--alert-02]" />
                            {step.caveat}
                        </p>
                    )}
                    {step.coverage && (
                        <p data-callout="warning">
                            <i class="vp:i-[hugeicons--alert-02]" />
                            {step.coverage}
                        </p>
                    )}
                    {step.breakdowns.map((b) => {
                        const total = b.values.reduce((n, v) => n + v.count, 0) || 1;
                        return (
                            <div data-breakdown>
                                <small>{b.attribute}</small>
                                {b.values.slice(0, 6).map((v) => (
                                    <div data-bar>
                                        <span>{v.value}</span>
                                        <span data-track>
                                            <span style={`width:${(v.count / total) * 100}%`} />
                                        </span>
                                        <b>{fmt(v.count)}</b>
                                    </div>
                                ))}
                            </div>
                        );
                    })}
                    {!!result.id && (
                        <button
                            type="button"
                            class="vp:btn vp:w-full vp:btn-soft vp:btn-sm"
                            onclick={() => (listOpen = !listOpen)}
                        >
                            <i class={listOpen ? $A.icons.ui.chevronDown : $A.icons.ui.chevronRight} />
                            {listOpen
                                ? $L.l841
                                : $L.l848.replace("%count%", fmt(step.count)).replace("%what%", step.entityName)}
                        </button>
                    )}
                    {listOpen && result.id
                        ? [
                              m(StepList, {
                                  key: `${result.id}:${step.index}`,
                                  productId,
                                  investigation: result.id,
                                  step,
                              }),
                          ]
                        : []}
                </div>
            );
        },
    };
};

/** The whole answer card. `onAsk` re-asks with a follow-up question. */

/** A column name that holds a latitude / longitude ("latitude", "lat", "airport_lat", "lng", "longitude"…). */
const isLat = (k: string) => k.toLowerCase().split(/[^a-z]+/).some((t) => t == "lat" || t == "latitude");
const isLon = (k: string) => k.toLowerCase().split(/[^a-z]+/).some((t) => ["lon", "lng", "long", "longitude"].includes(t));

/**
 * The ranked items as map points when their rows carry coordinates (airports, stores, plants…): sized and coloured by
 * the ranking's measure, like a chat answer's map. Null when fewer than two items can be placed.
 */
/** A ranking of places opens on the map when the question asked for one ("on a map", "where are…"). */
export const rankViewFor = (question?: string | null): "list" | "map" =>
    /\b(map|maps|mapped|where)\b/i.test(question ?? "") ? "map" : "list";

export const rankingMap = (ranking: Result["ranking"]): VPTypeData.MapView | null => {
    const rows = ranking?.rows ?? [];
    const keys = Object.keys(rows.find((r) => r.fields)?.fields ?? {});
    const lat = keys.find(isLat),
        lon = keys.find((k) => isLon(k) && k != lat);
    if (!lat || !lon) return null;
    const num = (v: unknown) => (v == null || v === "" ? NaN : Number(v));
    const placed = rows
        .map((r) => ({ r, la: num(r.fields?.[lat]), lo: num(r.fields?.[lon]) }))
        .filter((x) => isFinite(x.la) && isFinite(x.lo) && Math.abs(x.la) <= 90 && Math.abs(x.lo) <= 180);
    if (placed.length < 2) return null;
    const values = placed.map((x) => x.r.value ?? 0),
        min = Math.min(...values),
        max = Math.max(...values),
        norm = (v: number) => (max > min ? (v - min) / (max - min) : 1);
    return {
        layer: "points",
        static: placed.map(({ r, la, lo }) => ({
            id: r.key,
            name: r.name,
            latlon: [String(la), String(lo)] as [string, string],
            scale: 0.35 + 0.65 * norm(r.value ?? 0),
            m: [norm(r.value ?? 0)],
            extra: [`${ranking!.label}: ${compact(r.value)}`] as any,
        })),
        measures: [{ name: ranking!.label, min, max, minLabel: compact(min), maxLabel: compact(max) }],
    };
};

export const InvestigationAnswer: m.ClosureComponent<{
    productId: string | number;
    result: Result;
    onAsk?: (question: string) => void;
    /** A path step was picked: the graph focuses its rows */
    onStep?: (index: number) => void;
    /** The pointer is on a sentence (null when it leaves): the graph lights up the rows it names */
    onHover?: (text: string | null) => void;
}> = ({ attrs }) => {
    // Open on the last step: that's what the question is about.
    let selected = Math.max(0, attrs.result.steps.length - 1);
    // a ranking of places opens on the map when the question asked for one ("on a map", "where are…")
    let rankView = rankViewFor(attrs.result.question);
    return {
        view: ({ attrs: { productId, result, onAsk, onStep, onHover } }) => {
            const step = result.steps.find((s) => s.index == selected) ?? result.steps.at(-1),
                upperBound = result.steps.some((s) => s.caveat) || result.warnings.length > 0,
                partial = result.steps.find((s) => s.coverage)?.coverage;
            return (
                <div data-answer data-failed={result.error ? "" : undefined}>
                    {/* Bottom line */}
                    <section data-headline>
                        <span data-eyebrow>
                            <i class={$A.icons.ui.sparkleFill} />
                            {$L.l849}
                            {upperBound &&
                                m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: <span data-pill="warning">{$L.l843}</span>,
                                    content: (
                                        <div class="vp:max-w-72">
                                            {result.warnings[0] || result.steps.find((s) => s.caveat)?.caveat}
                                        </div>
                                    ),
                                })}
                            {partial &&
                                m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: <span data-pill="warning">{$L.l6450}</span>,
                                    content: <div class="vp:max-w-72">{partial}</div>,
                                })}
                        </span>
                        <p>{result.headline || result.summary || result.error}</p>
                        {result.reading && (
                            <small data-reading>
                                {$L.l838}: {result.reading}
                            </small>
                        )}
                    </section>

                    {/* "Which X have the most Y": the ranked list is the answer */}
                    {!!result.ranking?.rows?.length && (() => {
                        const map = rankingMap(result.ranking),
                            view = map ? rankView : "list";
                        return (
                        <section data-ranking data-ranking-view={view}>
                            <div data-ranking-head>
                                <span data-eyebrow>
                                    {$L.l5243
                                        // a ranking lists several: "Top airports by…", not "Top airport by…"
                                        .replace("%what%", pluralName(result.ranking.entityName, result.ranking.rows.length))
                                        .replace("%by%", result.ranking.label)}
                                </span>
                                {/* places with coordinates: the same ranking as a list or on a map */}
                                {map && (
                                    <nav data-ranking-toggle>
                                        {(["list", "map"] as const).map((v) => (
                                            <button
                                                type="button"
                                                aria-pressed={String(view == v)}
                                                onclick={() => (rankView = v)}
                                            >
                                                <i class={v == "map" ? "vp:i-[hugeicons--maps-location-01]" : "vp:i-[hugeicons--left-to-right-list-number]"} />
                                                {v == "map" ? $L.l292 : $L.l312}
                                            </button>
                                        ))}
                                    </nav>
                                )}
                            </div>
                            {view == "map" && map ? (
                                <div data-ranking-map>{m(ExpanderPanel, m(MapBoard, { option: map }))}</div>
                            ) : (
                            <ol>
                                {result.ranking.rows.slice(0, 10).map((row, i, all) => {
                                    const max = Math.max(...all.map((x) => x.value ?? 0)) || 1;
                                    return (
                                        <li
                                            onmouseenter={() => onHover?.(row.name)}
                                            onmouseleave={() => onHover?.(null)}
                                        >
                                            <b>{i + 1}</b>
                                            {/* "LAX · Los Angeles International": the code as a tag, so rows with and without one align */}
                                            {(() => {
                                                const [, code, rest] = /^([A-Z0-9]{2,4})\s+·\s+(.+)$/.exec(row.name ?? "") ?? [];
                                                return (
                                                    <span title={row.name}>
                                                        {code
                                                            ? [<small data-rank-code>{code}</small>, rest]
                                                            : all.some((x) => /^[A-Z0-9]{2,4}\s+·\s/.test(x.name ?? ""))
                                                              ? [<small data-rank-code data-blank aria-hidden="true" />, row.name]
                                                              : row.name}
                                                    </span>
                                                );
                                            })()}
                                            <span data-track>
                                                <span style={`width:${((row.value ?? 0) / max) * 100}%`} />
                                            </span>
                                            <em>{compact(row.value)}</em>
                                        </li>
                                    );
                                })}
                            </ol>
                            )}
                        </section>
                        );
                    })()}

                    {/* The traced path as cards */}
                    {!!result.steps.length && (
                        <section data-path-section>
                            <span data-eyebrow>{$L.l839}</span>
                            <div data-path>
                                {result.steps.map((s, i) => {
                                    const pct = share(s);
                                    return (
                                        <>
                                            {i > 0 && (
                                                <i class={`${$A.icons.ui.arrowRight} vp:shrink-0 vp:text-ash/60`} />
                                            )}
                                            <button
                                                type="button"
                                                data-step
                                                data-caveat={s.caveat ? "" : undefined}
                                                aria-pressed={String(s.index == step?.index)}
                                                onclick={() => ((selected = s.index), onStep?.(s.index))}
                                            >
                                                <small>{s.caveat ? $L.l846 : " "}</small>
                                                <b>{compact(s.count)}</b>
                                                <span>{s.entityName}</span>
                                                {!!s.filters.length && (
                                                    <em title={s.filters.join(" · ")}>{s.filters.join(" · ")}</em>
                                                )}
                                                {pct != null && (
                                                    <span data-share title={`${pct}%`}>
                                                        <span style={`width:${pct}%`} />
                                                    </span>
                                                )}
                                            </button>
                                        </>
                                    );
                                })}
                            </div>
                            {/* own keyed fragment: switching cards gets a fresh detail (and list) */}
                            {step
                                ? [m(StepDetail, { key: `${result.id}:${step.index}`, productId, result, step })]
                                : []}
                        </section>
                    )}

                    {/* What stands out */}
                    {!!result.highlights?.length && (
                        <section>
                            <span data-eyebrow>{$L.l850}</span>
                            <ul data-highlights>
                                {result.highlights.map((h) => (
                                    <li onmouseenter={() => onHover?.(h)} onmouseleave={() => onHover?.(null)}>
                                        <i class="vp:i-[hugeicons--idea-01]" />
                                        <span>{h}</span>
                                    </li>
                                ))}
                            </ul>
                        </section>
                    )}

                    {!!result.notInData.length && (
                        <p data-callout="info">
                            <i class="vp:i-[hugeicons--information-circle]" />
                            <span>
                                <b>{$L.l844}:</b> {result.notInData.join(" ")}
                            </span>
                        </p>
                    )}

                    {/* Next */}
                    {(result.nextStep || !!result.followUps?.length) && (
                        <section data-next>
                            {result.nextStep && (
                                <p>
                                    <i class="vp:i-[hugeicons--arrow-right-double]" />
                                    <span>
                                        <b>{$L.l851}:</b> {result.nextStep}
                                    </span>
                                </p>
                            )}
                            {!!result.followUps?.length && onAsk && (
                                <div data-followups>
                                    {result.followUps.map((q) => (
                                        <button type="button" onclick={() => onAsk(q)}>
                                            {q}
                                        </button>
                                    ))}
                                </div>
                            )}
                        </section>
                    )}

                    {/* Show how: the plan in plain words, where it ran and the SQL of every step */}
                    {!!result.steps.length && (
                        <details data-show-how>
                            <summary>
                                <i class="vp:i-[hugeicons--source-code]" />
                                {$L.l5222}
                            </summary>
                            {result.source && (
                                <p data-source>
                                    {$L.l5223}: <b>{result.source}</b>
                                </p>
                            )}
                            <ol>
                                {result.steps.map((s) => (
                                    <li>
                                        <b>
                                            {s.index + 1}. {s.entityName}
                                            <span>{fmt(s.count)}</span>
                                        </b>
                                        {s.via && <small>{s.via}</small>}
                                        {!!s.filters.length && <small>{s.filters.join(" · ")}</small>}
                                        {s.rankedBy && (
                                            <small>
                                                {$L.l5225}: {s.rankedBy}
                                            </small>
                                        )}
                                        {s.sql && (
                                            <div data-sql>
                                                <pre>
                                                    <code>{s.sql}</code>
                                                </pre>
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-ghost vp:btn-xs"
                                                    onclick={() => navigator.clipboard?.writeText(s.sql || "")}
                                                >
                                                    <i class="vp:i-[hugeicons--copy-01]" />
                                                    {$L.l5227}
                                                </button>
                                            </div>
                                        )}
                                    </li>
                                ))}
                            </ol>
                        </details>
                    )}
                </div>
            );
        },
    };
};
