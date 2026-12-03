import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

/**
 * Where an ontology's data is read: the source's own compute (compute pushdown, the default) or a composable engine
 * (Trino, Spark, DuckDB) reading the same tables through an Iceberg REST catalog. The choice is per product and per
 * browser, and applies to the Data and Graph tabs and to questions asked on the graph.
 */
type Engine = { key: string; name: string; type: string; catalog: string };

const memo = (productId: string | number) => `vp.ontology.engine.${productId}`;
const lists = new Map<string, { list: Array<Engine>; loading: boolean }>();

export const ontologyEngine = {
    /** the engine key, or "" for compute pushdown */
    get: (productId: string | number): string => {
        try {
            return localStorage.getItem(memo(productId)) || "";
        } catch {
            return "";
        }
    },
    set: (productId: string | number, key: string) => {
        try {
            key ? localStorage.setItem(memo(productId), key) : localStorage.removeItem(memo(productId));
        } catch {
            /* private mode: the choice lasts for this page only */
        }
    },
    /** request params: nothing for pushdown, so the source stays the default everywhere */
    params: (productId: string | number) => {
        const key = ontologyEngine.get(productId);
        return key ? { engine: key } : {};
    },
};

const engineLogo = (t?: string) =>
    t == "trino"
        ? "/images/platforms/engine_trino.svg"
        : t == "spark"
          ? "/images/platforms/engine_spark.svg"
          : t == "duckdb"
            ? "/images/platforms/engine_duckdb.svg"
            : undefined;

/** The header chip: "Compute pushdown ▾" or the engine in use. Hidden when no engine can read this product's data. */
export const OntologyEngineChip: m.Component<{ productId: string | number; onChange: (key: string) => void }> = {
    view: ({ attrs: { productId, onChange } }) => {
        const id = String(productId);
        let entry = lists.get(id);
        if (!entry) {
            lists.set(id, (entry = { list: [], loading: true }));
            $U.http
                .query<Array<Engine>>({ url: `/products/${id}/ontology/engines`, background: true } as any)
                .then((res: any) => (entry!.list = Array.isArray(res) ? res : (res?.data ?? [])))
                .catch(() => (entry!.list = []))
                .finally(() => ((entry!.loading = false), m.redraw()));
        }
        if (!entry.list.length) return null;
        const chosen = ontologyEngine.get(id),
            cur = entry.list.find((e) => e.key == chosen),
            pick = (key: string, close?: () => void) => {
                close?.();
                if (key == (cur?.key ?? "")) return;
                ontologyEngine.set(id, key);
                onChange(key);
            };
        return m(FloatingPopper, {
            options: { placement: "bottom-end", arrow: true, trigger: "click" },
            anchor: (
                <button
                    type="button"
                    class="vp:btn vp:btn-sm"
                    data-engine-chip
                    data-engine={cur ? cur.type : "pushdown"}
                    title={$L.l5228}
                >
                    {cur ? (
                        <img src={engineLogo(cur.type)} alt="" />
                    ) : (
                        <i class="vp:i-[solar--server-square-cloud-linear]" />
                    )}
                    <span>{cur ? cur.name : $L.l3944}</span>
                    <i class={`${$A.icons.ui.chevronDown} vp:opacity-50`} />
                </button>
            ),
            content: (close?: () => void) => (
                <div data-engine-menu>
                    <small>{$L.l5229}</small>
                    <button type="button" aria-checked={String(!cur)} onclick={() => pick("", close)}>
                        <i class="vp:i-[solar--server-square-cloud-linear]" />
                        <span>
                            <b>{$L.l3944}</b>
                            <small>{$L.l3946}</small>
                        </span>
                    </button>
                    {entry.list.map((e) => (
                        <button
                            type="button"
                            aria-checked={String(cur?.key == e.key)}
                            onclick={() => pick(e.key, close)}
                        >
                            <img src={engineLogo(e.type)} alt="" />
                            <span>
                                <b>{e.name}</b>
                                <small>{$L.l3947.replace("%catalog%", e.catalog)}</small>
                            </span>
                        </button>
                    ))}
                    <small data-engine-note>{$L.l5230}</small>
                </div>
            ),
        });
    },
};
