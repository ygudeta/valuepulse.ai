import m from "mithril";
import { $U } from "@core/utilities";
import type { OntologyReviewContext } from "@modules/products/OntologyReview";

/**
 * Shared business objects: an owner says that an entity in this product and an entity in another product are the same
 * thing, matched on a key column on each side. The match is previewed first (rows, distinct keys, match rate, unmatched
 * examples); only then can it be saved. A link never gives anyone access: PulseIQ asks each product as the person asking.
 */

type SideView = { productId: number | null; productName: string; entityName: string; keyColumn: string };
type Link = { id: number; name: string; owner: string; createdAt: string; lastPreviewAt?: string; lastMatchRate?: number; sides: Array<SideView> };
type Column = { name: string; type: string };
type EntityInfo = { id: string; name: string; tables: Array<{ name: string; columns: Array<Column> }> };
type Pick = { productId: number | null; entityId: string; keyIndex: number; entities: Array<EntityInfo>; loading: boolean };
type PreviewSide = {
    productId: number;
    productName: string;
    entityName: string;
    keyColumn: string;
    rows: number;
    distinctKeys: number;
    matchedKeys: number;
    unmatchedKeys: number;
    matchRate: number;
    duplicateKeys: number;
    truncated: boolean;
    unmatchedExamples: Array<string>;
};
type Preview = { matchRate: number; matchedKeys: number; sides: Array<PreviewSide>; warnings: Array<string>; limit: number; previewToken: string };

const api = <T,>(url: string, method: "GET" | "POST" = "GET", body?: object): Promise<T> =>
    $U.http.query<T>({ url, method, body, background: true } as any).then((r: any) => (r?.data ?? r) as T);
const reason = (e: any) => e?.response?.message || "Something went wrong. Try again.";
const pct = (n?: number | null) => (n == null ? "" : `${Math.round(n * 1000) / 10}%`);

const keys = (e?: EntityInfo) => (e ? e.tables.flatMap((t) => t.columns.map((c) => ({ table: t.name, column: c.name, many: e.tables.length > 1 }))) : []);

export const OntologySharedObjectButtons: m.ClosureComponent<{ ctx: OntologyReviewContext }> = () => ({
    view: ({ attrs: { ctx } }) =>
        !ctx.branch && (
            <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" data-shared-objects onclick={() => $U.dialog.open(SharedObjectsDialog, { ctx })}>
                <i class="vp:i-[hugeicons--link-03]" />
                Shared objects
            </button>
        ),
});

/* ------------------------------------------------------------------ list */

const SharedObjectsDialog: m.ClosureComponent<VPTypeApp.DialogAttributes & { ctx: OntologyReviewContext }> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "large";
    let links: Array<Link> | null = null,
        error = "";
    const load = () =>
        api<Array<Link>>(`/products/${attrs.ctx.productId()}/shared-objects`)
            .then((l) => (links = l))
            .catch((e) => (error = reason(e)))
            .finally(() => m.redraw());
    load();
    return {
        view: () => (
            <div class="vp:flex vp:flex-col vp:gap-3 vp:p-4" data-shared-objects-dialog>
                <h2 class="vp:text-lg vp:font-semibold">Shared objects</h2>
                <p class="vp:text-sm">
                    A shared object says that entities in different data products are the same business object, matched on a key. PulseIQ can then answer one
                    question across them, asking each product as the person asking. A link gives nobody access.
                </p>
                {error && (
                    <p role="alert" class="vp:text-error vp:text-sm">
                        {error}
                    </p>
                )}
                {links == null && !error && <p class="vp:text-sm">Loading…</p>}
                {links && links.length == 0 && <p class="vp:text-sm" data-shared-empty>No shared objects on this data product yet.</p>}
                {!!links?.length && (
                    <table class="vp:table vp:table-sm" data-shared-list>
                        <caption class="vp:sr-only">Shared objects on this data product</caption>
                        <thead>
                            <tr>
                                <th scope="col">Name</th>
                                <th scope="col">Linked entities and keys</th>
                                <th scope="col">Owner</th>
                                <th scope="col">Saved</th>
                                <th scope="col">Last preview match</th>
                            </tr>
                        </thead>
                        <tbody>
                            {links.map((l) => (
                                <tr key={l.id} data-shared-link={l.name}>
                                    <td>{l.name}</td>
                                    <td>
                                        {l.sides.map((s) => (
                                            <div>
                                                {s.productName}
                                                {s.entityName && (
                                                    <>
                                                        {" · "}
                                                        {s.entityName} on <code>{s.keyColumn}</code>
                                                    </>
                                                )}
                                            </div>
                                        ))}
                                    </td>
                                    <td>{l.owner}</td>
                                    <td>{new Date(l.createdAt).toLocaleDateString()}</td>
                                    <td data-shared-rate>{pct(l.lastMatchRate)}</td>
                                </tr>
                            ))}
                        </tbody>
                    </table>
                )}
                <div class="vp:flex vp:justify-end vp:gap-2">
                    <button type="button" class="vp:btn vp:btn-sm" onclick={() => $U.dialog.close(attrs)}>
                        Close
                    </button>
                    {attrs.ctx.canEdit() && (
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            data-shared-link-start
                            onclick={() => $U.dialog.open(LinkDialog, { ctx: attrs.ctx, onSaved: load })}
                        >
                            Link to another product's entity
                        </button>
                    )}
                </div>
            </div>
        ),
    };
};

/* ------------------------------------------------------------------ link: pick, preview, save */

const LinkDialog: m.ClosureComponent<VPTypeApp.DialogAttributes & { ctx: OntologyReviewContext; onSaved: () => void }> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "large";
    const here = Number(attrs.ctx.productId());
    const left: Pick = { productId: here, entityId: "", keyIndex: -1, entities: [], loading: true };
    const right: Pick = { productId: null, entityId: "", keyIndex: -1, entities: [], loading: false };
    let products: Array<{ id: number; name: string }> = [],
        preview: Preview | null = null,
        name = "",
        busy = false,
        error = "";

    const loadEntities = (side: Pick) => {
        side.loading = true;
        side.entities = [];
        side.entityId = "";
        side.keyIndex = -1;
        api<Array<EntityInfo>>(`/shared-objects/products/${side.productId}/entities`)
            .then((e) => (side.entities = e))
            .catch((e) => (error = reason(e)))
            .finally(() => ((side.loading = false), m.redraw()));
    };
    loadEntities(left);
    api<Array<{ id: number; name: string }>>("/shared-objects/products")
        .then((p) => (products = p))
        .catch((e) => (error = reason(e)))
        .finally(() => m.redraw());

    // changing anything after a preview makes that preview stale: Save is off again until Preview match has run on the new pair
    const changed = () => ((preview = null), (error = ""));
    const entityOf = (s: Pick) => s.entities.find((e) => e.id == s.entityId);
    const input = (s: Pick) => {
        const k = keys(entityOf(s))[s.keyIndex];
        return { productId: s.productId, entityId: s.entityId, table: k?.table, keyColumn: k?.column };
    };
    const ready = () => !!left.productId && !!right.productId && left.keyIndex >= 0 && right.keyIndex >= 0;

    const sideForm = (title: string, s: Pick, productPicker: boolean) => (
        <fieldset class="vp:flex vp:flex-col vp:gap-2 vp:border vp:rounded vp:p-3" data-link-side={title}>
            <legend class="vp:px-1 vp:text-sm vp:font-semibold">{title}</legend>
            {productPicker ? (
                <label class="vp:flex vp:flex-col vp:gap-1 vp:text-sm">
                    Data product
                    <select
                        class="vp:select vp:select-sm"
                        data-link-product
                        value={s.productId ?? ""}
                        onchange={(e: Event) => {
                            s.productId = Number((e.target as HTMLSelectElement).value) || null;
                            changed();
                            if (s.productId) loadEntities(s);
                        }}
                    >
                        <option value="">Choose a data product</option>
                        {products
                            .filter((p) => p.id != here)
                            .map((p) => (
                                <option value={p.id} selected={s.productId == p.id}>
                                    {p.name}
                                </option>
                            ))}
                    </select>
                </label>
            ) : (
                <p class="vp:text-sm">
                    <b>This data product</b>
                </p>
            )}
            <label class="vp:flex vp:flex-col vp:gap-1 vp:text-sm">
                Entity
                <select
                    class="vp:select vp:select-sm"
                    data-link-entity
                    disabled={!s.productId || s.loading}
                    onchange={(e: Event) => {
                        s.entityId = (e.target as HTMLSelectElement).value;
                        s.keyIndex = -1;
                        changed();
                    }}
                >
                    <option value="">{s.loading ? "Loading…" : "Choose an entity"}</option>
                    {s.entities.map((e) => (
                        <option value={e.id} selected={s.entityId == e.id}>
                            {e.name}
                        </option>
                    ))}
                </select>
            </label>
            <label class="vp:flex vp:flex-col vp:gap-1 vp:text-sm">
                Key column
                <select
                    class="vp:select vp:select-sm"
                    data-link-key
                    disabled={!s.entityId}
                    onchange={(e: Event) => {
                        s.keyIndex = Number((e.target as HTMLSelectElement).value);
                        changed();
                    }}
                >
                    <option value="-1">Choose the key column</option>
                    {keys(entityOf(s)).map((k, i) => (
                        <option value={i} selected={s.keyIndex == i}>
                            {k.many ? `${k.column} (${k.table})` : k.column}
                        </option>
                    ))}
                </select>
            </label>
        </fieldset>
    );

    return {
        view: () => (
            <form
                class="vp:flex vp:flex-col vp:gap-3 vp:p-4"
                data-link-dialog
                onsubmit={(e: Event) => {
                    e.preventDefault();
                    if (!preview || !name.trim()) return;
                    busy = true;
                    error = "";
                    api("/shared-objects", "POST", { name, sides: [input(left), input(right)], previewToken: preview.previewToken })
                        .then(() => {
                            $U.dialog.close(attrs);
                            attrs.onSaved();
                        })
                        .catch((err) => (error = reason(err)))
                        .finally(() => ((busy = false), m.redraw()));
                }}
            >
                <h2 class="vp:text-lg vp:font-semibold">Link to another product's entity</h2>
                <p class="vp:text-sm">Pick the two entities that are the same business object and the key that matches them. Preview the match before you save.</p>
                <div class="vp:grid vp:gap-3 vp:md:grid-cols-2">
                    {sideForm("This data product", left, false)}
                    {sideForm("Other data product", right, true)}
                </div>
                <div class="vp:flex vp:gap-2">
                    <button
                        type="button"
                        class="vp:btn vp:btn-sm"
                        data-link-preview
                        disabled={busy || !ready()}
                        onclick={() => {
                            busy = true;
                            error = "";
                            preview = null;
                            api<Preview>("/shared-objects/preview", "POST", { sides: [input(left), input(right)] })
                                .then((p) => (preview = p))
                                .catch((err) => (error = reason(err)))
                                .finally(() => ((busy = false), m.redraw()));
                        }}
                    >
                        Preview match
                    </button>
                </div>
                {error && (
                    <p role="alert" class="vp:text-error vp:text-sm" data-link-error>
                        {error}
                    </p>
                )}
                <div aria-live="polite" data-link-preview-result>
                    {preview && (
                        <div class="vp:flex vp:flex-col vp:gap-2">
                            <p class="vp:text-sm">
                                <b data-preview-rate>Match rate {pct(preview.matchRate)}</b> · {preview.matchedKeys.toLocaleString()} keys match on both sides
                            </p>
                            <table class="vp:table vp:table-sm">
                                <caption class="vp:sr-only">Match preview, one row per product</caption>
                                <thead>
                                    <tr>
                                        <th scope="col">Data product</th>
                                        <th scope="col">Rows</th>
                                        <th scope="col">Distinct keys</th>
                                        <th scope="col">Unmatched keys</th>
                                        <th scope="col">Match rate</th>
                                        <th scope="col">Unmatched examples</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {preview.sides.map((s) => (
                                        <tr data-preview-side={s.productName}>
                                            <th scope="row">
                                                {s.productName}
                                                <small class="vp:block">
                                                    {s.entityName} · <code>{s.keyColumn}</code>
                                                </small>
                                            </th>
                                            <td data-rows>{s.rows.toLocaleString()}</td>
                                            <td data-distinct>{s.distinctKeys.toLocaleString()}</td>
                                            <td data-unmatched>{s.unmatchedKeys.toLocaleString()}</td>
                                            <td data-rate>{pct(s.matchRate)}</td>
                                            <td data-examples>{s.unmatchedExamples.join(", ") || "none"}</td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                            {preview.warnings.map((w) => (
                                <p class="vp:text-sm vp:text-warning" data-preview-warning role="note">
                                    <i class="vp:i-[hugeicons--alert-02]" /> {w}
                                </p>
                            ))}
                        </div>
                    )}
                </div>
                <label class="vp:flex vp:flex-col vp:gap-1 vp:text-sm">
                    Name of the shared object
                    <input
                        class="vp:input vp:input-sm vp:w-full"
                        data-link-name
                        value={name}
                        maxlength={200}
                        placeholder="For example: Customer"
                        oninput={(e: Event) => (name = (e.target as HTMLInputElement).value)}
                    />
                </label>
                <div class="vp:flex vp:justify-end vp:gap-2">
                    <button type="button" class="vp:btn vp:btn-sm" onclick={() => $U.dialog.close(attrs)}>
                        Cancel
                    </button>
                    <button type="submit" class="vp:btn vp:btn-primary vp:btn-sm" data-link-save disabled={busy || !preview || !name.trim()}>
                        Save shared object
                    </button>
                </div>
            </form>
        ),
    };
};
