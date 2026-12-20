import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { RepositoryPick } from "@modules/repositories/RepositoryPick";
import { OntologySharedObjectButtons } from "@modules/products/OntologySharedObjects";
import { OntologyBranchBanner, OntologyBranchButtons, type BranchInfo } from "@modules/products/OntologyBranch";

/**
 * Human review of an AI-generated ontology: edit entities, mark them reviewed, certify.
 * The backend rejects changes made on a stale copy (version) and removes certification when content changes.
 */

type Graph = VPTypeProducts.OntologyEntitiesGraph;
type Entity = VPTypeProducts.OntologyEntityNode;

/** Shared context the ontology screen passes to the review components. */
export type OntologyReviewContext = {
    data: Graph | undefined;
    productId: () => string | number;
    /** Data assets of the product, offered as a starting point for a new entity. */
    assets: () => Array<VPTypeProducts.AssetLight>;
    canEdit: () => boolean;
    canCertify: () => boolean;
    /** Replace the ontology shown on screen (after a save), keeping `keepKey` selected. */
    apply: (graph: Graph, keepKey?: string) => void;
    /** Reload from the server (e.g. after someone else changed it). */
    reload: () => void;
    /** Entity being edited: { key } for an existing one, {} for a new one, null when not editing. */
    editing: null | { key?: string };
    /** The branch being edited, or null/undefined when looking at the certified ontology (see OntologyBranch). */
    branch?: null | BranchInfo;
    enterBranch?: (branch: BranchInfo) => void;
    leaveBranch?: () => void;
    setBranch?: (branch: BranchInfo) => void;
    reloadBranch?: () => void;
};

/** In branch mode the ontology and rules are saved to the branch; anything else would touch the live version, so it is refused. */
const scoped = (ctx: OntologyReviewContext, url: string) => {
    if (!ctx.branch) return url;
    const o = $V.api.endpoints.products.ontology;
    if (url == o) return `/products/:id/ontology/branches/${ctx.branch.id}/ontology`;
    if (url == $V.api.endpoints.products.ontologyRules) return `/products/:id/ontology/branches/${ctx.branch.id}/rules`;
    throw { response: { message: "That is not available on a branch. Merge the branch first." } };
};

const ATTRIBUTE_TYPES = ["string", "number", "integer", "decimal", "date", "datetime", "boolean"];

const call = (ctx: OntologyReviewContext, url: string, method: "PUT" | "POST", body: object): Promise<Graph> => {
    try {
        url = scoped(ctx, url);
    } catch (e) {
        return Promise.reject(e);
    }
    return $U.http
        .query<Graph>({ url, method, params: { id: ctx.productId() }, body, background: true })
        .then((res: any) => res?.data ?? res);
};

/** Shows the server's message; on a version conflict also reloads the latest ontology. */
const fail = (ctx: OntologyReviewContext, e: any) => {
    const message = e?.response?.message || $L.l104;
    $U.toast.open({ type: "error", message });
    if (e?.code == 409 && e?.response?.details?.version) ctx.reload();
    return Promise.reject(e);
};

/** Attributes that match no column of their entity's source table (grounded === false). */
const ungroundedOf = (entity?: Entity) => (entity?.attributes ?? []).filter((a) => a.grounded === false);
const ungroundedCount = (graph?: Graph) => (graph?.entities ?? []).reduce((n, e) => n + ungroundedOf(e).length, 0);

const reviewedCount = (graph?: Graph) =>
    (graph?.entities ?? []).filter((e) => e.review?.status && e.review.status != "ai").length;

const shortDate = (d?: VPTypeApp.DateTime | null) =>
    d ? new Date(d as any).toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric" }) : "";

const toPayloadEntity = (e: Entity) => ({
    key: e.key,
    name: e.name,
    type: e.type,
    description: e.description ?? "",
    symbol: e.symbol,
    color: e.color,
    attributes: (e.attributes ?? []).map(({ name, type, description, column, access }) => ({
        name,
        type,
        description,
        column,
        access: access ?? null,
    })),
    access: e.access ?? null,
});

/** Maps a repository column type onto one of the ontology attribute types. */
const toAttributeType = (columnType?: string) => {
    const t = (columnType || "").toLowerCase();
    if (/^(int|integer|bigint|smallint|tinyint)$/.test(t)) return "integer";
    if (/^(decimal|numeric|float|double|real|number)/.test(t)) return "decimal";
    if (t.startsWith("timestamp") || t == "datetime") return "datetime";
    if (t == "date") return "date";
    if (t == "boolean" || t == "bool") return "boolean";
    return "string";
};

/** "customer_orders" → "Customer Orders" */
const toEntityName = (value: string) =>
    value
        .replace(/[_\-.]+/g, " ")
        .replace(/([a-z])([A-Z])/g, "$1 $2")
        .trim()
        .replace(/\s+/g, " ")
        .replace(/\b\w/g, (c) => c.toUpperCase());

/** Technical load columns that make poor business attributes (kept in sync with OntologyAgent.IsTechnicalColumn). */
const isTechnicalColumn = (name: string) =>
    name.startsWith("_") || /ingest|source_file|etl|_load|batch_id|_hash|_rev/i.test(name);

/** Columns of the entity's table not used by any attribute yet, in table order. */
export const remainingColumns = (
    columns: Array<{ name: string; type?: string; label?: string | null }> | null,
    attributes: Array<{ column: string }>,
) => {
    const used = new Set(attributes.map((a) => (a.column || "").toLowerCase()));
    return (columns ?? []).filter((c) => c.name && !used.has(c.name.toLowerCase()) && !isTechnicalColumn(c.name));
};

/** Loads a repository (table, view, file…) with its column definitions. */
const loadRepository = (id: string | number) =>
    $U.http
        .query<VPTypeRepositories.RepositoryCompound>({
            url: $V.api.endpoints.repository.document,
            method: "GET",
            params: { id },
            background: true,
        })
        .then((res: any) => (res?.data ?? res) as VPTypeRepositories.RepositoryCompound);

/* ------------------------------------------------------------------ header bar */

export const OntologyReviewBar: m.ClosureComponent<{ ctx: OntologyReviewContext }> = () => {
    let busy = false,
        // certifying is a sign-off: one click used to certify straight away, without saying what it means
        confirming = false;
    const act = (ctx: OntologyReviewContext, url: string) => {
        busy = true;
        call(ctx, url, "POST", { version: ctx.data?.version ?? 1 })
            .then((graph) => ctx.apply(graph))
            .catch((e) => fail(ctx, e).catch(() => undefined))
            .finally(() => {
                busy = false;
                m.redraw();
            });
    };
    return {
        view: ({ attrs: { ctx } }) => {
            const graph = ctx.data;
            if (!graph) return null;
            const total = graph.entities.length,
                done = reviewedCount(graph),
                certified = graph.certification?.status == "certified",
                allReviewed = total > 0 && done == total,
                ungrounded = ungroundedCount(graph),
                canCertify = allReviewed && ungrounded == 0,
                history = graph.history ?? [];
            return (
                <div class="OntologyReviewBar" data-certified={String(certified)}>
                    {ctx.branch ? (
                        m(OntologyBranchBanner, { ctx })
                    ) : certified ? (
                        <span data-status="certified">
                            <i class="vp:i-[hugeicons--checkmark-badge-01]" />
                            {$L.l816
                                .replace("%by%", graph.certification?.by || "")
                                .replace("%date%", shortDate(graph.certification?.at))}
                        </span>
                    ) : (
                        <span data-status="draft">
                            <i class={$A.icons.ui.sparkleFill} />
                            <b>{$L.l790}</b>
                            <span>{$L.l792.replace("%done%", String(done)).replace("%total%", String(total))}</span>
                            <span data-review-meter>
                                <span style={`width:${total ? (done / total) * 100 : 0}%`} />
                            </span>
                        </span>
                    )}
                    {ungrounded > 0 &&
                        m(FloatingPopper, {
                            options: { mode: "tooltip" },
                            anchor: (
                                <span data-status="ungrounded">
                                    <i class="vp:i-[hugeicons--alert-02]" />
                                    {$L.l832.replace("%count%", String(ungrounded))}
                                </span>
                            ),
                            content: <div class="vp:max-w-64">{$L.l831}</div>,
                        })}
                    {m(OntologyBranchButtons, { ctx })}
                    {m(OntologySharedObjectButtons, { ctx })}
                    {ctx.canEdit() && !ctx.editing && (!ctx.branch || ctx.branch.status == "open") && (
                        <button type="button" class="vp:btn vp:btn-xs" onclick={() => (ctx.editing = {})}>
                            <i class={$A.icons.ui.plus} />
                            {$L.l804}
                        </button>
                    )}
                    {!ctx.branch && ctx.canCertify() && !certified && confirming && (
                        <span data-certify-confirm class="vp:flex vp:items-center vp:gap-2 vp:text-xs">
                            <span class="vp:max-w-96">{$L.l6459.replace("%v%", String(graph.version ?? 1))}</span>
                            <button
                                type="button"
                                class="vp:btn vp:btn-primary vp:btn-xs"
                                disabled={busy}
                                onclick={() => {
                                    confirming = false;
                                    act(ctx, $V.api.endpoints.products.ontologyCertify);
                                }}
                            >
                                {$L.l6460}
                            </button>
                            <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => (confirming = false)}>
                                {$L.l080}
                            </button>
                        </span>
                    )}
                    {!ctx.branch &&
                        ctx.canCertify() &&
                        !(confirming && !certified) &&
                        (certified ? (
                            <button
                                type="button"
                                class="vp:btn vp:btn-xs"
                                disabled={busy}
                                onclick={() => act(ctx, $V.api.endpoints.products.ontologyUncertify)}
                            >
                                {$L.l795}
                            </button>
                        ) : (
                            m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-primary vp:btn-xs"
                                        disabled={busy || !canCertify}
                                        // the button lives in a popper anchor: redraw explicitly so the confirm shows at once
                                        onclick={() => ((confirming = true), m.redraw())}
                                    >
                                        <i
                                            class={
                                                busy ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--checkmark-badge-01]"
                                            }
                                        />
                                        {$L.l793}
                                    </button>
                                ),
                                content: ungrounded > 0 ? $L.l835 : allReviewed ? $L.l793 : $L.l794,
                            })
                        ))}
                    {m(FloatingPopper, {
                        options: { placement: "bottom-end" },
                        anchor: (
                            <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" aria-label={$L.l796}>
                                <i class="vp:i-[hugeicons--clock-01]" />
                            </button>
                        ),
                        content: (
                            <div class="OntologyHistory">
                                <b>{$L.l796}</b>
                                {history.length ? (
                                    <ol>
                                        {history.map((h) => (
                                            <li>
                                                <small>
                                                    {$U.date.local(h.at)} · {h.by}
                                                </small>
                                                <span>{h.summary}</span>
                                            </li>
                                        ))}
                                    </ol>
                                ) : (
                                    <small>{$L.l797}</small>
                                )}
                            </div>
                        ),
                    })}
                </div>
            );
        },
    };
};

/* ------------------------------------------------------------------ per-entity review */

export const OntologyReviewChip: m.ClosureComponent<{ ctx: OntologyReviewContext; entity: Entity }> = () => {
    let busy = false;
    return {
        view: ({ attrs: { ctx, entity } }) => {
            const status = entity.review?.status ?? "ai",
                reviewed = status != "ai",
                label =
                    status == "edited"
                        ? $L.l800.replace("%by%", entity.review?.by || "")
                        : status == "reviewed"
                          ? $L.l799.replace("%by%", entity.review?.by || "")
                          : $L.l798;
            return (
                <div class="OntologyReviewChip" data-status={status}>
                    <span>
                        <i class={reviewed ? "vp:i-[hugeicons--checkmark-circle-02]" : $A.icons.ui.sparkleFill} />
                        {label}
                    </span>
                    {ctx.canEdit() && (!ctx.branch || ctx.branch.status == "open") && (
                        <span class="vp:ml-auto vp:flex vp:gap-1">
                            {status != "edited" && !ctx.branch && (
                                <button
                                    type="button"
                                    class={`vp:btn vp:btn-xs ${reviewed ? "vp:btn-ghost" : "vp:btn-soft vp:btn-success"}`}
                                    disabled={busy || (!reviewed && ungroundedOf(entity).length > 0)}
                                    title={!reviewed && ungroundedOf(entity).length > 0 ? $L.l835 : undefined}
                                    onclick={() => {
                                        busy = true;
                                        call(ctx, $V.api.endpoints.products.ontologyReview, "POST", {
                                            version: ctx.data?.version ?? 1,
                                            keys: [entity.key],
                                            reviewed: !reviewed,
                                        })
                                            .then((graph) => ctx.apply(graph, entity.key))
                                            .catch((e) => fail(ctx, e).catch(() => undefined))
                                            .finally(() => {
                                                busy = false;
                                                m.redraw();
                                            });
                                    }}
                                >
                                    {reviewed ? $L.l802 : $L.l801}
                                </button>
                            )}
                            <button
                                type="button"
                                class="vp:btn vp:btn-xs"
                                onclick={() => (ctx.editing = { key: entity.key })}
                            >
                                <i class={$A.icons.ui.edit} />
                                {$L.l803}
                            </button>
                        </span>
                    )}
                </div>
            );
        },
    };
};

/* ------------------------------------------------------------------ editor */

type DraftLink = {
    id: string;
    dir: "out" | "in";
    other: string;
    label: string;
    description: string;
    /** join columns: `mine` on this entity's table, `theirs` on the other entity's */
    join: Array<{ mine: string; theirs: string; evidence?: string }>;
    /** null: not asked; [] none found; else what the data check returned */
    suggesting?: boolean;
    suggested?: Array<{
        source: string;
        target: string;
        sampled: number;
        matched: number;
        overlap: number;
        strong?: boolean;
    }> | null;
};
type Draft = {
    key: string;
    isNew: boolean;
    name: string;
    type: string;
    description: string;
    attributes: Array<{ name: string; type: string; description: string; column: string; access?: "owners" | null }>;
    links: Array<DraftLink>;
    /** "owners": only the product's owners see this entity's rows */
    access?: "owners" | null;
    /** a new entity's table (Table key), picked under "Start from": the server binds the entity to it */
    table?: string;
};

const makeDraft = (graph: Graph, key?: string): Draft => {
    const entity = key ? graph.entities.find((e) => e.key == key) : undefined;
    if (!entity)
        return {
            key: `new:${$U.random.id()}`,
            isNew: true,
            name: "",
            type: graph.entities[0]?.type ?? "Object",
            description: "",
            attributes: [],
            links: [],
        };
    return {
        key: entity.key,
        isNew: false,
        name: entity.name,
        type: entity.type,
        description: entity.description ?? "",
        attributes: (entity.attributes ?? []).map((a) => ({
            name: a.name,
            type: a.type || "string",
            description: a.description ?? "",
            column: a.column ?? "",
            access: a.access ?? null,
        })),
        access: entity.access ?? null,
        links: graph.edges
            .filter((e) => e.source == entity.key || e.target == entity.key)
            .map((e) => ({
                id: $U.random.id(),
                dir: e.source == entity.key ? "out" : "in",
                other: e.source == entity.key ? e.target : e.source,
                label: e.label,
                description: e.description ?? "",
                join: (e.join ?? []).map((j) =>
                    e.source == entity.key
                        ? { mine: j.source, theirs: j.target }
                        : { mine: j.target, theirs: j.source },
                ),
            })),
    };
};

export const OntologyEntityEditor: m.ClosureComponent<{ ctx: OntologyReviewContext }> = ({ attrs }) => {
    let draft = makeDraft(attrs.ctx.data!, attrs.ctx.editing?.key),
        saving = false,
        confirmDelete = false,
        error = "",
        /** Where a new entity starts from: nothing, one of the product's assets, or a table in a connection. */
        source = "blank" as "blank" | "asset" | "connection",
        sourceAssetId = "",
        sourceLoading = false,
        sourceNote = "",
        /** the picked table's columns: a new entity has no table in the graph yet, so its column pickers use these */
        sourceColumns = null as null | Array<{ name: string; type: string; label: string }>;

    /** Fills the draft's name, description and attributes from a repository's columns. */
    const fillFrom = (repository: { id: string | number; name: string }) => {
        sourceLoading = true;
        sourceNote = "";
        loadRepository(repository.id)
            .then((full) => {
                const name = full?.name || repository.name;
                draft.name = toEntityName(name).slice(0, 80);
                draft.description = full?.note || draft.description;
                const defs = (full?.definitions ?? []).slice().sort((a, b) => (a.ordinal ?? 0) - (b.ordinal ?? 0));
                // each attribute reads the column it was made from; an empty column made the save fail
                // ("Entities[4].Attributes[0].Column required") and left the entity with no data behind it
                draft.table = String(full?.id ?? repository.id);
                sourceColumns = defs.map((d) => ({ name: d.name, type: d.type ?? "", label: "" }));
                draft.attributes = defs.map((d) => ({
                    name: d.name,
                    type: toAttributeType(d.type),
                    description: d.note ?? "",
                    column: d.name,
                }));
                sourceNote = $L.l828.replace("%name%", full?.path || name);
            })
            .catch(() => (sourceNote = $L.l830.replace("%name%", repository.name)))
            .finally(() => {
                sourceLoading = false;
                m.redraw();
            });
    };

    const close = (ctx: OntologyReviewContext) => (ctx.editing = null);

    /** Which columns join this entity to the other one, checked against the data (values that exist on both sides). */
    const suggestJoin = (ctx: OntologyReviewContext, l: DraftLink) => {
        if (draft.isNew) return;
        l.suggesting = true;
        $U.http
            .query<any>({
                url: `/products/${ctx.productId()}/ontology/joins/suggest`,
                params: { source: draft.key, target: l.other },
                background: true,
            } as any)
            .then((res: any) => {
                const list = (Array.isArray(res) ? res : (res?.data ?? [])) as NonNullable<DraftLink["suggested"]>;
                l.suggested = list;
                // the strong matches (almost every value exists on the other side) become the join
                /** pairs are alternatives (OR): only matches on the same column of the other entity combine (origin and dest
                 *  both → iata_code); otherwise the most specific match wins (tail_number over the airline code) */
                const byTarget = new Map<string, typeof list>();
                list.filter((s) => s.strong).forEach((s) =>
                    byTarget.set(s.target, [...(byTarget.get(s.target) ?? []), s]),
                );
                const strong =
                    [...byTarget.values()].sort(
                        (a, b) => Math.max(...b.map((s) => s.sampled)) - Math.max(...a.map((s) => s.sampled)),
                    )[0] ?? [];
                if (strong.length)
                    l.join = strong.map((s) => ({
                        mine: s.source,
                        theirs: s.target,
                        evidence: $L.l5238.replace("%m%", String(s.matched)).replace("%n%", String(s.sampled)),
                    }));
            })
            .catch(() => (l.suggested = []))
            .finally(() => ((l.suggesting = false), m.redraw()));
    };

    const joinEditor = (
        ctx: OntologyReviewContext,
        l: DraftLink,
        mine: VPTypeProducts.OntologyEntityNode["columns"] | null,
        theirs: VPTypeProducts.OntologyEntityNode["columns"] | null,
    ) => {
        if (!mine?.length || !theirs?.length) return null;
        const colSelect = (value: string, list: NonNullable<typeof mine>, set: (v: string) => void) => (
            <select
                class="vp:select vp:min-w-0 vp:flex-1 vp:select-xs"
                value={value}
                onchange={(e: Event) => set((e.target as HTMLSelectElement).value)}
            >
                <option value="" disabled>
                    {$L.l834}
                </option>
                {list.map((c) => (
                    <option value={c.name} title={c.label ?? ""}>
                        {c.name}
                    </option>
                ))}
            </select>
        );
        return (
            <div data-join>
                <span data-join-head>
                    <small>{$L.l5236}</small>
                    {!draft.isNew && (
                        <button
                            type="button"
                            class="vp:btn vp:btn-ghost vp:btn-xs"
                            disabled={l.suggesting}
                            onclick={() => suggestJoin(ctx, l)}
                        >
                            <i class={l.suggesting ? $A.icons.ui.spinnerRing : $A.icons.ui.sparkleFill} />
                            {$L.l5237}
                        </button>
                    )}
                </span>
                {l.join.map((j, i) => (
                    <div data-join-pair>
                        {colSelect(j.mine, mine, (v) => ((j.mine = v), (j.evidence = undefined)))}
                        <b>=</b>
                        {colSelect(j.theirs, theirs, (v) => ((j.theirs = v), (j.evidence = undefined)))}
                        <button
                            type="button"
                            class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                            onclick={() => l.join.splice(i, 1)}
                        >
                            <i class={$A.icons.ui.delete} />
                        </button>
                        {j.evidence && <em data-join-evidence>{j.evidence}</em>}
                    </div>
                ))}
                {l.suggesting && <small data-join-note>{$L.l5242}</small>}
                {!l.suggesting && !l.join.length && (
                    <small data-join-note>{l.suggested && !l.suggested.length ? $L.l5241 : $L.l5239}</small>
                )}
                {/* weaker matches the check found, to pick by hand */}
                {!l.suggesting &&
                    (l.suggested ?? [])
                        .filter((s) => !s.strong && !l.join.some((j) => j.mine == s.source && j.theirs == s.target))
                        .map((s) => (
                            <button
                                type="button"
                                data-join-candidate
                                onclick={() =>
                                    l.join.push({
                                        mine: s.source,
                                        theirs: s.target,
                                        evidence: $L.l5238
                                            .replace("%m%", String(s.matched))
                                            .replace("%n%", String(s.sampled)),
                                    })
                                }
                            >
                                {s.source} = {s.target} ·{" "}
                                {$L.l5238.replace("%m%", String(s.matched)).replace("%n%", String(s.sampled))}
                            </button>
                        ))}
                <button
                    type="button"
                    class="vp:btn vp:w-fit vp:btn-ghost vp:btn-xs"
                    onclick={() => l.join.push({ mine: "", theirs: "" })}
                >
                    <i class={$A.icons.ui.plus} />
                    {$L.l5240}
                </button>
            </div>
        );
    };

    const submit = (ctx: OntologyReviewContext, remove = false) => {
        const graph = ctx.data!;
        const wasCertified = graph.certification?.status == "certified";
        const others = graph.entities.filter((e) => e.key != draft.key).map(toPayloadEntity);
        const keptEdges = graph.edges.filter((e) => e.source != draft.key && e.target != draft.key);
        const original = graph.entities.find((e) => e.key == draft.key);
        const entities = remove
            ? others
            : [
                  ...others,
                  {
                      ...(original ? toPayloadEntity(original) : {}),
                      key: draft.key,
                      name: draft.name,
                      type: draft.type,
                      description: draft.description,
                      access: draft.access ?? null,
                      ...(draft.isNew && draft.table ? { table: draft.table } : {}),
                      attributes: draft.attributes
                          .filter((a) => a.name.trim())
                          .map((a) => ({ ...a, column: a.column || undefined })),
                  },
              ];
        const edges = remove
            ? keptEdges
            : [
                  ...keptEdges,
                  ...draft.links
                      .filter((l) => l.other && l.label.trim())
                      .map((l) => ({
                          source: l.dir == "out" ? draft.key : l.other,
                          target: l.dir == "out" ? l.other : draft.key,
                          label: l.label,
                          description: l.description,
                          join: l.join
                              .filter((j) => j.mine && j.theirs)
                              .map((j) =>
                                  l.dir == "out"
                                      ? { source: j.mine, target: j.theirs }
                                      : { source: j.theirs, target: j.mine },
                              ),
                      })),
              ];
        saving = true;
        error = "";
        call(ctx, $V.api.endpoints.products.ontology, "PUT", { version: graph.version ?? 1, entities, edges })
            .then((saved) => {
                const keep = remove ? undefined : saved.entities.find((e) => e.name.trim() == draft.name.trim())?.key;
                ctx.editing = null;
                ctx.apply(saved, keep);
                $U.toast.open({
                    type: "success",
                    message: wasCertified && saved.certification?.status != "certified" ? $L.l822 : $L.l823,
                });
            })
            .catch((e) => {
                error = e?.response?.message || $L.l104;
                if (e?.code == 409 && e?.response?.details?.version) ctx.reload();
            })
            .finally(() => {
                saving = false;
                m.redraw();
            });
    };

    return {
        view: ({ attrs: { ctx } }) => {
            const graph = ctx.data;
            if (!graph) return null;
            const types = [...new Set(graph.entities.map((e) => e.type).filter(Boolean))],
                attrTypes = [
                    ...new Set([...ATTRIBUTE_TYPES, ...graph.entities.flatMap((e) => e.attributes.map((a) => a.type))]),
                ].filter(Boolean),
                candidates = graph.entities
                    .filter((e) => e.key != draft.key)
                    .sort((a, b) => a.name.localeCompare(b.name)),
                /** Real columns of this entity's table: when present every attribute must point at one. */
                columns = graph.entities.find((e) => e.key == draft.key)?.columns ?? (draft.isNew ? sourceColumns : null),
                columnNames = new Set((columns ?? []).map((c) => c.name)),
                assets = ctx.assets().filter((a) => a.repository),
                canPickConnection = $U.auth.can($A.permissions.connectionsList, $A.scopes.connections);
            return (
                <form
                    class="OntologyEntityEditor"
                    onsubmit={(e: Event) => {
                        e.preventDefault();
                        submit(ctx);
                    }}
                >
                    <fieldset disabled={saving}>
                        {draft.isNew && (
                            <div data-source>
                                <span>{$L.l824}</span>
                                <div class="vp:join vp:w-full" role="radiogroup" aria-label={$L.l824}>
                                    {(
                                        [
                                            ["blank", $L.l825],
                                            ["asset", $L.l159],
                                            ...(canPickConnection ? [["connection", $L.l038]] : []),
                                        ] as Array<[typeof source, string]>
                                    ).map(([value, label]) => (
                                        <button
                                            type="button"
                                            role="radio"
                                            aria-checked={String(source == value)}
                                            class={`vp:join-item vp:btn vp:flex-1 vp:btn-xs ${source == value ? "vp:btn-primary" : ""}`}
                                            onclick={() => {
                                                source = value;
                                                sourceNote = "";
                                                // a blank entity isn't bound to the table picked before
                                                if (value == "blank") (draft.table = undefined), (sourceColumns = null);
                                            }}
                                        >
                                            {label}
                                        </button>
                                    ))}
                                </div>
                                {source == "asset" &&
                                    (assets.length ? (
                                        <select
                                            class="vp:select vp:w-full vp:select-sm"
                                            aria-label={$L.l826}
                                            disabled={sourceLoading}
                                            value={sourceAssetId}
                                            onchange={(e: Event) => {
                                                sourceAssetId = (e.target as HTMLSelectElement).value;
                                                const asset = assets.find((a) => String(a.id) == sourceAssetId);
                                                asset?.repository && fillFrom(asset.repository);
                                            }}
                                        >
                                            <option value="" disabled>
                                                {$L.l826}
                                            </option>
                                            {assets.map((a) => (
                                                <option value={String(a.id)}>
                                                    {a.name}
                                                    {a.repository?.name && a.repository.name != a.name
                                                        ? ` · ${a.repository.name}`
                                                        : ""}
                                                </option>
                                            ))}
                                        </select>
                                    ) : (
                                        <small data-source-note>{$L.l829}</small>
                                    ))}
                                {/* a scanned table that isn't one of the product's assets yet: pick it from its connection */}
                                {source == "asset" && canPickConnection && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:w-fit vp:btn-ghost vp:btn-xs"
                                        data-source-other-table
                                        onclick={() => {
                                            source = "connection";
                                            sourceNote = "";
                                        }}
                                    >
                                        <i class={$A.icons.ui.library} />
                                        {$L.l6503}
                                    </button>
                                )}
                                {source == "connection" &&
                                    m(RepositoryPick, {
                                        anchor: (
                                            <button
                                                type="button"
                                                class="vp:btn vp:w-full vp:btn-sm"
                                                disabled={sourceLoading}
                                            >
                                                <i class={$A.icons.ui.library} />
                                                {$L.l827}
                                            </button>
                                        ),
                                        onclick: (repository, { isFoundation }) => {
                                            if (isFoundation) {
                                                fillFrom(repository);
                                                return true;
                                            }
                                        },
                                        onPick: (_connection, close) => close(),
                                    })}
                                {sourceLoading ? (
                                    <small data-source-note>
                                        <i class={$A.icons.ui.spinnerRing} />
                                    </small>
                                ) : (
                                    sourceNote && <small data-source-note>{sourceNote}</small>
                                )}
                            </div>
                        )}
                        <label>
                            <span>{$L.l806}</span>
                            <input
                                class="vp:input vp:w-full vp:input-sm"
                                required
                                maxlength={80}
                                value={draft.name}
                                oninput={(e: InputEvent) => (draft.name = (e.target as HTMLInputElement).value)}
                            />
                        </label>
                        <label>
                            <span>{$L.l807}</span>
                            <input
                                class="vp:input vp:w-full vp:input-sm"
                                list="ontology-entity-types"
                                value={draft.type}
                                oninput={(e: InputEvent) => (draft.type = (e.target as HTMLInputElement).value)}
                            />
                            <datalist id="ontology-entity-types">
                                {types.map((t) => (
                                    <option value={t} />
                                ))}
                            </datalist>
                        </label>
                        <label>
                            <span>{$L.l808}</span>
                            <textarea
                                class="vp:textarea vp:w-full vp:textarea-sm"
                                rows={3}
                                value={draft.description}
                                oninput={(e: InputEvent) =>
                                    (draft.description = (e.target as HTMLTextAreaElement).value)
                                }
                            />
                        </label>

                        {/* Attributes */}
                        <strong>
                            {$L.l683}
                            <small>{draft.attributes.length}</small>
                        </strong>
                        <ol data-rows>
                            {draft.attributes.map((a, i) => (
                                <li>
                                    <div class="vp:join vp:w-full">
                                        <input
                                            class="vp:join-item vp:input vp:flex-2 vp:input-sm"
                                            placeholder={$L.l810}
                                            aria-label={$L.l810}
                                            value={a.name}
                                            oninput={(e: InputEvent) => (a.name = (e.target as HTMLInputElement).value)}
                                        />
                                        <select
                                            class="vp:join-item vp:select vp:flex-1 vp:select-sm"
                                            aria-label={$L.l807}
                                            value={a.type}
                                            onchange={(e: Event) => (a.type = (e.target as HTMLSelectElement).value)}
                                        >
                                            {attrTypes.map((t) => (
                                                <option value={t}>{t}</option>
                                            ))}
                                        </select>
                                        {/* who sees the values: everyone, or the product's owners only */}
                                        <button
                                            type="button"
                                            class={`vp:join-item vp:btn vp:btn-square vp:btn-sm ${a.access == "owners" ? "vp:btn-soft vp:btn-warning" : ""}`}
                                            title={a.access == "owners" ? $L.l5280 : $L.l5281}
                                            aria-label={a.access == "owners" ? $L.l5280 : $L.l5281}
                                            aria-pressed={String(a.access == "owners")}
                                            data-attribute-access
                                            onclick={() => (a.access = a.access == "owners" ? null : "owners")}
                                        >
                                            <i
                                                class={
                                                    a.access == "owners"
                                                        ? "vp:i-[hugeicons--square-lock-02]"
                                                        : "vp:i-[hugeicons--square-unlock-02]"
                                                }
                                            />
                                        </button>
                                        <button
                                            type="button"
                                            class="vp:join-item vp:btn vp:btn-square vp:btn-sm"
                                            aria-label={$L.l045}
                                            onclick={() => draft.attributes.splice(i, 1)}
                                        >
                                            <i class={$A.icons.ui.delete} />
                                        </button>
                                    </div>
                                    {columns && (
                                        <select
                                            class={`vp:select vp:w-full vp:select-xs ${columnNames.has(a.column) ? "" : "vp:select-warning"}`}
                                            aria-label={$L.l833}
                                            data-attribute-column
                                            value={columnNames.has(a.column) ? a.column : ""}
                                            onchange={(e: Event) => {
                                                a.column = (e.target as HTMLSelectElement).value;
                                                const picked = columns.find((c) => c.name == a.column);
                                                if (picked && !a.name.trim())
                                                    a.name = picked.label || toEntityName(picked.name);
                                                if (picked?.type) a.type = toAttributeType(picked.type);
                                            }}
                                        >
                                            <option value="" disabled>
                                                {$L.l834}
                                            </option>
                                            {columns.map((c) => (
                                                <option value={c.name}>
                                                    {c.name}
                                                    {c.label ? ` · ${c.label}` : ""}
                                                </option>
                                            ))}
                                        </select>
                                    )}
                                    <input
                                        class="vp:input vp:w-full vp:input-xs"
                                        placeholder={$L.l808}
                                        aria-label={$L.l808}
                                        value={a.description}
                                        oninput={(e: InputEvent) =>
                                            (a.description = (e.target as HTMLInputElement).value)
                                        }
                                    />
                                </li>
                            ))}
                        </ol>
                        <button
                            type="button"
                            class="vp:btn vp:btn-ghost vp:btn-xs"
                            onclick={() =>
                                draft.attributes.push({ name: "", type: "string", description: "", column: "" })
                            }
                        >
                            <i class={$A.icons.ui.plus} />
                            {$L.l809}
                        </button>
                        {(() => {
                            const rest = remainingColumns(columns, draft.attributes);
                            return (
                                rest.length > 0 && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-xs"
                                        title={$L.l5292}
                                        data-add-remaining
                                        onclick={() => {
                                            const names = new Set(draft.attributes.map((a) => a.name.trim().toLowerCase()));
                                            for (const c of rest) {
                                                let name = c.label || toEntityName(c.name);
                                                if (names.has(name.toLowerCase())) name = `${name} (${c.name})`;
                                                names.add(name.toLowerCase());
                                                draft.attributes.push({
                                                    name,
                                                    type: toAttributeType(c.type),
                                                    description: "",
                                                    column: c.name,
                                                });
                                            }
                                        }}
                                    >
                                        <i class="vp:i-[hugeicons--grid-table]" />
                                        {$L.l5291}
                                        <small>{rest.length}</small>
                                    </button>
                                )
                            );
                        })()}

                        {/* Who sees the entity's rows */}
                        <label class="vp:flex vp:items-center vp:gap-2 vp:text-xs" data-entity-access>
                            <input
                                type="checkbox"
                                class="vp:checkbox vp:checkbox-sm"
                                checked={draft.access == "owners"}
                                onchange={(e: Event) =>
                                    (draft.access = (e.target as HTMLInputElement).checked ? "owners" : null)
                                }
                            />
                            <i class="vp:i-[hugeicons--square-lock-02]" />
                            {$L.l5279}
                        </label>

                        {/* Relationships */}
                        <strong>
                            {$L.l444}
                            <small>{draft.links.length}</small>
                        </strong>
                        <ol data-rows>
                            {draft.links.map((l, i) => (
                                <li>
                                    <div class="vp:join vp:w-full">
                                        <button
                                            type="button"
                                            class="vp:join-item vp:btn vp:btn-square vp:btn-sm"
                                            title={l.dir == "out" ? $L.l819 : $L.l820}
                                            aria-label={l.dir == "out" ? $L.l819 : $L.l820}
                                            onclick={() => (l.dir = l.dir == "out" ? "in" : "out")}
                                        >
                                            <i
                                                class={
                                                    l.dir == "out"
                                                        ? $A.icons.ui.arrowRight
                                                        : "vp:i-[hugeicons--arrow-left-02]"
                                                }
                                            />
                                        </button>
                                        <input
                                            class="vp:join-item vp:input vp:flex-1 vp:input-sm"
                                            placeholder={$L.l812}
                                            aria-label={$L.l812}
                                            value={l.label}
                                            oninput={(e: InputEvent) =>
                                                (l.label = (e.target as HTMLInputElement).value)
                                            }
                                        />
                                        <button
                                            type="button"
                                            class="vp:join-item vp:btn vp:btn-square vp:btn-sm"
                                            onclick={() => draft.links.splice(i, 1)}
                                        >
                                            <i class={$A.icons.ui.delete} />
                                        </button>
                                    </div>
                                    <select
                                        class="vp:select vp:w-full vp:select-xs"
                                        aria-label={$L.l813}
                                        value={l.other}
                                        onchange={(e: Event) => (l.other = (e.target as HTMLSelectElement).value)}
                                    >
                                        <option value="" disabled>
                                            {$L.l813}
                                        </option>
                                        {candidates.map((c) => (
                                            <option value={c.key}>{c.name}</option>
                                        ))}
                                    </select>
                                    {l.other &&
                                        joinEditor(
                                            ctx,
                                            l,
                                            columns,
                                            graph.entities.find((e) => e.key == l.other)?.columns ?? null,
                                        )}
                                </li>
                            ))}
                        </ol>
                        <button
                            type="button"
                            class="vp:btn vp:btn-ghost vp:btn-xs"
                            disabled={!candidates.length}
                            onclick={() =>
                                draft.links.push({
                                    id: $U.random.id(),
                                    dir: "out",
                                    other: "",
                                    label: "",
                                    description: "",
                                    join: [],
                                })
                            }
                        >
                            <i class={$A.icons.ui.plus} />
                            {$L.l811}
                        </button>

                        {error && (
                            <p role="alert" data-error>
                                {error}
                            </p>
                        )}

                        <div data-actions>
                            <button
                                type="submit"
                                class="vp:btn vp:btn-primary vp:btn-sm"
                                disabled={
                                    !draft.name.trim() ||
                                    (!!columns &&
                                        draft.attributes.some((a) => a.name.trim() && !columnNames.has(a.column)))
                                }
                                title={
                                    columns && draft.attributes.some((a) => a.name.trim() && !columnNames.has(a.column))
                                        ? $L.l835
                                        : undefined
                                }
                            >
                                <i class={saving ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                {$L.l814}
                            </button>
                            <button type="button" class="vp:btn vp:btn-sm" onclick={() => close(ctx)}>
                                {$L.l815}
                            </button>
                            {!draft.isNew && (
                                <button
                                    type="button"
                                    class="vp:btn vp:ml-auto vp:btn-ghost vp:text-error vp:btn-sm"
                                    onclick={() => (confirmDelete ? submit(ctx, true) : (confirmDelete = true))}
                                >
                                    <i class={$A.icons.ui.delete} />
                                    {confirmDelete ? $L.l821.replace("%name%", draft.name) : $L.l805}
                                </button>
                            )}
                        </div>
                    </fieldset>
                </form>
            );
        },
    };
};
