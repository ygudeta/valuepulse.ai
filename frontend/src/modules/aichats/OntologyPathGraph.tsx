import m from "mithril";

/**
 * The ontology path PulseIQ planned for an answer, drawn while it is still thinking: the entities on the path in
 * order (filled), the relationships that join them (labelled, with the join keys on hover), and the entities right
 * next to the path (faded) so the path is seen inside the wider ontology. Plain SVG coloured by the theme variables,
 * so it reads in dark and light mode; it fades in when it arrives.
 */
type Path = VPTypeAIChats.OntologyPath;

const NODE_H = 30,
    GAP_X = 104,
    ROW_Y = 86,
    PAD = 14,
    CHAR_W = 7.2;

const ICON = 16;
// the entity's icon (from the ontology) sits left of the name, so a node with one is wider
const width = (name: string, onPath: boolean, icon = false) =>
    Math.max(onPath ? 96 : 74, Math.round(name.length * (onPath ? CHAR_W : 6.4)) + 28 + (icon ? ICON + 6 : 0));

export const OntologyPathGraph: m.Component<{ graph: Path }> = {
    view: ({ attrs: { graph } }) => {
        const nodes = graph?.nodes ?? [],
            edges = graph?.edges ?? [];
        if (!nodes.length) return null;
        const path = nodes.filter((n) => n.step != null).sort((a, b) => (a.step ?? 0) - (b.step ?? 0)),
            context = nodes.filter((n) => n.step == null);
        // path in one row; each context entity goes under (or above, alternating) the path entity it links to
        const pos = new Map<string, { x: number; y: number; w: number }>();
        let x = PAD;
        path.forEach((n) => {
            const w = width(n.name, true, !!n.symbol);
            pos.set(n.id, { x, y: ROW_Y, w });
            x += w + GAP_X;
        });
        const rowRight = x - GAP_X + PAD;
        // context entities alternate below / above the row, each wanting to sit centred on the path entity it links to;
        // a left-to-right sweep per row then pushes them apart so none overlap
        const rows: Array<Array<{ id: string; want: number; w: number }>> = [[], []];
        context.forEach((n, i) => {
            const link = edges.find((e) => (e.from == n.id && pos.has(e.to)) || (e.to == n.id && pos.has(e.from)));
            const anchor = link ? pos.get(link.from == n.id ? link.to : link.from)! : pos.get(path[0]?.id) ?? { x: PAD, y: ROW_Y, w: 100 };
            rows[i % 2].push({ id: n.id, want: anchor.x + anchor.w / 2, w: width(n.name, false, !!n.symbol) });
        });
        let maxX = rowRight;
        rows.forEach((row, r) => {
            let right = PAD - 12;
            row.sort((a, b) => a.want - b.want).forEach((c) => {
                const nx = Math.max(right + 12, c.want - c.w / 2, PAD);
                pos.set(c.id, { x: nx, y: r == 0 ? ROW_Y + 66 : ROW_Y - 66, w: c.w });
                right = nx + c.w;
                maxX = Math.max(maxX, right + PAD);
            });
        });
        const W = Math.max(maxX, 280),
            H = ROW_Y + 66 + NODE_H + PAD;
        const center = (id: string) => {
            const p = pos.get(id)!;
            return { cx: p.x + p.w / 2, cy: p.y + NODE_H / 2 };
        };
        // one line per pair of entities (a path that revisits an entity repeats a relationship)
        const seen = new Set<string>();
        const drawn = edges.filter((e) => {
            const k = [e.from, e.to].sort().join("|") + (e.onPath ? "#p" : "");
            if (!pos.has(e.from) || !pos.has(e.to) || seen.has(k)) return false;
            seen.add(k);
            return true;
        });
        const order = new Map(path.map((n, i) => [n.id, i] as const));
        return (
            <figure data-onto-path>
                <svg viewBox={`0 0 ${W} ${H}`} width={W} height={H} role="img" aria-label={path.map((n) => n.name).join(" → ")}>
                    <defs>
                        <marker id="onto-arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
                            <path d="M0,0 L10,5 L0,10 z" data-onto-arrow />
                        </marker>
                    </defs>
                    {/* relationships to the context entities first, so the path is drawn over them */}
                    {drawn
                        .filter((e) => !e.onPath)
                        .map((e) => {
                            const a = center(e.from),
                                b = center(e.to);
                            return (
                                <line x1={a.cx} y1={a.cy} x2={b.cx} y2={b.cy} data-onto-edge="context">
                                    <title>{`${nameOf(nodes, e.from)} ${e.label ?? ""} ${nameOf(nodes, e.to)}`}</title>
                                </line>
                            );
                        })}
                    {drawn
                        .filter((e) => e.onPath)
                        .map((e, i) => {
                            const a = pos.get(e.from)!,
                                b = pos.get(e.to)!;
                            const tip = <title>{e.keys ? `${e.label ?? ""} — ${e.keys}` : e.label ?? ""}</title>;
                            // entities next to each other on the path: a straight arrow between them
                            if (Math.abs((order.get(e.from) ?? 0) - (order.get(e.to) ?? 0)) <= 1) {
                                const leftToRight = a.x < b.x,
                                    x1 = leftToRight ? a.x + a.w : a.x,
                                    x2 = leftToRight ? b.x : b.x + b.w,
                                    y = ROW_Y + NODE_H / 2,
                                    mid = (x1 + x2) / 2;
                                return (
                                    <g data-onto-hop opacity="0">
                                        {fadeIn(150 + i * 220)}
                                        {tip}
                                        <line x1={x1} y1={y} x2={x2} y2={y} data-onto-edge="path" marker-end="url(#onto-arrow)" />
                                        <text x={mid} y={y - 8} text-anchor="middle" data-onto-label>
                                            {clip(e.label ?? "", Math.max(8, Math.round(Math.abs(x2 - x1) / 6)))}
                                        </text>
                                    </g>
                                );
                            }
                            // further apart (the path came back to an entity): an arc over the row, not through the boxes between
                            const x1 = a.x + a.w / 2,
                                x2 = b.x + b.w / 2,
                                y = ROW_Y,
                                mid = (x1 + x2) / 2;
                            return (
                                <g data-onto-hop opacity="0">
                                    {fadeIn(150 + i * 220)}
                                    {tip}
                                    <path d={`M${x1},${y} Q${mid},${y - 54} ${x2},${y}`} data-onto-edge="path" fill="none" marker-end="url(#onto-arrow)" />
                                    <text x={mid} y={y - 30} text-anchor="middle" data-onto-label>
                                        {clip(e.label ?? "", 24)}
                                    </text>
                                </g>
                            );
                        })}
                    {nodes.map((n, i) => {
                        const p = pos.get(n.id);
                        if (!p) return null;
                        const onPath = n.step != null;
                        return (
                            <g data-onto-node={onPath ? "path" : "context"} data-colored={n.color ? "" : undefined} opacity="0">
                                {fadeIn(onPath ? (n.step ?? 0) * 220 : 500 + i * 60)}
                                <title>{[n.name, n.table && `table ${n.table}`, ...(n.filters ?? [])].filter(Boolean).join("\n")}</title>
                                {/* the entity's own colour and icon, as in the Reasoning graph and the product's Ontology tab */}
                                <rect
                                    x={p.x}
                                    y={p.y}
                                    width={p.w}
                                    height={NODE_H}
                                    rx={NODE_H / 2}
                                    {...(n.color
                                        ? { stroke: n.color, fill: n.color, "fill-opacity": onPath ? "0.24" : "0.08", "stroke-opacity": onPath ? "1" : "0.55" }
                                        : {})}
                                />
                                {n.symbol && (
                                    <foreignObject x={p.x + 11} y={p.y + (NODE_H - ICON) / 2} width={ICON} height={ICON}>
                                        {/* HTML inside SVG: Mithril keeps the SVG namespace unless told, and an SVG <i> shows no icon */}
                                        <i
                                            xmlns="http://www.w3.org/1999/xhtml"
                                            class={`${n.symbol} vp:block vp:size-4`}
                                            data-onto-icon
                                            style={n.color ? { color: n.color } : undefined}
                                        />
                                    </foreignObject>
                                )}
                                <text x={p.x + p.w / 2 + (n.symbol ? (ICON + 6) / 2 : 0)} y={p.y + NODE_H / 2 + 4.5} text-anchor="middle">
                                    {n.name}
                                </text>
                                {onPath && n.table && (
                                    <text x={p.x + p.w / 2} y={p.y + NODE_H + 14} text-anchor="middle" data-onto-table>
                                        {clip(n.table.split(".").at(-1) ?? n.table, 22)}
                                    </text>
                                )}
                            </g>
                        );
                    })}
                </svg>
                {(graph.ranking || graph.reading) && <figcaption>{graph.ranking ? `Ranked by ${graph.ranking}` : graph.reading}</figcaption>}
            </figure>
        );
    },
};

/** appear after `ms` (SVG animation: no inline styles, plays once when the graph is drawn) */
const fadeIn = (ms: number) => <animate attributeName="opacity" from="0" to="1" begin={`${ms}ms`} dur="450ms" fill="freeze" />;

const nameOf = (nodes: Path["nodes"], id: string) => nodes.find((n) => n.id == id)?.name ?? id;
const clip = (s: string, n: number) => (s.length > n ? s.slice(0, n - 1) + "…" : s);
