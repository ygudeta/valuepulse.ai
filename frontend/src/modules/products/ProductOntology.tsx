import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityPick } from "@elements/EntityPick";
import { GraphOptions } from "@elements/GraphOptions";
import { DialogControls } from "@elements/DialogControls";
import { FloatingPopper } from "@elements/FloatingPopper";
import { OntologyData } from "@modules/products/OntologyData";
import { OntologyEngineChip, ontologyEngine } from "@modules/products/OntologyEngine";
import { OntologyActionsButton, OntologyActionsPanel, actionsOf } from "@modules/products/OntologyActions";
import { branchScope } from "@modules/products/OntologyBranch";
import { OntologyAutomationsButton, OntologyAutomationsPanel } from "@modules/products/OntologyAutomations";
import { AppsButton } from "@modules/products/AppBuilder";
import { OntologyGraph } from "@modules/products/OntologyGraph";
import { ProductProfile } from "@modules/products/ProductProfile";
import { GraphBoard } from "@elements/lazyViews";
import type { GraphTools } from "@elements/GraphBoard";
import {
    OntologyEntityEditor,
    OntologyReviewBar,
    OntologyReviewChip,
    type OntologyReviewContext,
} from "@modules/products/OntologyReview";
import { OntologyExportButton, OntologyRules, OntologyRulesButton } from "@modules/products/OntologyRules";
import { OntologyImportButton } from "@modules/products/OntologyImport";

type TypeMode = "simple" | "details";
type TypePreviewTab = "entity" | "data" | "graph";

type TypeLink = {
    id: string;
    edge: VPTypeProducts.OntologyEdge;
    entity: VPTypeProducts.OntologyEntityNode;
};

const buildEntityLinks = (
    nodeKey: string,
    edges: VPTypeProducts.OntologyEntitiesGraph["edges"],
    entitiesMap: Map<string, VPTypeProducts.OntologyEntityNode>,
) => {
    const map = new Map<string, TypeLink>();
    for (const edge of edges) {
        const { source, target } = edge;
        if (source != nodeKey && target != nodeKey) continue;
        const neighborKey = source == nodeKey ? target : source,
            entity = entitiesMap.get(neighborKey);
        entity && map.set(neighborKey, { id: `${source}${$V.separator}${target}`, edge, entity });
    }
    return Array.from(map.values());
};

/** GOVERNS edges: policy entity → rule subject, one per pair, naming the rules that read the policy. */
const ruleEdges = (ontology: VPTypeProducts.OntologyEntitiesGraph): Array<VPTypeProducts.OntologyEdge> => {
    const byPair = new Map<string, { source: string; target: string; names: Array<string> }>();
    for (const r of ontology.rules ?? []) {
        const from = (r.params as any)?.limitFrom?.entity as string | undefined;
        if (!r.enabled || !from || from == r.appliesTo) continue;
        if (!ontology.entities.some((e) => e.key == from) || !ontology.entities.some((e) => e.key == r.appliesTo))
            continue;
        const k = `${from}|${r.appliesTo}`;
        const x = byPair.get(k) ?? { source: from, target: r.appliesTo, names: [] };
        x.names.push(r.name);
        byPair.set(k, x);
    }
    return [...byPair.values()].map((x) => ({
        source: x.source,
        target: x.target,
        label: `GOVERNS (${x.names.length} rule${x.names.length == 1 ? "" : "s"})`,
        description: x.names.join(" · "),
        _rule: true,
    })) as Array<VPTypeProducts.OntologyEdge>;
};

export const SkeletonOntology: m.Component<{ mini?: boolean }> = {
    view: ({ attrs: { mini } }) => {
        const edges = [
            `2${$V.separator}1`,
            `3${$V.separator}1`,
            `1${$V.separator}4`,
            `1${$V.separator}5`,
            `2${$V.separator}6`,
            `3${$V.separator}7`,
            `3${$V.separator}6`,
        ];
        return m(GraphBoard, {
            gaps: { x: 5, y: 3 },
            curvature: 0.5,
            edges: edges,
            links: edges.map((id) => ({ id })),
            nodes: Array(7)
                .fill(1)
                .map((item, index) => {
                    const id = item + index;
                    return {
                        id: id.toString(),
                        element: (
                            <div data-node-base={id == 1}>
                                <p>
                                    <span class="vp:skeleton" data-skeleton>
                                        <button disabled data-anchor-tail={id}></button>
                                        <button disabled data-anchor-head={id}></button>
                                        <i class={$A.icons.ui.bubble} />
                                    </span>
                                    {mini ? null : <b class="vp:h-4 vp:w-14 vp:skeleton"></b>}
                                </p>
                            </div>
                        ),
                    };
                }),
        });
    },
};

interface ProductOntology extends VPTypeApp.DialogAttributes {
    product: VPTypeProducts.ThreeSixtyLight;
    state?: VPTypeApp.ArchetypeState<VPTypeProducts.OntologyEntitiesGraph>;
    mini?: boolean;
    free?: boolean;
    /**
     * Read-only embed (e.g. a dashboard's "business model"): no review/certify/edit controls, the whole graph is
     * fitted when drawn, and the entity panel opens only when an entity is clicked.
     */
    readonly?: boolean;
    isDialog?: boolean;
    navigation?: GraphBoard["navigation"];
    resize?: GraphBoard["resize"];
    onMount?: (setMode: (mode: TypeMode) => void) => void;
    /** Entities in focus (a dashboard's "read by this dashboard"); the others draw faded */
    focus?: Array<string>;
    /** With focus: entities connected to it (faded, dashed ring); every other entity draws faint */
    context?: Array<string>;
    /** Open this panel once the ontology has loaded (links in action and automation emails) */
    openPanel?: "actions" | "automations";
    /** An answer from a PulseIQ chat ("Open in ontology"): its entity opens on the Graph tab with the same traced graph */
    investigation?: VPTypeProducts.InvestigationResult;
}

export const ProductOntology: m.ClosureComponent<ProductOntology> = ({ attrs }) => {
    /** The Graph tab's data, read by the engine chosen in the header (the source by default) */
    const graphState = (node: VPTypeProducts.OntologyEntityNode) =>
        $U.http.document<VPTypeProducts.OntologyItemsGraph>({
            path: $V.api.endpoints.products.ontologyGraph,
            params: {
                id: product.id,
                key: node.key,
                limitroot: $V.sizes.graph.limits.root,
                limitbranch: $V.sizes.graph.limits.branch,
                // Answers come only from questions (investigations); the graph itself
                // never writes an unrequested summary into the chat.
                summary: "none",
                ...ontologyEngine.params(product.id),
            },
        });
    /** Another engine picked: every entity's Data and Graph tabs read again through it */
    const engineChanged = () => {
        (ontologyState.data?.entities ?? []).forEach((node: any) => {
            if (!node._view) return;
            node._view.data = { trail: [{ entity: node }], states: new Map() };
            node._view.graph.state = graphState(node);
        });
    };
    let tools: GraphTools,
        mode = "simple" as TypeMode,
        product = attrs.product,
        nodePreview = null as null | VPTypeProducts.OntologyEntityNode,
        pendingDraw = false,
        typesList = [] as Array<{
            id: string;
            color?: string;
            selected?: boolean;
            nodes: Array<VPTypeProducts.OntologyEntityNode>;
        }>,
        linksList = [] as Array<{ id: string; count: number; selected?: boolean; nodes: Set<string> }>,
        nodesList = [] as Array<{
            id: string;
            active?: boolean;
            selected?: boolean;
            node: VPTypeProducts.OntologyEntityNode;
        }>,
        graphEdges = [] as string[],
        graphLinks = [] as NonNullable<GraphBoard["links"]>,
        graphLabels = [] as NonNullable<GraphBoard["labels"]>,
        firstNodeID = undefined as string | undefined,
        selectedAllTypes = true,
        selectedAllLinks = true,
        selectedPartialTypes = false,
        selectedPartialLinks = false;
    const { state, onMount, isDialog = true } = attrs,
        counts = { entities: 0, edges: 0, attributes: 0 },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        board = {
            direction: "LR" as "TB" | "LR",
            curvature: 0.5,
            gaps: { x: 5, y: 3 },
        },
        types = new Map() as Map<
            string,
            { id: string; color?: string; selected?: boolean; nodes: Array<VPTypeProducts.OntologyEntityNode> }
        >,
        nodes = new Map() as Map<
            string,
            { id: string; active?: boolean; selected?: boolean; node: VPTypeProducts.OntologyEntityNode }
        >,
        edges = new Map() as Map<string, { id: string; active?: boolean; edge: VPTypeProducts.OntologyEdge }>,
        links = new Map() as Map<string, { id: string; count: number; selected?: boolean; nodes: Set<string> }>, //Unique edge labels (not graph links)
        refreshGraph = () => {
            graphEdges = [];
            graphLinks = [];
            graphLabels = [];
            for (const {
                id,
                active,
                edge: { source, target, label },
            } of edges.values()) {
                if (!(links.get(label)?.selected && nodes.get(source)?.selected && nodes.get(target)?.selected))
                    continue;
                // with a focus (a dashboard's model): links to the rest of the model fade with it
                const far = (key: string) => {
                        if (!attrs.focus) return false;
                        const name = String(nodes.get(key)?.node.name ?? "").toLowerCase();
                        return (
                            !attrs.focus.some((n) => n.toLowerCase() == name) &&
                            !(attrs.context ?? []).some((n) => n.toLowerCase() == name)
                        );
                    },
                    className = !active ? "vp:opacity-10" : far(source) || far(target) ? "vp:opacity-15" : undefined;
                graphEdges.push(id);
                graphLinks.push({ id, className });
                graphLabels.push({ link: id, className, element: <small>{label}</small> });
            }
        },
        refreshSelection = () => {
            const linkNodes = new Set<string>();
            for (const link of links.values()) link.selected && link.nodes.forEach((id) => linkNodes.add(id));
            for (const node of nodes.values())
                node.selected = !!(types.get(node.node.type)?.selected && linkNodes.has(node.id));
            typesList = Array.from(types.values());
            linksList = Array.from(links.values());
            selectedAllTypes = typesList.every(({ selected }) => selected);
            selectedAllLinks = linksList.every(({ selected }) => selected);
            selectedPartialTypes = !selectedAllTypes && typesList.some(({ selected }) => selected);
            selectedPartialLinks = !selectedAllLinks && linksList.some(({ selected }) => selected);
            nodesList = Array.from(nodes.values()).filter(({ selected }) => selected);
            firstNodeID = nodesList.find(({ id }) => id == nodePreview?.key)?.id ?? nodesList[0]?.id;
            refreshGraph();
        },
        touchFilter = (mutate?: () => void) => {
            mutate?.();
            refreshSelection();
            pendingDraw = true;
        },
        search = {
            text: "",
            nodes: () => {
                const token = search.text.trim().toLocaleLowerCase();
                for (const item of nodes.values()) {
                    const { name, type } = item.node;
                    item.active = token
                        ? name.toLocaleLowerCase().includes(token) || type.toLocaleLowerCase().includes(token)
                        : true;
                }
                for (const item of edges.values()) item.active = !token;
                refreshGraph();
            },
        },
        ontologyState =
            state ||
            $U.http.document<VPTypeProducts.OntologyEntitiesGraph>({
                status: attrs._status,
                path: $V.api.endpoints.products.ontology,
                params: { id: product.id },
            }),
        setOntology = (ontology: VPTypeProducts.OntologyEntitiesGraph) => {
            // Decision rules that read a policy value (Labor Policy · Min Rest Hours) are drawn as GOVERNS edges from the
            // policy to the entity the rules apply to. Drawing only: they are not relationships and are never saved.
            ontology = { ...ontology, edges: [...ontology.edges, ...ruleEdges(ontology)] };
            /** Clear (initialize) */
            types.clear();
            nodes.clear();
            edges.clear();
            links.clear();
            search.text = "";
            counts.entities = counts.edges = counts.attributes = 0;
            /** Set (fresh data) */
            const entitiesMap = new Map(ontology.entities.map((entity) => [entity.key, entity]));
            nodePreview = attrs.readonly ? null : ontology.entities[0];
            ontology.entities.forEach((node) => {
                const { key: id, type, color } = node;
                counts.entities += 1;
                counts.attributes += node.attributes.length || 0;
                nodes.set(id, { id, node, active: true, selected: true });
                /** Enumerate types and attach nodes */
                types.has(type)
                    ? types.get(type)?.nodes.push(node)
                    : types.set(type, { id: type, color, selected: true, nodes: [node] });
                const links = buildEntityLinks(id, ontology.edges, entitiesMap);
                node._search = ""; //Used in graph
                node._labels = []; //Used in graph
                node._links = links;
                node._entities = [node, ...links.map(({ entity }) => entity)]; //Used in graph
                node._view = {
                    tab: "entity" as TypePreviewTab,
                    data: { trail: [{ entity: node }], states: new Map() },
                    graph: {
                        entity: node,
                        summary: { list: [], opened: false }, //list=[{time, query, result}]
                        state: graphState(node),
                    },
                };
            });
            showInvestigation(ontology.entities);
            const connectedNodes = new Set<string>();
            ontology.edges.forEach((edge) => {
                const { label, source, target } = edge,
                    link = links.get(label),
                    id = `${source}${$V.separator}${target}`;
                if (!(edge as any)._rule) counts.edges += 1; // drawn GOVERNS edges are not relationships
                connectedNodes.add(source);
                connectedNodes.add(target);
                edges.set(id, { id, active: true, edge });
                if (link) {
                    link.count += 1;
                    link.nodes.add(source);
                    link.nodes.add(target);
                } else {
                    links.set(label, {
                        id: label,
                        selected: true,
                        count: 1,
                        nodes: new Set([source, target]),
                    });
                }
            });
            const unrelatedNodes = ontology.entities.filter(({ key }) => !connectedNodes.has(key));
            if (unrelatedNodes.length) {
                links.set($L.l745, {
                    id: $L.l745,
                    selected: true,
                    count: unrelatedNodes.length,
                    nodes: new Set(unrelatedNodes.map(({ key }) => key)),
                });
            }
            refreshSelection();
            pendingDraw = true;
        },
        getOntology = () =>
            !isDialog && ontologyState.data ? setOntology(ontologyState.data) : ontologyState.get().then(setOntology).catch(() => undefined), // 404 while drafting: shown by the caller
        /** Human review: edit / mark reviewed / certify (see OntologyReview). */
        review: OntologyReviewContext = {
            get data() {
                return ontologyState.data;
            },
            productId: () => product.id,
            assets: () =>
                (product as any)?.kit == "asset"
                    ? [product as unknown as VPTypeProducts.AssetLight]
                    : (product?.assets ?? []),
            canEdit: () => $U.auth.can($A.permissions.productUpdate, $A.scopes.products, product),
            canCertify: () => $U.auth.can($A.permissions.productCertify, $A.scopes.products, product),
            editing: null,
            apply: (graph, keepKey) => {
                const current = keepKey ?? nodePreview?.key;
                ontologyState.data = graph;
                setOntology(graph);
                nodePreview = graph.entities.find((e) => e.key == current) ?? nodePreview;
                m.redraw();
            },
            reload: () => {
                review.editing = null;
                if (review.branch) return review.reloadBranch?.();
                ontologyState.get().then((graph) => review.apply(graph));
            },
            /** Branch mode: the screen shows and edits the branch's copy; questions, MCP and automations keep reading the certified one. */
            branch: null,
            enterBranch: (branch) => {
                review.editing = null;
                review.branch = branch;
                branchScope.id = branch.id;
                actionsOf(product.id, true);
                review.reloadBranch?.();
            },
            setBranch: (branch) => {
                if (review.branch?.id == branch.id) review.branch = branch;
                m.redraw();
            },
            reloadBranch: () => {
                const b = review.branch;
                if (!b) return;
                $U.http
                    .query<any>({ url: `/products/${product.id}/ontology/branches/${b.id}/graph`, background: true } as any)
                    .then((r: any) => review.apply(r?.data ?? r))
                    .catch(() => undefined);
            },
            leaveBranch: () => {
                review.editing = null;
                review.branch = null;
                branchScope.id = null;
                actionsOf(product.id, true);
                ontologyState.get().then((graph) => review.apply(graph));
            },
        },
        setMode = (newMode: TypeMode) => {
            mode = newMode;
            tools.reset();
        },
        toggleMode = () => setMode(mode == "details" ? "simple" : "details"),
        drawGraph = () => {
            pendingDraw = false;
            nodesList.length
                ? Promise.resolve(tools.draw()).then(() => void (attrs.readonly && tools.fit()))
                : tools.reset();
        },
        setPreviewTab = (tab: TypePreviewTab) => ({
            "data-tab-active": nodePreview?._view.tab == tab,
            onclick: () => nodePreview && (nodePreview._view.tab = tab),
            class: "vp:btn vp:join-item vp:btn-sm",
        });
    if (isDialog) {
        dialog._screen.size = "mega";
        dialog._screen.max = true;
        dialog._screen.controls = true;
        dialog._screen.className = "ProductOntology";
    }
    /** "Open in ontology" from a chat answer: select the entity the answer ends on (the one it counts), open its Graph
     *  tab and put the answer in that tab's chat, drawn as the same evidence graph. Once: a reload keeps what the user did. */
    let investigationShown = false;
    function showInvestigation(entities: Array<VPTypeProducts.OntologyEntityNode>) {
        const res = attrs.investigation;
        if (investigationShown || !res || attrs.readonly) return;
        investigationShown = true;
        const keys = [...res.steps].reverse().map((s) => s.entity),
            target = keys.map((k) => entities.find((e) => e.key == k)).find(Boolean);
        if (!target) return;
        nodePreview = target;
        target._view.tab = "graph";
        const summary = target._view.graph.summary;
        summary.list.unshift({
            time: new Date(),
            query: res.question,
            result: res.summary || res.headline || "",
            investigation: res,
        });
        summary.opened = true;
        summary.show = true;
    }
    getOntology();
    /** A link from an email (?actions= / ?automations=) opens its panel once, when the ontology is there */
    let panelOpened = false;
    const openRequestedPanel = (noOntology: boolean) => {
        if (panelOpened || !attrs.openPanel || noOntology || !product?.id || !ontologyState.data) return null;
        panelOpened = true;
        const entities = (ontologyState.data?.entities ?? []) as any;
        setTimeout(() =>
            attrs.openPanel == "automations"
                ? $U.dialog.open(OntologyAutomationsPanel, {
                      productId: product.id,
                      entities,
                      canEdit: !attrs.readonly && review.canEdit(),
                  })
                : $U.dialog.open(OntologyActionsPanel, { productId: product.id, entities }),
        );
        return null;
    };

    return {
        oncreate: () => onMount?.(setMode),
        onremove: () => void (branchScope.id = null), // leaving the screen leaves branch mode
        onupdate: () => pendingDraw && tools && drawGraph(),
        view: ({ attrs: { mini, free, resize, navigation, focus, context } }) => {
            const inFocus = focus && new Set(focus.map((n) => n.toLowerCase())),
                inContext = context && new Set(context.map((n) => n.toLowerCase())),
                // focus: solid; connected context: faded, dashed; the rest of the model: faint (same layout, though)
                emphasis = (name: string) =>
                    !inFocus || inFocus.has(name.toLowerCase())
                        ? undefined
                        : !inContext || inContext.has(name.toLowerCase())
                          ? "true"
                          : "far";
            const isDetails = mode == "details",
                noOntology = !ontologyState.data,
                nodePreviewTab = nodePreview?._view.tab as TypePreviewTab;
            return (
                <article
                    class={isDialog ? "vp:z-1" : "ProductOntology"}
                    data-ontology-free={free}
                    data-ontology-mini={mini}
                >
                    {/** Small preview (product details): the ontology's actions, without the full header */}
                    {mini && !attrs.readonly && (
                        <div data-mini-tools>
                            {review.canEdit() &&
                                m(OntologyImportButton, { ctx: review, onApplied: () => review.reload() })}
                            {!noOntology && m(OntologyExportButton, { ctx: review, productName: product?.name })}
                            {!noOntology && m(OntologyRulesButton, { ctx: review })}
                        </div>
                    )}
                    {mini || (
                        <header class="vp:items-center">
                            {/** Title */}
                            <h3 class="vp:text-xl">
                                <span class="vp:sh-text-gradient-linear">{$L.l555}</span>
                            </h3>
                            <i class={`${$A.icons.ui.arrowRight} vp:opacity-30`} />
                            {/** Product */}
                            {m(ProductProfile, {
                                entity: product,
                                profile: { mini: true, tooltip: "top" },
                            })}
                            <small class="vp:mx-auto vp:[&_span]:opacity-50">
                                <b>{counts.entities}</b>
                                <span> {$L.l553}, </span>
                                <b>{counts.edges}</b>
                                <span> {$L.l444}, </span>
                                <b>{counts.attributes}</b>
                                <span> {$L.l683}</span>
                            </small>
                            {/** Review & certification */}
                            {!noOntology && !attrs.readonly && m(OntologyReviewBar, { ctx: review })}
                            {/** Decision rules */}
                            {!noOntology && !attrs.readonly && m(OntologyRulesButton, { ctx: review })}
                            {/** Governed changes to the data: requests to decide on, action types */}
                            {!noOntology &&
                                product?.id &&
                                m(OntologyActionsButton, {
                                    productId: product.id,
                                    entities: (ontologyState.data?.entities ?? []) as any,
                                })}
                            {/** Monitors on the data: alert people, propose actions */}
                            {!noOntology &&
                                product?.id &&
                                m(OntologyAutomationsButton, {
                                    productId: product.id,
                                    entities: (ontologyState.data?.entities ?? []) as any,
                                    canEdit: !attrs.readonly && review.canEdit(),
                                })}
                            {/** Operational screens on this product's objects, built without code */}
                            {!noOntology &&
                                product?.id &&
                                m(AppsButton, { productId: product.id, canEdit: !attrs.readonly && review.canEdit() })}
                            {openRequestedPanel(noOntology)}
                            {/** Where the data is read: the source (default) or an engine on its Iceberg tables */}
                            {!noOntology &&
                                product?.id &&
                                m(OntologyEngineChip, { productId: product.id, onChange: engineChanged })}
                            {/** Import (build from a file) & Export */}
                            {!attrs.readonly &&
                                review.canEdit() &&
                                !review.branch &&
                                m(OntologyImportButton, { ctx: review, onApplied: () => review.reload() })}
                            {!noOntology && m(OntologyExportButton, { ctx: review, productName: product?.name })}
                            {/** View Mode, Filter & Choose Product */}
                            <fieldset disabled={noOntology} class="vp:join">
                                {/** View Mode */}
                                {m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button
                                            disabled={!nodesList.length}
                                            class="vp:join-item vp:btn vp:btn-square vp:btn-sm"
                                            onclick={toggleMode}
                                        >
                                            <i class={isDetails ? $A.icons.ui.bubble : $A.icons.ui.squares} />
                                        </button>
                                    ),
                                    content: isDetails ? $L.l372 : $L.l041,
                                })}
                                {/** Choose product */}
                                {free ||
                                    !$U.auth.can($A.permissions.productsList, $A.scopes.products) ||
                                    m(EntityPick, {
                                        path: $V.api.endpoints.products.collection,
                                        params: { kit: "360" },
                                        from: "product",
                                        anchor: m(FloatingPopper, {
                                            options: { mode: "tooltip" },
                                            anchor: (
                                                <button class="vp:join-item vp:btn vp:btn-square vp:btn-sm">
                                                    <i class={$A.icons.repository[360]} />
                                                </button>
                                            ),
                                            content: $L.l684,
                                        }),
                                        disable: (item) => item.id == product.id,
                                        profiles: {
                                            floating: {
                                                onclick: (item, close) => {
                                                    product = item;
                                                    nodePreview = null;
                                                    ontologyState.data = undefined;
                                                    ontologyState.params.id = item.id;
                                                    getOntology();
                                                    close?.();
                                                },
                                            },
                                        },
                                    })}
                                {/** Filter */}
                                {m(FloatingPopper, {
                                    options: { placement: "bottom-end" },
                                    anchor: (
                                        <button class="vp:join-item vp:btn vp:btn-square vp:btn-sm">
                                            <i class={$A.icons.ui.filter} />
                                        </button>
                                    ),
                                    items: [
                                        {
                                            id: "tooltip",
                                            mode: "tooltip",
                                            content: $L.l113,
                                        },
                                        {
                                            id: "dropdown",
                                            placement: "bottom-end",
                                            //opened: true,
                                            content: (
                                                <ul
                                                    class="vp:sh-menu vp:text-smx"
                                                    data-menu-compact
                                                    data-ontology-filter
                                                >
                                                    <li>
                                                        <button
                                                            onclick={() =>
                                                                touchFilter(() =>
                                                                    types.forEach(
                                                                        (type) => (type.selected = !selectedAllTypes),
                                                                    ),
                                                                )
                                                            }
                                                        >
                                                            <input
                                                                type="checkbox"
                                                                class="vp:checkbox vp:checkbox-sm"
                                                                indeterminate={selectedPartialTypes}
                                                                checked={selectedAllTypes}
                                                            />
                                                            <b class="vp:opacity-70">{$L.l708}</b>
                                                        </button>
                                                    </li>
                                                    {typesList.map((type) => {
                                                        const { id, color, selected } = type;
                                                        return (
                                                            <li style={`--color:${color}`}>
                                                                <button
                                                                    onclick={() =>
                                                                        touchFilter(() => (type.selected = !selected))
                                                                    }
                                                                >
                                                                    <input
                                                                        type="checkbox"
                                                                        class={`vp:checkbox vp:checkbox-sm`}
                                                                        checked={selected}
                                                                    />
                                                                    <span>{id}</span>
                                                                    <b>{type.nodes.length}</b>
                                                                </button>
                                                            </li>
                                                        );
                                                    })}
                                                    <li></li>
                                                    <li>
                                                        <button
                                                            onclick={() =>
                                                                touchFilter(() =>
                                                                    links.forEach(
                                                                        (link) => (link.selected = !selectedAllLinks),
                                                                    ),
                                                                )
                                                            }
                                                        >
                                                            <input
                                                                type="checkbox"
                                                                class="vp:checkbox vp:checkbox-sm"
                                                                indeterminate={selectedPartialLinks}
                                                                checked={selectedAllLinks}
                                                            />
                                                            <b class="vp:opacity-70">{$L.l722}</b>
                                                        </button>
                                                    </li>
                                                    {linksList.map((link) => {
                                                        const { id, count, selected } = link;
                                                        return (
                                                            <li>
                                                                <button
                                                                    onclick={() =>
                                                                        touchFilter(() => (link.selected = !selected))
                                                                    }
                                                                >
                                                                    <input
                                                                        type="checkbox"
                                                                        class={`vp:checkbox vp:checkbox-sm`}
                                                                        checked={selected}
                                                                    />
                                                                    <span>{id}</span>
                                                                    <b>{count}</b>
                                                                </button>
                                                            </li>
                                                        );
                                                    })}
                                                </ul>
                                            ),
                                        },
                                    ],
                                })}
                            </fieldset>
                            {/** Search */}
                            <fieldset disabled={noOntology} class="vp:join">
                                <label class="ListSearch vp:join-item vp:input vp:w-36 vp:input-sm">
                                    <i class={$A.icons.ui.searchLens} />
                                    <input
                                        type="text"
                                        value={search.text}
                                        placeholder={$L.l097}
                                        oninput={(event: Event) => {
                                            search.text = (event.target as HTMLInputElement).value;
                                            search.nodes();
                                        }}
                                    />
                                    {search.text ? (
                                        m(FloatingPopper, {
                                            options: { mode: "tooltip" },
                                            anchor: (
                                                <button
                                                    class={$A.icons.ui.cancelX}
                                                    onclick={() => {
                                                        search.text = "";
                                                        search.nodes();
                                                    }}
                                                />
                                            ),
                                            content: $L.l098,
                                        })
                                    ) : (
                                        <i class={`${$A.icons.ui.circle} vp:opacity-0`} />
                                    )}
                                </label>
                            </fieldset>
                            {/* Options & Export */}
                            {m(GraphOptions, {
                                tools,
                                board,
                                disabled: noOntology,
                                firstNodeID,
                                title: `ontology_${product?.name || ""}`,
                            })}
                            {/** Dialog controls */}
                            {isDialog && m(DialogControls, { dialog: attrs, join: true })}
                        </header>
                    )}
                    <section class="vp:flex" data-mode-details={isDetails}>
                        {/** Entity editor (edit / add) */}
                        {review.editing && !mini && review.data ? (
                            <div data-entity-preview="entity" key={`editor-${review.editing.key ?? "new"}`}>
                                <div data-preview-header>
                                    <i class={$A.icons.ui.edit} />
                                    <b>
                                        {review.editing.key
                                            ? review.data.entities.find((e) => e.key == review.editing?.key)?.name
                                            : $L.l818}
                                        <small>{$L.l803}</small>
                                    </b>
                                </div>
                                <div data-preview-body>{m(OntologyEntityEditor, { ctx: review })}</div>
                            </div>
                        ) : /** Entity (node) Preview */
                        nodePreview && !mini ? (
                            <div data-entity-preview={nodePreview._view.tab} key={nodePreview.key}>
                                <div data-preview-header style={`color:${nodePreview.color};`}>
                                    <i class={nodePreview.symbol || $A.icons.fallback} />
                                    <b>
                                        {nodePreview.name}
                                        <small>{nodePreview.type}</small>
                                    </b>
                                    {m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: (
                                            <button
                                                class="vp:btn vp:btn-square vp:btn-xs"
                                                onclick={() => (nodePreview = null)}
                                            >
                                                <i class={$A.icons.ui.eyeOff} />
                                            </button>
                                        ),
                                        content: $L.l325,
                                    })}
                                    <div data-preview-tab class="vp:join">
                                        <button {...setPreviewTab("entity")}>
                                            <i class={$A.icons.repository.schema} />
                                            {$L.l165}
                                        </button>
                                        <button {...setPreviewTab("data")}>
                                            <i class={$A.icons.dashboards.table} />
                                            {$L.l721}
                                        </button>
                                        <button {...setPreviewTab("graph")}>
                                            <i class={$A.icons.dashboards.graph} />
                                            {$L.l293}
                                        </button>
                                    </div>
                                </div>
                                {/* Entity Info */}
                                {nodePreviewTab == "entity" && (
                                    <div data-preview-body>
                                        {attrs.readonly || m(OntologyReviewChip, { ctx: review, entity: nodePreview })}
                                        <span>{nodePreview.description}</span>
                                        {nodePreview.table && (
                                            <span data-entity-source title={$L.l3811}>
                                                <i class="vp:i-[hugeicons--database-01]" />
                                                <code>{nodePreview.table}</code>
                                            </span>
                                        )}
                                        {/** Attributes */}
                                        <strong>
                                            {$L.l683}
                                            <small>{nodePreview.attributes?.length || 0}</small>
                                        </strong>
                                        {!!nodePreview.attributes?.length && (
                                            <ol>
                                                {nodePreview.attributes.map((attribute) => (
                                                    <li data-ungrounded={attribute.grounded === false ? "" : undefined}>
                                                        <i class={$A.safe.icon("columns", attribute.type)} />
                                                        <div>
                                                            <b>
                                                                {attribute.name}
                                                                {attribute.grounded === false &&
                                                                    m(FloatingPopper, {
                                                                        options: { mode: "tooltip" },
                                                                        anchor: (
                                                                            <i
                                                                                class="vp:i-[hugeicons--alert-02] vp:text-warning"
                                                                                aria-label={$L.l831}
                                                                            />
                                                                        ),
                                                                        content: (
                                                                            <div class="vp:max-w-64">{$L.l831}</div>
                                                                        ),
                                                                    })}
                                                            </b>
                                                            {attribute.column && (
                                                                <code
                                                                    title={
                                                                        nodePreview?.table
                                                                            ? `${nodePreview.table}.${attribute.column}`
                                                                            : undefined
                                                                    }
                                                                >
                                                                    {nodePreview?.table
                                                                        ? `${nodePreview.table.split(".").pop()}.${attribute.column}`
                                                                        : attribute.column}
                                                                </code>
                                                            )}
                                                            <small>{attribute.description}</small>
                                                        </div>
                                                        {!attrs.readonly &&
                                                            review.canEdit() &&
                                                            [
                                                                "number",
                                                                "integer",
                                                                "decimal",
                                                                "float",
                                                                "double",
                                                            ].includes((attribute.type ?? "").toLowerCase()) &&
                                                            !/(^|[\s_])id$/i.test(attribute.name) &&
                                                            !/penalty|cost|price|wage|fee|amount|rate per/i.test(
                                                                attribute.name,
                                                            ) &&
                                                            // a limit: a policy-type entity's value, or a name that reads as one (min/max/limit/cap)
                                                            (/polic|rule|setting|guideline|limit/i.test(
                                                                nodePreview?.name ?? "",
                                                            ) ||
                                                                /\b(min|max|minimum|maximum|limit|cap)\b/i.test(
                                                                    attribute.name,
                                                                )) && (
                                                                <button
                                                                    type="button"
                                                                    class="vp:btn vp:btn-ghost vp:btn-xs"
                                                                    data-make-rule
                                                                    title={$L.l4002}
                                                                    onclick={() =>
                                                                        $U.dialog.open(OntologyRules, {
                                                                            ctx: review,
                                                                            seed: {
                                                                                entity: nodePreview!.key,
                                                                                attribute: attribute.name,
                                                                            },
                                                                        })
                                                                    }
                                                                >
                                                                    <i class="vp:i-[hugeicons--shield-key]" />
                                                                    {$L.l4001}
                                                                </button>
                                                            )}
                                                    </li>
                                                ))}
                                            </ol>
                                        )}
                                        {/** Links */}
                                        <strong>
                                            {$L.l444}
                                            <small>{nodePreview?._links?.length || 0}</small>
                                        </strong>
                                        <ol>
                                            {nodePreview?._links?.map(({ edge, entity }: TypeLink) => (
                                                <li>
                                                    <i
                                                        style={`color:${entity?.color};`}
                                                        class={`vp:text-base ${entity?.symbol || $A.icons.fallback}`}
                                                    />
                                                    <div>
                                                        <b>{entity?.name}</b>
                                                        <small>{edge.label}</small>
                                                    </div>
                                                </li>
                                            ))}
                                        </ol>
                                    </div>
                                )}
                                {/* Entity Data */}
                                {nodePreviewTab == "data" && [
                                    m(OntologyData, {
                                        key: `${nodePreview.key}:${ontologyEngine.get(product.id)}`,
                                        product,
                                        data: nodePreview._view.data,
                                    }),
                                ]}
                                {/* Entity Graph */}
                                {nodePreviewTab == "graph" && [
                                    m(OntologyGraph, {
                                        key: `${nodePreview.key}:${ontologyEngine.get(product.id)}`,
                                        graph: nodePreview._view.graph,
                                    }),
                                ]}
                            </div>
                        ) : (
                            <div class="vp:hidden" key="empty"></div>
                        )}
                        {/** Graph Board */}
                        {noOntology
                            ? m(SkeletonOntology, { key: "skeleton" })
                            : m(GraphBoard, {
                                  key: "graph",
                                  resize,
                                  navigation,
                                  gaps: mini ? { x: 3, y: 1 } : board.gaps,
                                  // a preview, or a read-only embed (a dashboard's business model): the whole graph shows
                                  fitScale: mini || !!attrs.readonly,
                                  direction: board.direction,
                                  curvature: mini ? 0.5 : board.curvature,
                                  getBase: () => nodePreview?.key,
                                  onMount: (_tools) => {
                                      tools = _tools;
                                      pendingDraw && drawGraph();
                                  },
                                  nodes: nodesList.map((item) => {
                                      const entity = item.node,
                                          { key: id, name, symbol, color, type, description, attributes } = entity,
                                          anchors = (
                                              <>
                                                  <button data-anchor-tail={id}></button>
                                                  <button data-anchor-head={id}></button>
                                              </>
                                          );
                                      return {
                                          id,
                                          element: (
                                              <div
                                                  data-node-selected={nodePreview?.key == id}
                                                  data-node-related={emphasis(String(name))}
                                                  style={`--color:${color || "oklch(from var(--color-base-content) l c h / 0.5)"};`}
                                                  onclick={() => {
                                                      nodePreview = entity;
                                                      firstNodeID = entity.key;
                                                  }}
                                                  class={item.active ? undefined : "vp:opacity-5"}
                                                  onmouseenter={() => {
                                                      nodes.forEach((item) => (item.active = false));
                                                      edges.forEach((item) => (item.active = false));
                                                      item.active = true;
                                                      (entity._links as Array<TypeLink>).forEach(
                                                          ({ id, entity: node }) => {
                                                              edges.get(id) && (edges.get(id)!.active = true);
                                                              nodes.get(node.key) &&
                                                                  (nodes.get(node.key)!.active = true);
                                                          },
                                                      );
                                                      refreshGraph();
                                                  }}
                                                  onmouseleave={search.nodes}
                                              >
                                                  {isDetails && anchors}
                                                  {/** Name, icon & details tooltip */}
                                                  {m(FloatingPopper, {
                                                      options: { mode: "tooltip" },
                                                      anchor: (
                                                          <p>
                                                              <span>
                                                                  {isDetails || anchors}
                                                                  <i class={symbol || $A.icons.fallback} />
                                                              </span>
                                                              <b>
                                                                  {name}
                                                                  {isDetails && <em>{type}</em>}
                                                              </b>
                                                          </p>
                                                      ),
                                                      content: (
                                                          <div class="vp:p-3!">
                                                              <b>
                                                                  {name}
                                                                  <small>{type}</small>
                                                              </b>
                                                              <small>{description}</small>
                                                              {!!attributes?.length && (
                                                                  <ol class="vp:text-xs">
                                                                      {attributes.map((attribute) => (
                                                                          <li class="vp:flex vp:items-center vp:gap-2">
                                                                              <i
                                                                                  class={$A.safe.icon(
                                                                                      "columns",
                                                                                      attribute.type,
                                                                                  )}
                                                                              />
                                                                              {attribute.name}
                                                                          </li>
                                                                      ))}
                                                                  </ol>
                                                              )}
                                                          </div>
                                                      ),
                                                  })}
                                                  {/** Details when expanded */}
                                                  {isDetails && (
                                                      <div>
                                                          <small>{description}</small>
                                                          {!!attributes.length && (
                                                              <ol>
                                                                  {attributes.map((attribute) =>
                                                                      m(FloatingPopper, {
                                                                          options: {
                                                                              mode: "tooltip",
                                                                              placement: "right",
                                                                              hideOverflow: false,
                                                                          },
                                                                          anchor: (
                                                                              <li>
                                                                                  <i
                                                                                      class={$A.safe.icon(
                                                                                          "columns",
                                                                                          attribute.type,
                                                                                      )}
                                                                                  />
                                                                                  {attribute.name}
                                                                              </li>
                                                                          ),
                                                                          content: (
                                                                              <div class="vp:p-3!">
                                                                                  <span>
                                                                                      {attribute.name} <br />
                                                                                      <b class="vp:text-xs vp:opacity-70">
                                                                                          {attribute.type}
                                                                                      </b>
                                                                                  </span>
                                                                                  <small>{attribute.description}</small>
                                                                              </div>
                                                                          ),
                                                                      }),
                                                                  )}
                                                              </ol>
                                                          )}
                                                      </div>
                                                  )}
                                              </div>
                                          ),
                                      };
                                  }),
                                  edges: graphEdges,
                                  links: graphLinks,
                                  labels: graphLabels,
                              })}
                    </section>
                </article>
            );
        },
    };
};
