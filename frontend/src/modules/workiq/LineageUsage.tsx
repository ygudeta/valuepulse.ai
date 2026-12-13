import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { DialogControls } from "@elements/DialogControls";
import { FloatingPopper } from "@elements/FloatingPopper";
import { WorkIq } from "@modules/workiq/workiq";

const icon = (k: string) =>
    k == "dashboard"
        ? "vp:i-[solar--chart-square-bold-duotone] vp:text-secondary"
        : k == "wiki"
          ? "vp:i-[solar--book-bookmark-bold-duotone] vp:text-success"
          : k == "saved_view" || k == "saved_table"
            ? "vp:i-[solar--database-bold-duotone] vp:text-info"
            : `${WorkIq.kindIcon[k as WorkIq.Kind] ?? "vp:i-[solar--document-bold-duotone]"}`;

/**
 * Lineage view › "Built on this": WorkIQ documents, wiki pages and PulseBI dashboards made from a data product, asset
 * or table. The server only returns what the viewer can open, so the count never reveals private work.
 */
export const LineageUsage: m.ClosureComponent<{ kind: "product" | "table"; id: string }> = ({ attrs }) => {
    let key = "",
        items: Array<WorkIq.UsageItem> | null = null;
    const load = (kind: "product" | "table", id: string) => {
        if (`${kind}:${id}` == key) return;
        key = `${kind}:${id}`;
        items = null;
        WorkIq.api
            .usage(kind, id)
            .then((r) => (items = r))
            .catch(() => (items = []))
            .finally(() => m.redraw());
    };
    load(attrs.kind, attrs.id);
    const how = (i: WorkIq.UsageItem) =>
        i.kind == "dashboard"
            ? $L.l2460
            : i.kind == "wiki"
              ? `${$L.l2461} · ${$L.l2462}`
              : i.kind.startsWith("saved_")
                ? `${$L.l2516} ${i.kind == "saved_view" ? "view" : "table"}`
                : i.how == "research"
                  ? $L.l2451
                  : i.how == "dataset"
                    ? $L.l2452
                    : $L.l2453;
    return {
        onupdate: ({ attrs }) => load(attrs.kind, attrs.id),
        view: () =>
            m(FloatingPopper, {
                options: { placement: "bottom-end" },
                anchor: (
                    <button type="button" class="vp:btn vp:btn-sm" data-lineage-usage>
                        <i class="vp:i-[solar--documents-bold-duotone]" />
                        {$L.l2454}
                        <span class="vp:badge vp:badge-sm">{items ? items.length : "…"}</span>
                    </button>
                ),
                content: (close: () => void) => (
                    <div data-lineage-usage-list>
                        <p>{$L.l2455}</p>
                        {!items ? (
                            <div class="vp:h-16 vp:skeleton" />
                        ) : !items.length ? (
                            <small class="vp:opacity-60">{$L.l2456}</small>
                        ) : (
                            items.map((i) => (
                                <a onclick={() => (close(), WorkIq.openRoute(i.route))}>
                                    <i class={icon(i.kind)} />
                                    <span class="vp:grid vp:min-w-0 vp:grow">
                                        <b class="vp:truncate">{i.name}</b>
                                        <small>
                                            {how(i)}
                                            {i.via ? ` · ${$L.l2457} ${i.via}` : ""}
                                            {i.owner ? ` · ${i.owner}` : ""}
                                        </small>
                                    </span>
                                </a>
                            ))
                        )}
                    </div>
                ),
            }),
    };
};

/** Opens the lineage view of a source: a warehouse table (Explorer's "Save to WorkIQ"), or a data product. */
export const openSourceLineage = async (s: WorkIq.SourceItem): Promise<void> => {
    if (s.kind != "table") return openProductLineage(s.id);
    const [{ RepositoryLineage }, r] = await Promise.all([
        import("@modules/repositories/RepositoryLineage"),
        $U.http.query<any>({ method: "GET", url: "/repository/:id", params: { id: s.id } }),
    ]);
    $U.dialog.open(RepositoryLineage, { source: { from: "repository", entity: r?.data ?? r } } as any);
};

/** The asset of a 360 that holds one of these tables (bare or schema-qualified names), in the tables' order. */
export const assetForTables = (product: any, tables?: Array<string>) => {
    const bare = (name?: string) => (name ?? "").split(".").pop()!.toLowerCase();
    if (product?.kit != "360") return undefined;
    for (const table of tables ?? []) {
        const asset = (product.assets ?? []).find(
            (a: any) => a?.repository?.id != null && [a.repository.name, a.repository.path, a.name].some((n) => bare(n) == bare(table)),
        );
        if (asset) return asset;
    }
    return undefined;
};

/**
 * Opens the lineage view of a data product. A 360 lets you choose its asset there; given the tables a number was read
 * from, it opens straight on the first of them that one of its assets holds.
 */
export const openProductLineage = async (productId: string, tables?: Array<string>) => {
    const [{ RepositoryLineage }, r] = await Promise.all([
        import("@modules/repositories/RepositoryLineage"),
        $U.http.query<any>({ method: "GET", url: "/products/:id", params: { id: productId } }),
    ]);
    const product = r?.data ?? r,
        asset = assetForTables(product, tables);
    if (asset) return openSourceLineage({ kind: "table", id: asset.repository.id } as WorkIq.SourceItem);
    $U.dialog.open(RepositoryLineage, { source: { from: "product", entity: product } } as any);
};

interface LineageSourcePicker extends VPTypeApp.DialogAttributes {
    sources: Array<WorkIq.SourceItem>;
}

/** "Trace lineage from": the data products and assets a file, page or dashboard was built from. */
export const LineageSourcePicker: m.ClosureComponent<LineageSourcePicker> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "small";
    const sorted = [...attrs.sources].sort((a, b) =>
        a.kind == b.kind ? a.name.localeCompare(b.name) : a.kind == "asset" ? -1 : 1,
    );
    return {
        view: () => (
            <article data-lineage-picker>
                <header>
                    <h3 class="vp:text-xl">{$L.l2471}</h3>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div>
                    <p>{$L.l2472}</p>
                    {sorted.map((s) => (
                        <button type="button" onclick={() => ($U.dialog.close(attrs), openSourceLineage(s))}>
                            {s.kind == "table" && s.platformImage ? (
                                <img src={s.platformImage} class="vp:size-5 vp:object-contain" />
                            ) : (
                                <i
                                    class={
                                        s.kind == "360"
                                            ? "vp:i-[solar--box-bold-duotone]"
                                            : "vp:i-[solar--database-bold-duotone]"
                                    }
                                />
                            )}
                            <span class="vp:grow vp:text-left">{s.name}</span>
                            <small>
                                {s.kind == "360" ? "360" : s.kind == "table" ? (s.platformLabel ?? "table") : $L.l2473}
                            </small>
                        </button>
                    ))}
                </div>
            </article>
        ),
    };
};
