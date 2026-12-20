import m from "mithril";
import { $L } from "@core/locales";
import { DataStaleBadge, freshnessOf } from "@elements/DataFreshness";
import { literalMarkup } from "@core/html";
import { BIOntologyModel, BIOntologyGraph } from "@modules/bi/BIOntologyGraph";
import { newBuildTrace, type BuildTrace, type TraceStageName } from "@modules/bi/BIBuildTrace";

/**
 * How a PulseIQ answer was reached. The backend attaches a "context" chunk: the product asked against, each of its
 * data products (the ones the SQL read are used, the rest greyed), the business concepts matched in the question,
 * and reasoning stages in the shape of PulseBI's build trace.
 */

const camel = (k: string) => k.charAt(0).toLowerCase() + k.slice(1);
/** Threads saved earlier may come back with PascalCase keys; the trace reads camelCase. */
const camelize = (v: any): any =>
    Array.isArray(v)
        ? v.map(camelize)
        : v && typeof v == "object"
          ? Object.fromEntries(Object.entries(v).map(([k, x]) => [camel(k), camelize(x)]))
          : v;

/** The context chunk of a response, wherever it sits (on its own or inside the tabs). */
export const answerContextOf = (conversation?: VPTypeAIChats.Conversations[number]): VPTypeAIChats.AnswerContext | undefined => {
    const chunks: Array<any> = (conversation as any)?.chunks ?? [];
    // the answer's own context first (a research report's sits at the top level); then a single answer's, in its tabs
    const own = chunks.find((c) => c?.type == "context");
    if (own) return camelize(own.data);
    for (const c of chunks) {
        if (c?.type == "tabs") {
            const inner = (c.data ?? []).find((x: any) => x?.type == "context");
            if (inner) return camelize(inner.data);
        }
    }
    return undefined;
};

/** The context's stages as a PulseBI build trace (rendered by BIBuildTrace). */
export const answerTrace = (context: VPTypeAIChats.AnswerContext): BuildTrace => {
    const trace = newBuildTrace();
    for (const s of context.stages ?? []) {
        const stage = s.stage as any;
        if (stage?.stage) trace.stages[stage.stage as TraceStageName] = { ...stage, title: s.title };
    }
    return trace;
};

/** "Certified sources only": that the mode was on, and which certified items were used (or that nothing was). Shown in the answer's Reasoning. */
export const certifiedSources = (certified?: VPTypeAIChats.AnswerContext["certified"]) =>
    certified?.on && (
        <section data-certified-sources>
            <h5>
                <i class="vp:i-[hugeicons--checkmark-badge-01]" />
                <span data-certified-line>{certified.line || $L.l13790 + ": on"}</span>
            </h5>
            {certified.refused ? (
                <p data-muted>{certified.reason ? `${certified.reason} ${$L.l13798}` : $L.l13798}</p>
            ) : (
                <dl>
                    {!!certified.products?.length && [<dt>{$L.l13794}</dt>, <dd>{certified.products.join(", ")}</dd>]}
                    {!!certified.glossaryTerms?.length && [<dt>{$L.l13795}</dt>, <dd>{certified.glossaryTerms.join(", ")}</dd>]}
                    {!!certified.metrics?.length && [<dt>{$L.l13796}</dt>, <dd>{certified.metrics.join(", ")}</dd>]}
                </dl>
            )}
            {!!certified.notUsed?.length && (
                <small data-muted>{certified.notUsed.map((n) => `${n} (${$L.l13797.toLowerCase()})`).join(", ")}</small>
            )}
        </section>
    );

export const ChunkContext: m.Component<{ chunk: VPTypeAIChats.ChunkContext }> = {
    view: ({ attrs: { chunk } }) => {
        const context = camelize(chunk.data) as VPTypeAIChats.AnswerContext,
            assets = context.assets ?? [],
            used = assets.filter((a) => a.used),
            model = context.stages?.map((s) => s.stage as any).find((s) => s?.stage == "model"),
            entities = model?.entities ?? [],
            graph = { entities, relationships: model?.relationships ?? [], title: model?.productName };
        const certified = context.certified;
        const certifiedSection = certifiedSources(certified);
        if (certified?.refused) return <li data-chunk-context>{certifiedSection}</li>;
        return (
            <li data-chunk-context>
                {certifiedSection}
                <header>
                    <span>{$L.l1778.replace("%p%", context.productName ?? "")}</span>
                    {!!context.concepts?.length && (
                        <span data-concepts>
                            <small>{$L.l1779}</small>
                            {context.concepts.map((c) => (
                                <b data-chip="business">{c}</b>
                            ))}
                        </span>
                    )}
                </header>

                {/** the product's ontology: the entities this answer read solid, their neighbours faded, the rest faint */}
                <section>
                    <h5>{$L.l1780}</h5>
                    {context.ontologyProductId && entities.length
                        ? [
                              m(BIOntologyModel, {
                                  key: `${context.ontologyProductId}:${entities.map((e: any) => e.name).join(",")}`,
                                  productId: context.ontologyProductId,
                                  names: entities.map((e: any) => e.name),
                                  title: model?.productName ? $L.l1396.replace("%p%", model.productName) : $L.l1780,
                                  fallback: graph,
                              }),
                          ]
                        : entities.length
                          ? m(BIOntologyGraph, graph)
                          : <p data-muted>{context.ontologyProductId ? $L.l5353 : $L.l1784}</p>}
                    {!!entities.length && (
                        <small data-legend>
                            <span data-dot="used" />
                            {$L.l1072}
                            <span data-dot="related" />
                            {$L.l1073}
                            {context.ontologyProductId && [<span data-dot="other" />, $L.l1395]}
                        </small>
                    )}
                </section>

                {/** every data product of the product: the ones the query read active, the others greyed out */}
                <section>
                    <h5>
                        {$L.l1781}
                        <small>
                            {$L.l1782.replace("%u%", String(used.length)).replace("%n%", String(assets.length))}
                        </small>
                    </h5>
                    <ul data-assets>
                        {assets.map((a) => (
                            <li data-used={a.used ? "true" : "false"} title={a.used ? a.table : $L.l1783}>
                                <i class={a.used ? "vp:i-[hugeicons--database-02]" : "vp:i-[hugeicons--database]"} />
                                <span>
                                    <b>{a.entity ?? a.name}</b>
                                    <small>{a.entity && a.entity != a.name ? a.name : (a.table ?? "")}</small>
                                </span>
                            </li>
                        ))}
                    </ul>
                </section>
            </li>
        );
    },
};

const plural = (word: string, n = 2) =>
    n == 1 ? word : /[^aeiou]y$/i.test(word) ? word.slice(0, -1) + "ies" : /(s|x|ch|sh)$/i.test(word) ? word + "es" : word + "s";

/** The answer's headline, above its summary: the metric by its row entity ("Booking revenue by airport"). */
export const answerTitleText = (context?: VPTypeAIChats.AnswerContext) => {
    const b = context?.basis;
    if (!b?.metric) return "";
    // "Flights operated per route" already names its grouping: no "by origin-destination route" after it
    const grouped = !b.entity || /\b(per|by|for each|across)\b/i.test(b.metric);
    return grouped ? b.metric : $L.l1785.replace("%m%", b.metric).replace("%e%", b.entity!);
};

export const AnswerTitle: m.Component<{ context: VPTypeAIChats.AnswerContext }> = {
    view: ({ attrs: { context } }) => {
        const title = answerTitleText(context);
        return [title ? <h2 data-answer-title>{title}</h2> : null, m(AnswerFreshness, { context })];
    },
};

/**
 * When a table the answer was read from has an open freshness incident: the same "Data may be out of date" badge as on
 * boards, plus a plain sentence in the answer. Neither names a source (a person who may open the table also gets a link).
 */
export const AnswerFreshness: m.Component<{ context: VPTypeAIChats.AnswerContext }> = {
    view: ({ attrs: { context } }) => {
        const used = (context.assets ?? []).filter((a) => a.used && a.tableKey);
        const tables = (used.length ? used : (context.assets ?? []).filter((a) => a.tableKey)).map((a) => a.tableKey!);
        const products = context.productId ? [context.productId] : [];
        if (!freshnessOf(products, tables)?.stale) return null;
        return (
            <div data-answer-freshness>
                {m(DataStaleBadge, { products, tables })}
                <p data-answer-caveat>Caveat: the data behind this answer may be out of date, so the numbers may not include the latest changes.</p>
            </div>
        );
    },
};

/**
 * What the answer rests on, under its chart: how the metric is computed, how much of the entity appears and why the
 * rest is missing ("9 of 45 airports appear · only airports with departing flights that have bookings"), and the
 * assumptions behind it (folded).
 */
export const AnswerBasis: m.ClosureComponent<{ context: VPTypeAIChats.AnswerContext }> = () => {
    let expanded = false;
    return {
        view: ({ attrs: { context } }) => {
            const b = context.basis;
            if (!b?.metric) return null;
            const entities = b.entity ? plural(b.entity) : "",
                partial = b.total != null && b.shown != null && b.shown < b.total,
                coverage = b.truncated
                    ? $L.l1788.replace("%s%", String(b.shown))
                    : b.total != null && b.shown != null && b.entity
                      ? (partial ? $L.l1786.replace("%s%", String(b.shown)) : $L.l1787)
                            .replace("%t%", String(b.total))
                            .replace("%e%", entities)
                      : "",
                assumptions = b.assumptions ?? [];
            return (
                <footer data-answer-basis>
                    <p>
                        <small>{$L.l1794}</small>
                        {b.measure && <span>{b.measure}</span>}
                        {coverage && <span data-coverage={partial || b.truncated ? "partial" : "full"}>{coverage}</span>}
                        {partial && b.appearsWhen && (
                            <span data-why>{$L.l1795.replace("%w%", b.appearsWhen.charAt(0).toLowerCase() + b.appearsWhen.slice(1))}</span>
                        )}
                        {!!assumptions.length && (
                            <button type="button" data-link onclick={() => (expanded = !expanded)}>
                                {expanded ? $L.l1791 : $L.l1796.replace("%n%", String(assumptions.length))}
                            </button>
                        )}
                    </p>
                    {expanded && (
                        <ul>
                            {assumptions.map((a) => (
                                <li>{a}</li>
                            ))}
                        </ul>
                    )}
                </footer>
            );
        },
    };
};

/** A figure in the answer's own format: $16M, 100K, 5.7%, 328. */
export const formatFigure = (v: number | undefined, format: string) => {
    if (v == null || !isFinite(v)) return "–";
    if (format == "percent") return `${(v * 100).toFixed(1)}%`;
    if (format == "percent100") return `${v.toFixed(1)}%`;
    const a = Math.abs(v),
        [n, unit] = a >= 1e9 ? [v / 1e9, "B"] : a >= 1e6 ? [v / 1e6, "M"] : a >= 1e4 ? [v / 1e3, "K"] : [v, ""],
        text = unit
            ? `${n.toFixed(Math.abs(n) >= 100 ? 0 : 1).replace(/\.0$/, "")}${unit}`
            : Math.abs(n) >= 100
              ? Math.round(n).toLocaleString()
              : String(Math.round(n * 10) / 10);
    return (format == "currency" ? "$" : "") + text;
};

const plural2 = (word: string, n: number) => (n == 1 ? word : plural(word, n));

/**
 * The answer's key figures, under its title: how many rows, the total, the average, the highest and lowest (with
 * who holds them) and how concentrated it is. Computed in the warehouse over the whole result.
 */
/**
 * "2024-01-01T00:00:00.000Z" → "Jan 2024" (first of a month) or "Mar 5, 2024"; other labels as they are.
 * daily: the rows are days, so the first of a month is a day too ("Sep 1, 2026", never "Sep 2026").
 */
export const labelOf = (label?: string, daily = false) => {
    if (!label) return label;
    const m_ = /^(\d{4})-(\d{2})-(\d{2})(?:[T ](\d{2}):(\d{2})(?::[\d.]+)?)?(?:Z|[+-]\d{2}:?\d{2})?$/.exec(label.trim());
    if (!m_) return label;
    const [, y, mo, d, h, mi] = m_,
        date = new Date(Date.UTC(+y, +mo - 1, +d));
    if (isNaN(+date)) return label;
    const withTime = h != null && (+h || +mi);
    return d == "01" && !withTime && !daily
        ? date.toLocaleDateString(undefined, { month: "short", year: "numeric", timeZone: "UTC" })
        : date.toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric", timeZone: "UTC" }) + (withTime ? ` ${h}:${mi}` : "");
};

export const KeyFigures: m.Component<{ context: VPTypeAIChats.AnswerContext }> = {
    view: ({ attrs: { context } }) => {
        const b = context.basis,
            f = b?.figures;
        if (!f || f.rows < 2) return null;
        // "origin-destination airport pair" reads "airport pair" on a small tile
        // "route (origin-destination pair)" reads "route"; "origin-destination airport pair" reads "airport pair"
        const bare = (b?.entity ?? "").replace(/\s*\([^)]*\)/g, "").trim(),
            entity = bare.length > 16 ? bare.split(/\s+/).slice(-2).join(" ") : bare;
        // grouped by day unless every dated label is a month's first and the rows aren't named days
        // (a "flight day" answer whose peak is Sep 1 showed "Sep 2026")
        const firstOfMonth = (x?: string) => !x || /^\d{4}-\d{2}-01(?:[T ]00:00(?::00(?:\.0+)?)?)?(?:Z|[+-]\d{2}:?\d{2})?$/.test(x.trim()),
            daily = /\b(day|days|date|dates|daily)\b/i.test(b?.entity ?? "") || !(firstOfMonth(f.maxLabel) && firstOfMonth(f.minLabel));
        const tile = (label: string, value: string, note?: string, accent?: boolean) => (
            <li data-accent={accent ? "true" : undefined}>
                <small title={label}>{label}</small>
                <b>{value}</b>
                {note && <span title={note}>{note}</span>}
            </li>
        );
        return (
            <ul data-key-figures>
                {/* a top-N answer says so ("Top 10"); the server may name the rows itself ("Routes shown"), or leave the tile out */}
                {!f.hideRows && tile(
                    f.rowsLabel || (entity ? plural2(entity, f.rows) : "Rows"),
                    f.topN ? $L.l6715.replace("%n%", String(f.topN)) : f.rows.toLocaleString(),
                    undefined,
                )}
                {/* every tile names its measure (cancelled flights vs disruptions), so it reads the same as the text */}
                {f.total != null && tile(`${$L.l1798} ${f.measure.toLowerCase()}`, formatFigure(f.total, f.format), f.definition, true)}
                {f.average != null && tile(`${$L.l1799} ${f.measure.toLowerCase()}`, formatFigure(f.average, f.format), entity ? `per ${entity}` : undefined)}
                {f.max != null && tile(`${$L.l1800} ${f.measure.toLowerCase()}`, formatFigure(f.max, f.format), labelOf(f.maxLabel, daily))}
                {f.min != null && tile(`${$L.l1801} ${f.measure.toLowerCase()}`, formatFigure(f.min, f.format), labelOf(f.minLabel, daily))}
                {f.top5Share != null && tile($L.l1802, `${(f.top5Share * 100).toFixed(1)}%`, "of the total")}
            </ul>
        );
    },
};

/**
 * Key numbers in a plain-text summary stand out: amounts, percentages, multiples and counts are bold, and codes like
 * SEA-JFK are tagged. Text that already carries markup is left as it is.
 */
// not digits inside identifiers ("C216653-A196355", "v2", "A320neo")
const FIGURE = /(?<![A-Za-z0-9_])\$?-?(?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?(?:\s?(?:%|[KMB]\b|million\b|billion\b|pts?\b)|x\b)?(?![A-Za-z0-9_])/g;
const CODE = /\b([A-Z]{3}(?:[-–][A-Z]{3})?)\b/g;
const emphasized = new Map<string, string>();
/**
 * A bare number right after a capitalised word is part of a name ("Acme Air Operations 360", "Boeing 737", "Terminal
 * 4"), not a figure: it stays plain. Amounts, percentages and numbers with separators are still figures.
 */
const inName = (m: string, at: number, all: string) => /^\d+$/.test(m) && /(?:^|[\s(])[A-Z][\w&'’-]*\s$/.test(all.slice(Math.max(0, at - 40), at)) && !/^\s*(?:%|[KMB]\b)/.test(all.slice(at + m.length));
/**
 * Figures stand out in report text (chat and slides): amounts, percentages and counts in bold, years and small numbers
 * plain, and airport / route codes as tags. Works on HTML (only text outside tags changes); results are memoized.
 */
export const emphasize = (html: string) => {
    const known = emphasized.get(html);
    if (known != undefined) return known;
    const t = document.createElement("template");
    t.innerHTML = html;
    const walker = document.createTreeWalker(t.content, NodeFilter.SHOW_TEXT),
        nodes: Array<Text> = [];
    while (walker.nextNode()) nodes.push(walker.currentNode as Text);
    nodes.forEach((node) => {
        if (node.parentElement?.closest("strong, b, sup, code, a, h1, h2, h3, h4, [data-key-figures]")) return;
        const text = node.data;
        FIGURE.lastIndex = 0;
        CODE.lastIndex = 0;
        if (!FIGURE.test(text) && !CODE.test(text)) return;
        const span = document.createElement("span");
        span.innerHTML = text
            .replace(/&/g, "&amp;")
            .replace(/</g, "&lt;")
            .replace(FIGURE, (m, at: number, all: string) => (/^-?(\d{1,2}|(19|20)\d{2})$/.test(m) || inName(m, at, all) ? m : `<strong data-figure>${m}</strong>`))
            .replace(CODE, `<span data-code>$1</span>`);
        node.replaceWith(...Array.from(span.childNodes));
    });
    const out = t.innerHTML;
    if (emphasized.size > 500) emphasized.clear();
    emphasized.set(html, out);
    return out;
};


export const highlightFigures = (text: string) =>
    /<[a-z]/i.test(text)
        ? // HTML: its formatting tags stay, markup it quotes as text ("<img src=x …>", "<img") shows as text
          literalMarkup(text)
        : text
              .replace(/&/g, "&amp;")
              .replace(/</g, "&lt;")
              .replace(
                  /\$?(?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?(?:\s?(?:%|[KMB]\b|million\b|billion\b)|x\b)?/g,
                  // small counts and years ("2025") stay plain
                  (m, at: number, all: string) => (/^(\d{1,2}|(19|20)\d{2})$/.test(m) || inName(m, at, all) ? m : `<strong data-figure>${m}</strong>`),
              )
              .replace(/\b([A-Z]{3}(?:[-–][A-Z]{3})?)\b/g, `<span data-code>$1</span>`);
