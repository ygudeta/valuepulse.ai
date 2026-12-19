import m from "mithril";
import dagre from "@dagrejs/dagre";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

export type GraphTools = {
    fit: () => Promise<void>;
    reset: () => Promise<void>;
    move: (id?: string, inner?: string) => Promise<any>;
    draw: (anchor?: string, unfit?: boolean) => Promise<any>;
    zoom: (factor?: number) => Promise<any>;
};

/**
 * To have connecting edge lines each node may have
 * `data-anchor-tail="id"` and `data-anchor-head="id"`.
 */
export interface GraphBoard {
    nodes?: Array<{
        id: string;
        element: m.Children;
        isBase?: boolean;
    }>;
    edges?: Array<string>; //in the form of `${source}${$V.separator}${target}`
    links?: Array<{
        id: string; //in the form of `${source}${$V.separator}${target}`
        className?: string;
    }>;
    labels?: Array<{
        link: string; //in the form of `${source}${$V.separator}${target}`
        element: m.Children;
        className?: string;
    }>;
    gaps?: {
        x?: number; //in rems = 4
        y?: number; //in rems = 3
    };
    direction?: "TB" | "BT" | "LR" | "RL"; //="LR"
    curvature?: number; //from 0 upto 1 = 0.7
    navigation?: "right";
    resize?: "fit" | "draw" | "reset";
    /** Fitting also zooms out so the whole graph shows (a small preview); default: centre only, at full size */
    fitScale?: boolean;
    /** With fitScale: the smallest zoom a fit may use (default 0.2); lower it so a very large graph still fits whole */
    fitFloor?: number;
    className?: string;
    onMount?: (tools: GraphTools) => void;
    getBase?: () => string | void;
}

export const GraphBoard: m.ClosureComponent<GraphBoard> = ({ attrs }) => {
    let resizeObserver: ResizeObserver,
        boardElement = null as HTMLElement | null,
        board = attrs,
        base = null as null | string,
        canvas = document.createElement("div"),
        scale = 1,
        graph = new dagre.graphlib.Graph().setDefaultEdgeLabel(() => ({}));
    const graphID = $U.random.id(),
        translate = { x: 0, y: 0 },
        elements = {
            nodes: new Map() as Map<string, HTMLElement>,
            links: new Map() as Map<string, SVGPathElement>,
            labels: new Map() as Map<string, HTMLElement>,
        },
        nodePositions = new Map() as Map<string, { x: number; y: number }>,
        transform = (smooth = true) => {
            canvas.classList[smooth ? "add" : "remove"]("vp:sh-transform-smooth");
            canvas.style.transform = `
                    translate(${translate.x}px, ${translate.y}px) 
                    scale(${scale})
                `;
        },
        zoom = (factor?: number) => {
            const oldScale = scale,
                newScale = factor ? oldScale + factor : 1;
            if (!(newScale > 0.2 && newScale < 3.1)) return;
            translate.x *= newScale / oldScale;
            translate.y *= newScale / oldScale;
            scale = newScale;
            transform();
            m.redraw();
        },
        fit = (smooth = true) => {
            const { width, height } = graph.graph();
            const ratio = width && height ? Math.min(canvas.offsetWidth / width, canvas.offsetHeight / height) * 0.92 : 1;
            // a preview shows the whole graph: zoom out until it fits (never above full size)
            board.fitScale && width && height && (scale = Math.max(board.fitFloor ?? 0.2, Math.min(1, ratio)));
            // a large graph (e.g. a 51-entity ontology) centred at full size shows the empty middle of the layout:
            // zoom out while it stays readable, otherwise centre on the selected (base) node
            if (!board.fitScale && ratio < 1) {
                if (ratio < 0.35) return move();
                scale = ratio;
            }
            translate.x = ((canvas.offsetWidth - (width || 0)) / 2) * scale;
            translate.y = ((canvas.offsetHeight - (height || 0)) / 2) * scale;
            transform(smooth);
        },
        move = (nodeID?: string, inner?: string) => {
            nodeID =
                nodeID ||
                attrs.getBase?.() ||
                base ||
                board.nodes?.find((node) => node.isBase)?.id ||
                elements.nodes.keys().next().value;
            const nodeElement = elements.nodes.get(nodeID || ":::"),
                nodePosition = nodePositions.get(nodeID || ":::");
            if (!nodeElement || !nodePosition) return;
            // `inner` (a selector) centres one element inside a tall node instead of the whole node
            const target = (inner && nodeElement.querySelector<HTMLElement>(inner)) || nodeElement,
                from = nodeElement.getBoundingClientRect(),
                to = target.getBoundingClientRect(),
                dx = (to.left - from.left) / (scale || 1),
                dy = (to.top - from.top) / (scale || 1);
            translate.x = (canvas.offsetWidth - target.offsetWidth) / 2 - nodePosition.x - dx;
            translate.y = (canvas.offsetHeight - target.offsetHeight) / 2 - nodePosition.y - dy;
            scale = 1;
            transform();
            m.redraw();
        },
        draw = (anchorNodeID?: string, unfit = false) => {
            board.direction = board.direction ?? "LR";
            const scaleOriginal = scale,
                isHorizontal = board.direction == "LR" || board.direction == "RL",
                nodesep = board.gaps?.y,
                ranksep = board.gaps?.x,
                curvature = board?.curvature == 0 ? board?.curvature : board?.curvature || 0.7,
                edgeIDs = board.edges || [];
            let anchorNode = {
                element: undefined as undefined | HTMLElement,
                oldBounds: undefined as undefined | DOMRect,
                newBounds: undefined as undefined | DOMRect,
            };
            // measure at full size: node sizes and link anchors come from the screen, so a zoomed-out canvas
            // (a preview, or the user's zoom) would lay the graph out from shrunken boxes
            if (!anchorNodeID && scale != 1) {
                scale = 1;
                transform(false);
            }
            if (anchorNodeID) {
                scale = 1;
                transform(false);
                anchorNode.element = elements.nodes.get(anchorNodeID || ":::");
                anchorNode.oldBounds = anchorNode.element?.getBoundingClientRect();
            }
            const canvasBounds = canvas.getBoundingClientRect();

            // Update graph parameters
            graph.setGraph({
                ranker: "longest-path",
                rankdir: board.direction,
                nodesep: $U.convert.remToPx(nodesep == 0 ? nodesep : nodesep || 3),
                ranksep: $U.convert.remToPx(ranksep == 0 ? ranksep : ranksep || 4),
            });
            //Feed nodes to graph
            for (const [nodeID, nodeElement] of elements.nodes) {
                const nodeBounds = nodeElement.getBoundingClientRect();
                graph.setNode(nodeID, { width: nodeBounds.width, height: nodeBounds.height });
            }
            //Feed edges and related labels to graph, clean
            //Remove lost edges
            for (const { v, w } of graph.edges()) {
                edgeIDs.includes(v + $V.separator + w) || graph.removeEdge(v, w);
            }
            //Upsert edges
            for (const edgeID of edgeIDs) {
                const labelBounds = elements.labels.get(edgeID)?.getBoundingClientRect();
                graph.setEdge(...(edgeID.split($V.separator) as [string, string]), {
                    width: labelBounds?.width,
                    height: labelBounds?.height,
                });
            }

            //Calculate nodes layout
            dagre.layout(graph);

            //Set nodes' position
            for (const [nodeID, nodeElement] of elements.nodes) {
                const layoutNode = graph.node(nodeID),
                    positionX = layoutNode.x - layoutNode.width / 2,
                    positionY = layoutNode.y - layoutNode.height / 2;
                nodePositions.set(nodeID, { x: positionX, y: positionY });
                nodeElement.style.transform = `translate(${positionX}px, ${positionY}px)`;
            }

            //Set links' pathes and related labels
            for (const [linkID, linkPath] of elements.links) {
                const [sourceID, targetID] = linkID.split($V.separator),
                    tailAnchor = canvas.querySelector(`[data-anchor-tail="${targetID}"]`),
                    headAnchor = canvas.querySelector(`[data-anchor-head="${sourceID}"]`);
                if (tailAnchor && headAnchor) {
                    const tailBounds = tailAnchor.getBoundingClientRect(),
                        headBounds = headAnchor.getBoundingClientRect(),
                        labelElement = elements.labels.get(linkID),
                        x1 = headBounds.x - canvasBounds.x + headBounds.width / 2,
                        y1 = headBounds.y - canvasBounds.y + headBounds.height / 2,
                        x2 = tailBounds.x - canvasBounds.x + tailBounds.width / 2,
                        y2 = tailBounds.y - canvasBounds.y + tailBounds.height / 2,
                        gap = isHorizontal ? Math.abs(x2 - x1) : Math.abs(y2 - y1),
                        c1x = isHorizontal ? x1 + gap * curvature : x1,
                        c1y = isHorizontal ? y1 : y1 + gap * curvature,
                        c2x = isHorizontal ? x2 - gap * curvature : x2,
                        c2y = isHorizontal ? y2 : y2 - gap * curvature;
                    linkPath.setAttribute(
                        "d",
                        `M ${x1} ${y1} C ${c1x} ${c1y} ${c2x} ${c2y} ${x1 == x2 ? x2 + 0.01 : x2} ${y1 == y2 ? y2 + 0.01 : y2}`,
                    );
                    if (labelElement) {
                        const labelBounds = labelElement.getBoundingClientRect(),
                            labelX = (x2 + x1) / 2 - labelBounds.width / 2,
                            labelY = (y2 + y1) / 2 - labelBounds.height / 2;
                        labelElement.style.transform = `translate(${labelX}px, ${labelY}px)`;
                    }
                }
            }

            //Anchor to node, if any
            if (anchorNode.element && anchorNode.oldBounds) {
                scale = scaleOriginal;
                anchorNode.newBounds = anchorNode.element.getBoundingClientRect();
                translate.x -= (anchorNode.newBounds.x - anchorNode.oldBounds.x) * scale;
                translate.y -= (anchorNode.newBounds.y - anchorNode.oldBounds.y) * scale;
                transform(false);
            } else {
                scale = scaleOriginal;
                unfit ? transform(false) : fit(false);
            }

            canvas.setAttribute("data-graph-canvas", "ready");
        },
        reset = async () => {
            scale = 1;
            transform(false);
            await $U.dom.nextFrame();
            draw();
            m.redraw();
        },
        drag = {
            x: 0,
            y: 0,
            down: false,
            frame: null as null | number,
            ondown: (event: PointerEvent) => {
                (event as any).redraw = false;
                drag.down = true;
                drag.x = event.clientX - translate.x;
                drag.y = event.clientY - translate.y;
            },
            onmove: (event: PointerEvent) => {
                if (!drag.down) return;
                translate.x = event.clientX - drag.x;
                translate.y = event.clientY - drag.y;
                if (!drag.frame) {
                    drag.frame = requestAnimationFrame(() => {
                        transform(false);
                        drag.frame = null;
                    });
                    boardElement?.setPointerCapture(event.pointerId);
                }
            },
            onup: (event: PointerEvent) => {
                drag.down = false;
                if (drag.frame) {
                    boardElement?.releasePointerCapture(event.pointerId);
                    cancelAnimationFrame(drag.frame);
                    drag.frame = null;
                }
            },
        },
        navigationTools = [
            { title: $L.l239, icon: $A.icons.ui.zoomIn, action: () => zoom(0.1) }, //Zoom In
            { title: $L.l240, icon: $A.icons.ui.zoomOut, action: () => zoom(-0.1) }, //Zoom Out
            { title: $L.l241, icon: $A.icons.ui.zoomReset, action: () => zoom() }, //Zoom Reset
            { title: $L.l242, icon: $A.icons.ui.focusCentered, action: () => fit() }, //Align Center
            { title: $L.l243, icon: $A.icons.ui.navigation, action: () => move() }, //To Base
        ];
    return {
        onremove: () => {
            resizeObserver?.disconnect();
            $U.events.remove(["pointermove", "pointerup"], $V.events, graphID);
        },
        onbeforeupdate: ({ attrs }) => {
            board = attrs as any;
            const baseNode = attrs.nodes?.find((node) => node.isBase);
            baseNode && (base = baseNode.id);
        },
        oncreate: async ({ dom }) => {
            boardElement = dom as HTMLElement;
            $U.events.set(["pointermove"], $V.events, drag.onmove as any, graphID);
            $U.events.set(["pointerup"], $V.events, drag.onup as any, graphID);
            await $U.dom.waitForAnimation(dom.closest("[data-dialog-mode]"));
            draw();
            attrs.onMount?.({
                draw: async (anchorNodeID?: string, unfit?: boolean) => {
                    await new Promise<void>((resolveMicrotask) => queueMicrotask(resolveMicrotask));
                    await $U.dom.nextFrame();
                    draw(anchorNodeID, unfit);
                },
                fit: async () => {
                    await $U.dom.nextFrame();
                    fit();
                },
                reset: async () => {
                    await $U.dom.nextFrame();
                    await reset();
                },
                move: async (nodeID?: string, inner?: string) => {
                    await $U.dom.nextFrame();
                    move(nodeID, inner);
                },
                zoom: async (factor?: number) => {
                    await $U.dom.nextFrame();
                    zoom(factor);
                },
            });
            resizeObserver = new ResizeObserver(() => {
                switch (board.resize) {
                    case "fit":
                        return fit();
                    case "draw":
                        return draw();
                    case "reset":
                        return reset();
                }
            });
            resizeObserver.observe(dom);
        },
        view: ({ attrs: { nodes, links, labels, className = "", navigation } }) => {
            const isNavRight = navigation == "right",
                tooltipNav = isNavRight ? "left" : "top";
            return (
                <div onpointerdown={drag.ondown} class={`GraphBoard ${className}`.trim()}>
                    {/* Canvas */}
                    <div
                        data-graph-canvas
                        data-graph-direction={board.direction}
                        oncreate={({ dom }) => (canvas = dom as HTMLDivElement)}
                    >
                        {/** Nodes */}
                        <ul data-graph-nodes>
                            {nodes?.map(({ id, isBase, element }) => (
                                <li
                                    key={id}
                                    oncreate={({ dom }) => {
                                        elements.nodes.set(id, dom as HTMLElement);
                                        isBase && (base = id);
                                    }}
                                    onremove={() => {
                                        elements.nodes.delete(id);
                                        nodePositions.delete(id);
                                        graph.removeNode(id);
                                        base == id && (base = null);
                                    }}
                                >
                                    {element}
                                </li>
                            ))}
                        </ul>
                        {/** Edge Links */}
                        {!!links?.length && (
                            <svg data-graph-links style={`--stroke:url(#${graphID});`}>
                                <defs>
                                    <linearGradient id={graphID} x1="0%" y1="0%" x2="100%" y2="0%">
                                        <stop offset="0%" data-stop-begin />
                                        <stop offset="100%" data-stop-end />
                                    </linearGradient>
                                </defs>
                                {links?.map(({ id, className }) => (
                                    <path
                                        key={id}
                                        class={className}
                                        oncreate={({ dom }) => elements.links.set(id, dom as SVGPathElement)}
                                        onremove={() => elements.links.delete(id)}
                                    />
                                ))}
                            </svg>
                        )}
                        {/** Edge Labels */}
                        {!!labels?.length && (
                            <ul data-graph-labels>
                                {labels.map(({ link, element, className }) => (
                                    <li
                                        class={className}
                                        key={link}
                                        oncreate={({ dom }) => elements.labels.set(link, dom as HTMLElement)}
                                        onremove={() => elements.labels.delete(link)}
                                    >
                                        {element}
                                    </li>
                                ))}
                            </ul>
                        )}
                    </div>
                    {/* Navigation */}
                    <div data-graph-nav data-nav-position={navigation}>
                        {/** Scale */}
                        {scale != 1 && <small>{Math.floor(scale * 100)}%</small>}
                        <div class="vp:join">
                            {navigationTools.map(({ icon, title, action }) =>
                                m(FloatingPopper, {
                                    options: { mode: "tooltip", placement: tooltipNav },
                                    anchor: (
                                        <button
                                            class="vp:btn vp:join-item vp:btn-square vp:btn-sm"
                                            onclick={(event: Event) => (((event as any).redraw = false), action())}
                                        >
                                            <i class={icon} />
                                        </button>
                                    ),
                                    content: <p>{title}</p>,
                                }),
                            )}
                        </div>
                    </div>
                </div>
            );
        },
    };
};
