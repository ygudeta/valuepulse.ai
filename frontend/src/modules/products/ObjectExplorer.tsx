import m from "mithril";
import { $U } from "@core/utilities";
import { actionsOf, type ActionType } from "@modules/products/OntologyActions";
import { ComputedProperties, WhyPanel, loadWhy, type Why } from "@modules/products/ComputedProperties";

/**
 * Object explorer: pick an object type, search, filter on properties and on linked objects, see counts and a small chart
 * per property, open an object page, save the set, share it, and request an existing ontology action on selected objects.
 * Everything the viewer sees (columns, filter list, counts, charts, object page) comes from the server, which only ever
 * offers properties this viewer may see. One page of rows at a time; keyboard and screen-reader operable.
 */
type Prop = { name: string; kind: "text" | "number" | "date" | "bool" };
type LinkInfo = { id: string; name: string; verb: string; properties: Array<Prop> };
type Meta = { id: string; name: string; properties: Array<Prop>; links: Array<LinkInfo>; computed?: Array<{ id: string; name: string; description?: string; partlyHidden: boolean }> };
type Filter = { property: string; op: string; value?: string };
type LinkFilter = { link: string; rule: "any" | "none" | "count"; cmp: string; count: number; where?: Filter };
type Query = {
    search?: string;
    filters: Array<Filter>;
    links: Array<LinkFilter>;
    computed?: Array<{ name: string; value: boolean }>;
    keys?: Array<string>;
    sort?: string;
    desc?: boolean;
    skip: number;
    limit: number;
    lenient?: boolean;
};
type Row = { id: string; name: string; values: Array<unknown> };
type Result = { total: number; columns: Array<string>; rows: Array<Row>; notice?: string | null };
type Bucket = { label: string; count: number; value?: string; from?: string; to?: string };
type Facet = { property: string; kind: "values" | "histogram"; total: number; blank: number; other: number; buckets: Array<Bucket> };
type ObjectPage = {
    id: string;
    name: string;
    entityId: string;
    entityName: string;
    properties: Array<{ name: string; value: unknown }>;
    links: Array<{ id: string; name: string; verb: string; count: number; items: Array<{ id: string; name: string }> }>;
    actions: Array<{ id: string; name: string; requiresApproval: boolean }>;
    history: Array<{ run: string; action: string; status: string; requestedBy?: string; requestedAt: string; decidedBy?: string; decidedAt?: string; via?: string }>;
};
type SetInfo = { id: number; name: string; entity: string; entityName: string; mode: string; savedAt: string; owner: string; mine: boolean; objects?: number; sharedWith?: Array<{ userId: number; name: string }> };
type Person = { id: number; name: string };

const PAGE = 25;
const RUN_MAX = 1000;
const textOps = [["contains", "contains"], ["eq", "is"], ["neq", "is not"], ["starts", "starts with"], ["empty", "is empty"], ["notempty", "is not empty"]];
const numOps = [["eq", "="], ["neq", "≠"], ["gt", ">"], ["gte", "≥"], ["lt", "<"], ["lte", "≤"], ["empty", "is empty"], ["notempty", "is not empty"]];
const boolOps = [["eq", "is"], ["empty", "is empty"], ["notempty", "is not empty"]];
const opsFor = (k: string) => (k == "text" ? textOps : k == "bool" ? boolOps : numOps);
const opWord = (op: string) => [...textOps, ...numOps].find(([o]) => o == op)?.[1] ?? op;
const base = (id: string | number) => `/products/${id}/ontology/explore`;
const unwrap = (r: any) => (r && !Array.isArray(r) && r.data !== undefined && Object.keys(r).length <= 2 ? r.data : r);
const call = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    // background: errors are shown by the explorer itself, next to what the person was doing (no extra toast)
    $U.http.query({ url, method, background: true, ...(body === undefined ? {} : { body }) } as any).then((r: any) => unwrap(r) as T);
const errorText = (e: any) => e?.response?.message || e?.message || "Something went wrong.";
const dayAfter = (s: string) => {
    const d = new Date(`${s}T00:00:00Z`);
    d.setUTCDate(d.getUTCDate() + 1);
    return d.toISOString().slice(0, 10);
};

export const ObjectExplorer: m.ClosureComponent<{ productId: string | number; entityKey?: string; onClose?: () => void }> = ({ attrs }) => {
    const pid = attrs.productId;
    let types: Array<{ id: string; shortId: string; name: string }> = [],
        entity = attrs.entityKey ?? "",
        meta: Meta | undefined,
        q: Query = { filters: [], links: [], skip: 0, limit: PAGE },
        result: Result | undefined,
        loading = true,
        error = "",
        announce = "",
        facets = new Map<string, Facet>(),
        openPanels = new Set<string>(),
        asTable = new Set<string>(),
        selected = new Set<string>(),
        allMatching = false,
        obj: ObjectPage | undefined,
        sets: Array<SetInfo> = [],
        openedSet: { id: number; name: string; mode: string; savedAt: string; objects?: number } | undefined,
        people: Array<Person> = [],
        // add filter form
        fProp = "",
        fOp = "",
        fVal = "",
        // linked filter form
        lLink = "",
        lRule: LinkFilter["rule"] = "any",
        lCmp = ">",
        lCount = "3",
        lWhere = "",
        lWhereOp = "eq",
        lWhereVal = "",
        lMatches: number | undefined,
        showLink = false,
        // save / share / run
        saveName = "",
        saveMode = "live",
        saveMsg = "",
        shareFor: SetInfo | undefined,
        shareIds = new Set<number>(),
        shareMsg = "",
        runOpen = false,
        runAction = "",
        runValues: Record<string, string> = {},
        runReason = "",
        runMsg = "",
        runResult: { requested: number; created: number; failed: number; items: Array<{ key: string; error?: string }> } | undefined,
        busy = "",
        why: Why | undefined,
        whyError = "";
    const redraw = () => m.redraw();
    const isComputed = (name: string) => !!meta?.computed?.some((c) => c.name == name);
    const cell = (column: string | undefined, v: unknown) =>
        column && isComputed(column) && typeof v == "boolean" ? (v ? "Yes" : "No") : v == null || v === "" ? "" : String(v);
    const showWhy = async (rule: string, key: string) => {
        why = undefined; whyError = ""; redraw();
        try { why = await loadWhy(pid, entity, rule, key); } catch (e) { whyError = errorText(e); }
        redraw();
    };    const say = (t: string) => ((announce = t), redraw());
    const body = (): Query => ({ ...q, filters: q.filters, links: q.links });
    const actions = (): Array<ActionType> => actionsOf(pid).actions.filter((a) => meta && a.entityId == meta.id && a.enabled);
    const prop = (name: string) => meta?.properties.find((p) => p.name == name);

    const loadTypes = async () => {
        try {
            types = await call(`${base(pid)}/types`);
            if (!entity || !types.some((t) => t.id == entity || t.shortId == entity)) entity = types[0]?.shortId ?? "";
            else entity = types.find((t) => t.id == entity || t.shortId == entity)!.shortId;
        } catch (e) {
            error = errorText(e);
        }
    };
    const loadSets = () =>
        call<Array<SetInfo>>(`${base(pid)}/sets`)
            .then((s) => (sets = s))
            .catch(() => undefined)
            .finally(redraw);
    const loadPeople = () =>
        call<any>(`/users?limit=100`)
            .then((r) => (people = (Array.isArray(r) ? r : r?.data ?? []).map((u: any) => ({ id: Number(u.id), name: u.name ?? u.email ?? `User ${u.id}` }))))
            .catch(() => (people = []))
            .finally(redraw);

    const refreshFacets = () => {
        facets = new Map();
        openPanels.forEach((p) => loadFacet(p));
    };
    const loadFacet = (p: string) =>
        call<Facet>(`${base(pid)}/${encodeURIComponent(entity)}/facet/${encodeURIComponent(p)}`, "POST", { ...body(), skip: 0 })
            .then((f) => facets.set(p, f))
            .catch(() => undefined)
            .finally(redraw);

    const run = async (resetPage = true) => {
        if (!entity) return;
        if (resetPage) q.skip = 0;
        loading = true;
        error = "";
        redraw();
        try {
            result = await call<Result>(`${base(pid)}/${encodeURIComponent(entity)}/query`, "POST", body());
            say(`${result.total.toLocaleString()} ${result.total == 1 ? "object" : "objects"} match.${result.notice ? ` ${result.notice}` : ""}`);
            refreshFacets();
        } catch (e) {
            error = errorText(e);
            result = undefined;
        }
        loading = false;
        redraw();
    };
    const loadEntity = async (key: string, keepQuery = false) => {
        entity = key;
        obj = undefined;
        meta = undefined;
        selected = new Set();
        allMatching = false;
        facets = new Map();
        openPanels = new Set();
        if (!keepQuery) {
            q = { filters: [], links: [], skip: 0, limit: PAGE };
            openedSet = undefined;
        }
        try {
            meta = await call<Meta>(`${base(pid)}/${encodeURIComponent(key)}/meta`);
            fProp = meta.properties[0]?.name ?? "";
            fOp = opsFor(meta.properties[0]?.kind ?? "text")[0][0];
            fVal = "";
            lLink = meta.links[0]?.id ?? "";
            lWhere = "";
        } catch (e) {
            error = errorText(e);
            loading = false;
            redraw();
            return;
        }
        await run(!keepQuery);
    };

    const addFilter = (f: Filter) => {
        q.filters = [...q.filters, f];
        selected = new Set();
        allMatching = false;
        run();
    };
    const removeFilter = (i: number) => {
        q.filters = q.filters.filter((_, x) => x != i);
        run();
    };
    const removeLink = (i: number) => {
        q.links = q.links.filter((_, x) => x != i);
        run();
    };
    const linkFilter = (): LinkFilter => ({
        link: lLink,
        rule: lRule,
        cmp: lCmp,
        count: Math.max(0, Number(lCount) || 0),
        where: lWhere ? { property: lWhere, op: lWhereOp, value: lWhereVal } : undefined,
    });
    let previewSeq = 0;
    const previewLink = async () => {
        const mine = ++previewSeq;
        lMatches = undefined;
        if (!lLink) return redraw();
        let total: number | undefined;
        try {
            const w = lWhere && !["empty", "notempty"].includes(lWhereOp) && lWhereVal === "" ? undefined : linkFilter();
            // a condition still being typed is not asked about yet
            if (w) total = (await call<Result>(`${base(pid)}/${encodeURIComponent(entity)}/query`, "POST", { ...body(), links: [...q.links, w], skip: 0, limit: 1 })).total;
        } catch {
            total = undefined;
        }
        // only the newest answer counts
        if (mine == previewSeq) lMatches = total;
        redraw();
    };
    const linkText = (l: LinkFilter) => {
        const info = meta?.links.find((x) => x.id == l.link);
        const rule = l.rule == "any" ? "has any" : l.rule == "none" ? "has none" : `has ${l.cmp == ">" ? "more than" : l.cmp == ">=" ? "at least" : l.cmp == "<" ? "fewer than" : l.cmp == "<=" ? "at most" : "exactly"} ${l.count}`;
        return `${rule} ${info?.name ?? "linked"}${l.where ? ` where ${l.where.property} ${opWord(l.where.op)} ${l.where.value ?? ""}` : ""}`;
    };
    const filterText = (f: Filter) => `${f.property} ${opWord(f.op)}${["empty", "notempty"].includes(f.op) ? "" : ` ${f.value ?? ""}`}`;

    const pickBucket = (p: Prop, b: Bucket, last: boolean) => {
        if (p.kind == "text" || p.kind == "bool") return addFilter({ property: p.name, op: "eq", value: b.value ?? b.label });
        if (p.kind == "number") {
            q.filters = [...q.filters, { property: p.name, op: "gte", value: b.from }, { property: p.name, op: last ? "lte" : "lt", value: b.to }];
        } else {
            q.filters = [...q.filters, { property: p.name, op: "gte", value: b.from }, { property: p.name, op: "lt", value: dayAfter(b.to ?? b.from ?? "") }];
        }
        run();
    };

    const openObject = async (ent: string, id: string) => {
        busy = "object";
        error = "";
        why = undefined;
        whyError = "";
        redraw();
        try {
            obj = await call<ObjectPage>(`${base(pid)}/${encodeURIComponent(ent)}/objects?key=${encodeURIComponent(id)}`);
            say(`Opened ${obj.name}.`);
        } catch (e) {
            error = errorText(e);
        }
        busy = "";
        redraw();
    };
    const toggleAll = (on: boolean) => {
        (result?.rows ?? []).forEach((r) => (on ? selected.add(r.id) : selected.delete(r.id)));
        allMatching = false;
    };

    const saveSet = async () => {
        saveMsg = "";
        try {
            const s = await call<SetInfo>(`${base(pid)}/sets`, "POST", { name: saveName, entity, mode: saveMode, query: { ...body(), keys: undefined, lenient: false } });
            saveMsg = `Saved “${s.name}” as a ${s.mode == "live" ? "live filter" : "snapshot"}.`;
            saveName = "";
            say(saveMsg);
            await loadSets();
        } catch (e) {
            saveMsg = errorText(e);
        }
        redraw();
    };
    const openSet = async (s: SetInfo) => {
        try {
            const o = await call<any>(`${base(pid)}/sets/${s.id}`);
            const key = types.find((t) => t.id == o.entity)?.shortId ?? o.entity;
            q = { ...o.query, skip: 0, limit: PAGE, filters: o.query.filters ?? [], links: o.query.links ?? [] };
            await loadEntity(key, true);
            openedSet = { id: o.id, name: o.name, mode: o.mode, savedAt: o.savedAt, objects: o.objects };
            if (o.notice) {
                if (result) result.notice = o.notice;
                say(`${result?.total.toLocaleString() ?? 0} objects match. ${o.notice}`);
            }
        } catch (e) {
            error = errorText(e);
        }
        redraw();
    };
    const deleteSet = async (s: SetInfo) => {
        try {
            await call(`${base(pid)}/sets/${s.id}`, "DELETE");
            if (openedSet?.id == s.id) openedSet = undefined;
            await loadSets();
        } catch (e) {
            error = errorText(e);
        }
        redraw();
    };
    const shareSet = async () => {
        if (!shareFor) return;
        shareMsg = "";
        try {
            await call(`${base(pid)}/sets/${shareFor.id}/share`, "POST", { userIds: [...shareIds] });
            shareMsg = "Shared.";
            shareIds = new Set();
            await loadSets();
        } catch (e) {
            shareMsg = errorText(e);
        }
        redraw();
    };

    const startRun = () => {
        runOpen = true;
        runMsg = "";
        runResult = undefined;
        runAction = actions()[0]?.id ?? "";
        runValues = {};
        runReason = "";
        redraw();
    };
    const sendRun = async (ids?: Array<string>) => {
        const a = actions().find((x) => x.id == runAction);
        if (!a) return;
        busy = "run";
        runMsg = "";
        redraw();
        try {
            runResult = await call<any>(`${base(pid)}/${encodeURIComponent(entity)}/run`, "POST", {
                actionId: a.id,
                ...(allMatching && !ids ? { allMatching: true, query: { ...body(), skip: 0 } } : { keys: ids ?? [...selected] }),
                values: runValues,
                reason: runReason || undefined,
            });
            runMsg = `${runResult!.created} of ${runResult!.requested} requests sent${a.requiresApproval ? " for approval" : ""}${runResult!.failed ? `, ${runResult!.failed} not sent` : ""}.`;
            say(runMsg);
            actionsOf(pid, true);
            if (!runResult!.failed) selected = new Set();
        } catch (e) {
            runMsg = errorText(e);
        }
        busy = "";
        redraw();
    };

    // ------------------------------------------------------------------ views
    const Bars = (p: Prop) => {
        const f = facets.get(p.name);
        if (!f) return <p class="vp:text-sm vp:opacity-70">Loading…</p>;
        const max = Math.max(1, ...f.buckets.map((b) => b.count));
        const tableMode = asTable.has(p.name);
        return (
            <div data-facet={p.name}>
                <p class="vp:text-xs vp:opacity-70" data-facet-total>
                    {f.total.toLocaleString()} objects{f.blank ? `, ${f.blank.toLocaleString()} blank` : ""}
                    {f.other ? `, ${f.other.toLocaleString()} in other values` : ""}
                </p>
                <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" aria-pressed={tableMode} data-show-table onclick={() => (tableMode ? asTable.delete(p.name) : asTable.add(p.name))}>
                    {tableMode ? "Show as bars" : "Show as table"}
                </button>
                {tableMode ? (
                    <table class="vp:table vp:table-xs">
                        <caption class="vp:sr-only">{`${p.name}: objects per ${f.kind == "values" ? "value" : "range"}`}</caption>
                        <thead>
                            <tr>
                                <th scope="col">{f.kind == "values" ? "Value" : "Range"}</th>
                                <th scope="col">Objects</th>
                            </tr>
                        </thead>
                        <tbody>
                            {f.buckets.map((b) => (
                                <tr>
                                    <th scope="row">{b.label}</th>
                                    <td>{b.count.toLocaleString()}</td>
                                </tr>
                            ))}
                            {f.blank > 0 && (
                                <tr>
                                    <th scope="row">(blank)</th>
                                    <td>{f.blank.toLocaleString()}</td>
                                </tr>
                            )}
                        </tbody>
                    </table>
                ) : (
                    <ul class="vp:flex vp:flex-col vp:gap-1" role="list">
                        {f.buckets.map((b, i) => (
                            <li>
                                <button
                                    type="button"
                                    class="vp:w-full vp:text-left vp:text-xs vp:rounded vp:p-1 vp:hover:bg-base-200 vp:focus-visible:outline"
                                    data-bucket
                                    aria-label={`${b.label}: ${b.count.toLocaleString()} objects. Add as filter.`}
                                    onclick={() => pickBucket(p, b, i == f.buckets.length - 1)}
                                >
                                    <span class="vp:flex vp:justify-between">
                                        <span>{b.label}</span>
                                        <span>{b.count.toLocaleString()}</span>
                                    </span>
                                    <span class="vp:block vp:h-1.5 vp:bg-base-300 vp:rounded">
                                        <span class="vp:block vp:h-1.5 vp:bg-primary vp:rounded" style={`width:${Math.round((b.count / max) * 100)}%`} />
                                    </span>
                                </button>
                            </li>
                        ))}
                    </ul>
                )}
            </div>
        );
    };

    const ObjectView = () => {
        const o = obj!;
        return (
            <section data-object-page aria-labelledby="oe-object-title" class="vp:flex vp:flex-col vp:gap-3 vp:p-2">
                <div class="vp:flex vp:items-center vp:gap-2">
                    <button type="button" class="vp:btn vp:btn-sm" data-object-back onclick={() => ((obj = undefined), redraw())}>
                        ← Back to the list
                    </button>
                    <h2 id="oe-object-title" class="vp:text-lg vp:font-semibold" tabindex={-1} oncreate={({ dom }: any) => (dom as HTMLElement).focus()}>
                        {o.name}
                    </h2>
                    <span class="vp:badge vp:badge-sm">{o.entityName}</span>
                </div>
                <h3 class="vp:font-semibold">Properties</h3>
                <dl class="vp:grid vp:grid-cols-[max-content_1fr] vp:gap-x-4 vp:gap-y-1 vp:text-sm" data-object-properties>
                    {o.properties.map((p) => [
                        <dt class="vp:opacity-70">{p.name}</dt>,
                        <dd>
                            {p.value == null || p.value === "" ? "—" : cell(p.name, p.value)}
                            {isComputed(p.name) && (
                                <button type="button" class="vp:btn vp:btn-xs vp:ml-2" data-why-button={p.name} onclick={() => showWhy(p.name, o.id)}>
                                    Why?
                                </button>
                            )}
                        </dd>,
                    ])}
                </dl>
                {whyError && <p role="alert" class="vp:text-error vp:text-sm">{whyError}</p>}
                {why && WhyPanel(why)}
                <h3 class="vp:font-semibold">Linked objects</h3>
                {o.links.length == 0 && <p class="vp:text-sm vp:opacity-70">No linked object types.</p>}
                <ul class="vp:flex vp:flex-col vp:gap-2" data-object-links>
                    {o.links.map((l) => (
                        <li>
                            <strong>{l.name}</strong> <span class="vp:opacity-70">{l.verb}</span> <span class="vp:badge vp:badge-sm">{l.count.toLocaleString()}</span>
                            <ul class="vp:ml-4 vp:list-disc">
                                {l.items.map((i) => (
                                    <li>
                                        <button type="button" class="vp:link" onclick={() => openObject(l.id, i.id)}>
                                            {i.name}
                                        </button>
                                    </li>
                                ))}
                                {l.count > l.items.length && <li class="vp:opacity-70">and {(l.count - l.items.length).toLocaleString()} more</li>}
                            </ul>
                        </li>
                    ))}
                </ul>
                <h3 class="vp:font-semibold">Available actions</h3>
                {o.actions.length == 0 && <p class="vp:text-sm vp:opacity-70">No actions for this object type.</p>}
                <ul class="vp:flex vp:gap-2" data-object-actions>
                    {o.actions.map((a) => (
                        <li>
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm"
                                onclick={() => {
                                    selected = new Set([o.id]);
                                    allMatching = false;
                                    obj = undefined;
                                    startRun();
                                    runAction = a.id;
                                }}
                            >
                                {a.name}
                                {a.requiresApproval ? " (needs approval)" : ""}
                            </button>
                        </li>
                    ))}
                </ul>
                <h3 class="vp:font-semibold">Action history</h3>
                {o.history.length == 0 ? (
                    <p class="vp:text-sm vp:opacity-70">No actions have been run on this object.</p>
                ) : (
                    <table class="vp:table vp:table-sm" data-object-history>
                        <caption class="vp:sr-only">Action history</caption>
                        <thead>
                            <tr>
                                <th scope="col">Action</th>
                                <th scope="col">Status</th>
                                <th scope="col">Requested by</th>
                                <th scope="col">Approver</th>
                                <th scope="col">Time</th>
                            </tr>
                        </thead>
                        <tbody>
                            {o.history.map((h) => (
                                <tr>
                                    <th scope="row">{h.action}</th>
                                    <td>{h.status}</td>
                                    <td>{h.requestedBy ?? ""}</td>
                                    <td>{h.decidedBy ?? "—"}</td>
                                    <td>{new Date(h.decidedAt ?? h.requestedAt).toLocaleString()}</td>
                                </tr>
                            ))}
                        </tbody>
                    </table>
                )}
            </section>
        );
    };

    const RunPanel = () => {
        const a = actions().find((x) => x.id == runAction);
        const n = allMatching ? result?.total ?? 0 : selected.size;
        return (
            <section data-run-panel aria-label="Run an action" class="vp:border vp:rounded vp:p-3 vp:flex vp:flex-col vp:gap-2">
                <h3 class="vp:font-semibold">Run an action on {n.toLocaleString()} {n == 1 ? "object" : "objects"}</h3>
                {n > RUN_MAX && <p role="alert" data-run-too-many class="vp:text-error">This is more than {RUN_MAX.toLocaleString()} objects. Narrow the set with a filter, then run the action.</p>}
                <label class="vp:flex vp:flex-col vp:gap-1">
                    Action
                    <select class="vp:select vp:select-sm" data-run-action value={runAction} onchange={(e: any) => ((runAction = e.target.value), (runValues = {}))}>
                        {actions().map((x) => (
                            <option value={x.id} selected={x.id == runAction}>
                                {x.name}
                            </option>
                        ))}
                    </select>
                </label>
                {a?.fields.map((f) => (
                    <label class="vp:flex vp:flex-col vp:gap-1">
                        {f.label || f.column}
                        {f.allowed?.length ? (
                            <select class="vp:select vp:select-sm" data-run-field={f.column} onchange={(e: any) => (runValues[f.column] = e.target.value)}>
                                <option value="">Choose…</option>
                                {f.allowed.map((v) => (
                                    <option value={v} selected={runValues[f.column] == v}>
                                        {v}
                                    </option>
                                ))}
                            </select>
                        ) : (
                            <input class="vp:input vp:input-sm" data-run-field={f.column} value={runValues[f.column] ?? ""} oninput={(e: any) => (runValues[f.column] = e.target.value)} />
                        )}
                    </label>
                ))}
                <label class="vp:flex vp:flex-col vp:gap-1">
                    Reason (optional)
                    <input class="vp:input vp:input-sm" data-run-reason value={runReason} oninput={(e: any) => (runReason = e.target.value)} />
                </label>
                <p class="vp:text-sm vp:opacity-70">
                    {a?.requiresApproval ? "Each object becomes one request for the product's approvers. Nothing changes until they approve." : "This action needs no approval and applies at once."}
                </p>
                <div class="vp:flex vp:gap-2">
                    <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" data-run-send disabled={busy == "run" || !a || n == 0} onclick={() => sendRun()}>
                        Request on {n.toLocaleString()} {n == 1 ? "object" : "objects"}
                    </button>
                    <button type="button" class="vp:btn vp:btn-sm" onclick={() => ((runOpen = false), redraw())}>
                        Close
                    </button>
                </div>
                {runMsg && (
                    <p role="status" data-run-message>
                        {runMsg}
                    </p>
                )}
                {runResult?.items.filter((i) => i.error).slice(0, 5).map((i) => (
                    <p class="vp:text-sm vp:text-error">
                        {i.key}: {i.error}
                    </p>
                ))}
            </section>
        );
    };

    const sorted = (name: string) => (q.sort == name ? (q.desc ? "descending" : "ascending") : "none");
    const sortBy = (name: string) => {
        q.desc = q.sort == name ? !q.desc : false;
        q.sort = name;
        run();
    };

    const Table = () => {
        const r = result!;
        const all = r.rows.length > 0 && r.rows.every((x) => selected.has(x.id));
        const pages = Math.max(1, Math.ceil(r.total / PAGE));
        const page = Math.floor(q.skip / PAGE) + 1;
        return (
            <div>
                <div class="vp:overflow-x-auto">
                    <table class="vp:table vp:table-sm" data-explore-table aria-rowcount={r.total} aria-busy={loading}>
                        <caption class="vp:sr-only">{`${meta?.name ?? "Objects"}: page ${page} of ${pages}, ${r.total.toLocaleString()} objects`}</caption>
                        <thead>
                            <tr>
                                <th scope="col">
                                    <input type="checkbox" aria-label="Select all rows on this page" data-select-page checked={all} onchange={(e: any) => (toggleAll(e.target.checked), redraw())} />
                                </th>
                                <th scope="col">Name</th>
                                {r.columns.map((c) => (
                                    <th scope="col" aria-sort={sorted(c)}>
                                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" data-sort={c} onclick={() => sortBy(c)}>
                                            {c}
                                        </button>
                                    </th>
                                ))}
                            </tr>
                        </thead>
                        <tbody>
                            {r.rows.map((row) => (
                                <tr key={row.id} aria-selected={selected.has(row.id)}>
                                    <td>
                                        <input
                                            type="checkbox"
                                            aria-label={`Select ${row.name}`}
                                            data-select-row={row.id}
                                            checked={selected.has(row.id)}
                                            onchange={(e: any) => ((e.target.checked ? selected.add(row.id) : selected.delete(row.id)), (allMatching = false), redraw())}
                                        />
                                    </td>
                                    <th scope="row">
                                        <button type="button" class="vp:link" data-open-object={row.id} onclick={() => openObject(entity, row.id)}>
                                            {row.name}
                                        </button>
                                    </th>
                                    {row.values.map((v, i) => (
                                        <td data-cell={r.columns[i]}>{cell(r.columns[i], v)}</td>
                                    ))}
                                </tr>
                            ))}
                            {r.rows.length == 0 && (
                                <tr>
                                    <td colspan={r.columns.length + 2}>No objects match.</td>
                                </tr>
                            )}
                        </tbody>
                    </table>
                </div>
                <nav class="vp:flex vp:items-center vp:gap-2 vp:p-1" aria-label="Pages">
                    <button type="button" class="vp:btn vp:btn-sm" data-prev disabled={q.skip == 0} onclick={() => ((q.skip = Math.max(0, q.skip - PAGE)), run(false))}>
                        Previous
                    </button>
                    <span data-page>
                        Page {page.toLocaleString()} of {pages.toLocaleString()}
                    </span>
                    <button type="button" class="vp:btn vp:btn-sm" data-next disabled={q.skip + PAGE >= r.total} onclick={() => ((q.skip += PAGE), run(false))}>
                        Next
                    </button>
                </nav>
            </div>
        );
    };

    loadTypes()
        .then(async () => {
            if (entity) await loadEntity(entity);
        })
        .then(() => (loadSets(), loadPeople()));
    actionsOf(pid);

    return {
        view: () => (
            <div data-object-explorer class="vp:flex vp:flex-col vp:gap-3 vp:p-2">
                <div class="vp:flex vp:flex-wrap vp:items-end vp:gap-3">
                    <label class="vp:flex vp:flex-col vp:gap-1">
                        Object type
                        <select class="vp:select vp:select-sm" data-explore-type onchange={(e: any) => loadEntity(e.target.value)}>
                            {types.map((t) => (
                                <option value={t.shortId} selected={t.shortId == entity}>
                                    {t.name}
                                </option>
                            ))}
                        </select>
                    </label>
                    <form
                        role="search"
                        class="vp:flex vp:items-end vp:gap-2"
                        onsubmit={(e: Event) => {
                            e.preventDefault();
                            run();
                        }}
                    >
                        <label class="vp:flex vp:flex-col vp:gap-1">
                            Search by name
                            <input
                                type="search"
                                class="vp:input vp:input-sm"
                                data-explore-search
                                value={q.search ?? ""}
                                oninput={(e: any) => (q.search = e.target.value)}
                            />
                        </label>
                        <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" data-explore-search-go>
                            Search
                        </button>
                    </form>
                    {attrs.onClose && (
                        <button type="button" class="vp:btn vp:btn-sm vp:ml-auto" data-explore-close onclick={attrs.onClose}>
                            Back to the data list
                        </button>
                    )}
                </div>
                <p role="status" aria-live="polite" class="vp:text-sm" data-result-count>
                    {announce}
                </p>
                {error && (
                    <p role="alert" class="vp:text-error" data-explore-error>
                        {error}
                    </p>
                )}
                {obj ? (
                    ObjectView()
                ) : (
                    <div class="vp:flex vp:flex-col vp:gap-3">
                        <div class="vp:flex vp:flex-col vp:gap-3 vp:min-w-0">
                            {meta &&
                                m(ComputedProperties, {
                                    productId: pid,
                                    entity,
                                    entityName: meta.name,
                                    properties: meta.properties,
                                    links: meta.links,
                                    onSaved: () => loadEntity(entity, true),
                                    onShowMatching: (name: string) => {
                                        q.computed = [{ name, value: true }];
                                        run();
                                    },
                                })}
                            {/* filters */}
                            <section aria-label="Filters" class="vp:flex vp:flex-col vp:gap-2">
                                <ul class="vp:flex vp:flex-wrap vp:gap-1" role="list" data-filter-tags>
                                    {(q.computed ?? []).map((c) => (
                                        <li>
                                            <button
                                                type="button"
                                                class="vp:badge vp:badge-outline vp:gap-1"
                                                data-filter-tag
                                                aria-label={`Remove filter ${c.name} is ${c.value ? "yes" : "no"}`}
                                                onclick={() => ((q.computed = (q.computed ?? []).filter((x) => x != c)), run())}
                                            >
                                                {c.name}: {c.value ? "yes" : "no"} ✕
                                            </button>
                                        </li>
                                    ))}
                                    {q.filters.map((f, i) => (
                                        <li>
                                            <button type="button" class="vp:badge vp:badge-outline vp:gap-1" data-filter-tag aria-label={`Remove filter ${filterText(f)}`} onclick={() => removeFilter(i)}>
                                                {filterText(f)} ✕
                                            </button>
                                        </li>
                                    ))}
                                    {q.links.map((l, i) => (
                                        <li>
                                            <button type="button" class="vp:badge vp:badge-outline vp:gap-1" data-filter-tag aria-label={`Remove filter ${linkText(l)}`} onclick={() => removeLink(i)}>
                                                {linkText(l)} ✕
                                            </button>
                                        </li>
                                    ))}
                                </ul>
                                {meta && (
                                    <form
                                        class="vp:flex vp:flex-wrap vp:items-end vp:gap-2"
                                        aria-label="Add filter"
                                        onsubmit={(e: Event) => {
                                            e.preventDefault();
                                            const p = prop(fProp);
                                            if (!p) return;
                                            const noValue = ["empty", "notempty"].includes(fOp);
                                            if (!noValue && fVal === "") return;
                                            addFilter({ property: fProp, op: fOp, value: noValue ? undefined : fVal });
                                            fVal = "";
                                        }}
                                    >
                                        <label class="vp:flex vp:flex-col vp:gap-1">
                                            Property
                                            <select
                                                class="vp:select vp:select-sm"
                                                data-filter-property
                                                onchange={(e: any) => {
                                                    fProp = e.target.value;
                                                    fOp = opsFor(prop(fProp)?.kind ?? "text")[0][0];
                                                }}
                                            >
                                                {meta.properties.map((p) => (
                                                    <option value={p.name} selected={p.name == fProp}>
                                                        {p.name}
                                                    </option>
                                                ))}
                                            </select>
                                        </label>
                                        <label class="vp:flex vp:flex-col vp:gap-1">
                                            Condition
                                            <select class="vp:select vp:select-sm" data-filter-op onchange={(e: any) => (fOp = e.target.value)}>
                                                {opsFor(prop(fProp)?.kind ?? "text").map(([o, label]) => (
                                                    <option value={o} selected={o == fOp}>
                                                        {label}
                                                    </option>
                                                ))}
                                            </select>
                                        </label>
                                        {!["empty", "notempty"].includes(fOp) && (
                                            <label class="vp:flex vp:flex-col vp:gap-1">
                                                Value
                                                {prop(fProp)?.kind == "bool" ? (
                                                    <select class="vp:select vp:select-sm" data-filter-value onchange={(e: any) => (fVal = e.target.value)}>
                                                        <option value="">Choose…</option>
                                                        <option value="true" selected={fVal == "true"}>Yes</option>
                                                        <option value="false" selected={fVal == "false"}>No</option>
                                                    </select>
                                                ) : (
                                                    <input
                                                        class="vp:input vp:input-sm"
                                                        data-filter-value
                                                        type={prop(fProp)?.kind == "number" ? "number" : prop(fProp)?.kind == "date" ? "date" : "text"}
                                                        value={fVal}
                                                        oninput={(e: any) => (fVal = e.target.value)}
                                                    />
                                                )}
                                            </label>
                                        )}
                                        <button type="submit" class="vp:btn vp:btn-sm" data-filter-add>
                                            Add filter
                                        </button>
                                        {meta.links.length > 0 && (
                                            <button type="button" class="vp:btn vp:btn-sm" data-link-open aria-expanded={showLink} onclick={() => ((showLink = !showLink), showLink && previewLink())}>
                                                Add filter on linked objects
                                            </button>
                                        )}
                                    </form>
                                )}
                                {showLink && meta && (
                                    <form
                                        class="vp:flex vp:flex-wrap vp:items-end vp:gap-2 vp:border vp:rounded vp:p-2"
                                        aria-label="Add filter on linked objects"
                                        data-link-form
                                        onsubmit={(e: Event) => {
                                            e.preventDefault();
                                            q.links = [...q.links, linkFilter()];
                                            showLink = false;
                                            lMatches = undefined;
                                            run();
                                        }}
                                    >
                                        <label class="vp:flex vp:flex-col vp:gap-1">
                                            Linked objects
                                            <select class="vp:select vp:select-sm" data-link-link onchange={(e: any) => ((lLink = e.target.value), (lWhere = ""), previewLink())}>
                                                {meta.links.map((l) => (
                                                    <option value={l.id} selected={l.id == lLink}>
                                                        {l.name} ({l.verb})
                                                    </option>
                                                ))}
                                            </select>
                                        </label>
                                        <label class="vp:flex vp:flex-col vp:gap-1">
                                            Only count those where
                                            <select class="vp:select vp:select-sm" data-link-where onchange={(e: any) => ((lWhere = e.target.value), (lWhereOp = "eq"), previewLink())}>
                                                <option value="">Any</option>
                                                {meta.links.find((l) => l.id == lLink)?.properties.map((p) => (
                                                    <option value={p.name} selected={p.name == lWhere}>
                                                        {p.name}
                                                    </option>
                                                ))}
                                            </select>
                                        </label>
                                        {lWhere && [
                                            <label class="vp:flex vp:flex-col vp:gap-1">
                                                Condition
                                                <select class="vp:select vp:select-sm" data-link-where-op onchange={(e: any) => ((lWhereOp = e.target.value), previewLink())}>
                                                    {opsFor(meta.links.find((l) => l.id == lLink)?.properties.find((p) => p.name == lWhere)?.kind ?? "text").map(([o, label]) => (
                                                        <option value={o} selected={o == lWhereOp}>
                                                            {label}
                                                        </option>
                                                    ))}
                                                </select>
                                            </label>,
                                            <label class="vp:flex vp:flex-col vp:gap-1">
                                                Value
                                                <input class="vp:input vp:input-sm" data-link-where-value value={lWhereVal} oninput={(e: any) => (lWhereVal = e.target.value)} onchange={previewLink} />
                                            </label>,
                                        ]}
                                        <label class="vp:flex vp:flex-col vp:gap-1">
                                            Rule
                                            <select class="vp:select vp:select-sm" data-link-rule onchange={(e: any) => ((lRule = e.target.value), previewLink())}>
                                                <option value="any" selected={lRule == "any"}>has any</option>
                                                <option value="none" selected={lRule == "none"}>has none</option>
                                                <option value="count" selected={lRule == "count"}>count is…</option>
                                            </select>
                                        </label>
                                        {lRule == "count" && [
                                            <label class="vp:flex vp:flex-col vp:gap-1">
                                                Compare
                                                <select class="vp:select vp:select-sm" data-link-cmp onchange={(e: any) => ((lCmp = e.target.value), previewLink())}>
                                                    {[[">", "more than"], [">=", "at least"], ["=", "exactly"], ["<", "fewer than"], ["<=", "at most"]].map(([c, label]) => (
                                                        <option value={c} selected={c == lCmp}>
                                                            {label}
                                                        </option>
                                                    ))}
                                                </select>
                                            </label>,
                                            <label class="vp:flex vp:flex-col vp:gap-1">
                                                Number
                                                <input class="vp:input vp:input-sm vp:w-24" type="number" min="0" data-link-count value={lCount} oninput={(e: any) => (lCount = e.target.value)} onchange={previewLink} />
                                            </label>,
                                        ]}
                                        <p role="status" aria-live="polite" data-link-matches class="vp:text-sm">
                                            {lMatches === undefined ? "" : `${lMatches.toLocaleString()} ${meta.name.toLowerCase()}${lMatches == 1 ? " matches" : "s match"}`}
                                        </p>
                                        <button type="submit" class="vp:btn vp:btn-primary vp:btn-sm" data-link-apply>
                                            Apply
                                        </button>
                                    </form>
                                )}
                            </section>
                            {openedSet && (
                                <p class="vp:text-sm" data-opened-set>
                                    Set “{openedSet.name}” ·{" "}
                                    <span class="vp:badge vp:badge-sm">{openedSet.mode == "snapshot" ? "snapshot" : "live filter"}</span>
                                    {openedSet.mode == "snapshot" && ` saved ${new Date(openedSet.savedAt).toLocaleDateString()} · ${openedSet.objects?.toLocaleString() ?? 0} objects`}
                                </p>
                            )}
                            {result?.notice && (
                                <p role="note" data-explore-notice class="vp:text-sm">
                                    {result.notice}
                                </p>
                            )}
                            {/* selection toolbar */}
                            {result && (selected.size > 0 || allMatching) && (
                                <div class="vp:flex vp:items-center vp:gap-2" data-selection-bar>
                                    <span data-selected-count>{(allMatching ? result.total : selected.size).toLocaleString()} selected</span>
                                    {!allMatching && result.total > selected.size && (
                                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" data-select-all-matching onclick={() => ((allMatching = true), redraw())}>
                                            Select all {result.total.toLocaleString()} matching
                                        </button>
                                    )}
                                    <button type="button" class="vp:btn vp:btn-xs" onclick={() => ((selected = new Set()), (allMatching = false), redraw())}>
                                        Clear selection
                                    </button>
                                    {actions().length > 0 && (
                                        <button type="button" class="vp:btn vp:btn-primary vp:btn-xs" data-run-open onclick={startRun}>
                                            Run action
                                        </button>
                                    )}
                                </div>
                            )}
                            {runOpen && RunPanel()}
                            {loading && !result ? <p>Loading…</p> : result ? Table() : null}
                        </div>
                        <aside class="vp:flex vp:flex-wrap vp:gap-6 vp:border-t vp:pt-3" aria-label="Properties, saved sets">
                            <section aria-labelledby="oe-props">
                                <h3 id="oe-props" class="vp:font-semibold">Properties</h3>
                                {meta?.properties.map((p) => (
                                    <details
                                        data-prop-panel={p.name}
                                        open={openPanels.has(p.name)}
                                        ontoggle={(e: any) => {
                                            if (e.target.open && !openPanels.has(p.name)) {
                                                openPanels.add(p.name);
                                                loadFacet(p.name);
                                            } else if (!e.target.open) openPanels.delete(p.name);
                                        }}
                                    >
                                        <summary class="vp:cursor-pointer vp:text-sm">{p.name}</summary>
                                        {openPanels.has(p.name) && Bars(p)}
                                    </details>
                                ))}
                            </section>
                            <section aria-labelledby="oe-save" class="vp:flex vp:flex-col vp:gap-2">
                                <h3 id="oe-save" class="vp:font-semibold">Save this set</h3>
                                <label class="vp:flex vp:flex-col vp:gap-1">
                                    Name
                                    <input class="vp:input vp:input-sm" data-save-name value={saveName} oninput={(e: any) => (saveName = e.target.value)} />
                                </label>
                                <fieldset class="vp:flex vp:flex-col vp:gap-1">
                                    <legend class="vp:text-sm">Kind</legend>
                                    <label>
                                        <input type="radio" name="oe-save-mode" data-save-live checked={saveMode == "live"} onchange={() => (saveMode = "live")} /> Live filter (runs again each time)
                                    </label>
                                    <label>
                                        <input type="radio" name="oe-save-mode" data-save-snapshot checked={saveMode == "snapshot"} onchange={() => (saveMode = "snapshot")} /> Snapshot (these objects as they are now)
                                    </label>
                                </fieldset>
                                <button type="button" class="vp:btn vp:btn-sm" data-save-go disabled={!saveName.trim()} onclick={saveSet}>
                                    Save set
                                </button>
                                {saveMsg && (
                                    <p role="status" data-save-message class="vp:text-sm">
                                        {saveMsg}
                                    </p>
                                )}
                            </section>
                            <section aria-labelledby="oe-sets" data-saved-sets>
                                <h3 id="oe-sets" class="vp:font-semibold">Saved sets</h3>
                                {sets.length == 0 && <p class="vp:text-sm vp:opacity-70">None yet.</p>}
                                <ul class="vp:flex vp:flex-col vp:gap-2">
                                    {sets.map((s) => (
                                        <li class="vp:text-sm" data-saved-set={s.name}>
                                            <strong>{s.name}</strong> <span class="vp:opacity-70">{s.entityName}</span>
                                            <br />
                                            <span class="vp:badge vp:badge-sm">{s.mode == "snapshot" ? "snapshot" : "live filter"}</span>
                                            {s.mode == "snapshot" && ` saved ${new Date(s.savedAt).toLocaleDateString()}`}
                                            {!s.mine && ` · shared by ${s.owner}`}
                                            <div class="vp:flex vp:gap-1 vp:mt-1">
                                                <button type="button" class="vp:btn vp:btn-xs" data-set-open onclick={() => openSet(s)}>
                                                    Open
                                                </button>
                                                {s.mine && (
                                                    <button
                                                        type="button"
                                                        class="vp:btn vp:btn-xs"
                                                        data-set-share
                                                        onclick={() => ((shareFor = shareFor?.id == s.id ? undefined : s), (shareMsg = ""), (shareIds = new Set()), redraw())}
                                                    >
                                                        Share
                                                    </button>
                                                )}
                                                {s.mine && (
                                                    <button type="button" class="vp:btn vp:btn-xs" aria-label={`Delete set ${s.name}`} onclick={() => deleteSet(s)}>
                                                        Delete
                                                    </button>
                                                )}
                                            </div>
                                            {s.mine && s.sharedWith && s.sharedWith.length > 0 && <div class="vp:text-xs">Shared with {s.sharedWith.map((x) => x.name).join(", ")}</div>}
                                            {shareFor?.id == s.id && (
                                                <fieldset class="vp:mt-1 vp:flex vp:flex-col" data-share-panel>
                                                    <legend class="vp:text-xs">Share with people who can read this product</legend>
                                                    {people.length == 0 && <span class="vp:text-xs vp:opacity-70">No people to choose from.</span>}
                                                    {people.map((p) => (
                                                        <label>
                                                            <input
                                                                type="checkbox"
                                                                data-share-person={p.id}
                                                                checked={shareIds.has(p.id)}
                                                                onchange={(e: any) => (e.target.checked ? shareIds.add(p.id) : shareIds.delete(p.id))}
                                                            />{" "}
                                                            {p.name}
                                                        </label>
                                                    ))}
                                                    <button type="button" class="vp:btn vp:btn-xs vp:mt-1" data-share-go disabled={shareIds.size == 0} onclick={shareSet}>
                                                        Share
                                                    </button>
                                                    {shareMsg && (
                                                        <span role="status" data-share-message class="vp:text-xs">
                                                            {shareMsg}
                                                        </span>
                                                    )}
                                                </fieldset>
                                            )}
                                        </li>
                                    ))}
                                </ul>
                            </section>
                        </aside>
                    </div>
                )}
                {obj && runOpen && RunPanel()}
            </div>
        ),
    };
};
