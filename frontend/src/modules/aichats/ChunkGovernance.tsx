import m from "mithril";

type Link = VPTypeAIChats.GovernanceLink;

const KIND: Record<string, string> = { dashboard: "Dashboard", report: "Report", kpi: "Certified KPI" };
const tag = (l: Link) => (l.inferred ? `inferred by ${l.rule}` : "stated");

/** The data path of a chain as boxes and arrows: column → table → product → dashboard or report. */
const Graph: m.Component<{ links: Link[] }> = {
    view: ({ attrs: { links } }) => {
        const path = links.filter((l) => !l.inferred);
        const conclusions = links.filter((l) => l.inferred);
        const nodes = [path[0]?.from, ...path.map((l) => l.to)];
        return (
            <div data-gov-graph aria-hidden="true">
                {nodes.map((node, i) => [
                    i > 0 && (
                        <span data-gov-edge>
                            <small>stated</small>
                            <i class="vp:i-[tabler--arrow-right]" />
                        </span>
                    ),
                    <span data-gov-node>{node}</span>,
                ])}
                {conclusions.map((l) => (
                    <span data-gov-node data-inferred>
                        <small>
                            inferred by {l.rule}
                        </small>
                        {l.from} {l.relation} {l.to}
                    </span>
                ))}
            </div>
        );
    },
};

/** An impact or definition-change question answered from the governance graph. */
export const ChunkGovernance: m.Component<{ chunk: VPTypeAIChats.ChunkGovernance }> = {
    view: ({ attrs: { chunk } }) => {
        const a = chunk.data;
        return (
            <li data-chunk-governance data-kind={a.kind}>
                {a.whatIf && <span data-gov-whatif>What-if: nothing was changed</span>}
                <h3 role={a.kind === "unavailable" ? "alert" : undefined}>{a.headline}</h3>
                {a.results.map((r) => (
                    <section data-gov-result>
                        <h4>
                            <span data-gov-kind>{KIND[r.kind] ?? r.kind}</span>
                            {r.url ? m(m.route.Link, { href: r.url }, r.name) : r.name}
                            {r.owner && <small>Owner: {r.owner}</small>}
                        </h4>
                        {r.chains.map((links) => [
                            m(Graph, { links }),
                            <details data-gov-text open>
                                <summary>Chain as text</summary>
                                <ol>
                                    {links.map((l) => (
                                        <li>
                                            {l.from} {l.relation} {l.to} <em>({tag(l)})</em>
                                        </li>
                                    ))}
                                </ol>
                            </details>,
                        ])}
                    </section>
                ))}
                {a.kind !== "unavailable" && (
                    <footer data-gov-meta>
                        {a.results.length > 0 && (
                            <ul>
                                {a.rules.map((r) => (
                                    <li>
                                        <b>Rule {r.id}</b>: {r.sentence}
                                    </li>
                                ))}
                            </ul>
                        )}
                        <p>
                            Graph synced {a.syncedAt ? new Date(a.syncedAt).toLocaleString() : "never"} · Reasoner: {a.reasoner} · Skipped:{" "}
                            {a.skipped.length ? a.skipped.join("; ") : "nothing"}
                        </p>
                        <p>{a.accessLine}</p>
                    </footer>
                )}
            </li>
        );
    },
};
