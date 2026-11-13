import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";

type Flow = VPTypeRepositories.ColumnFlow;
type Row = { column: string; from: Flow[]; to: Flow[] };

/** Short table name (catalog and schema stay in the tooltip) */
const shortTable = (full: string) => full.split(".").pop() || full;

/** Group the base table's column flows by its own column: what feeds it, what it feeds */
export const columnRows = (flows: Flow[] = []): Row[] => {
    const rows = new Map<string, Row>();
    const row = (column: string) => {
        const key = column.toLowerCase();
        if (!rows.has(key)) rows.set(key, { column, from: [], to: [] });
        return rows.get(key)!;
    };
    flows.forEach((flow) => {
        if (flow.direction == "upstream") row(flow.targetColumn).from.push(flow);
        else row(flow.sourceColumn).to.push(flow);
    });
    return Array.from(rows.values()).sort((a, b) => a.column.localeCompare(b.column));
};

const Endpoint = {
    view: ({ attrs: { flow, side } }: m.Vnode<{ flow: Flow; side: "source" | "target" }>) => {
        const table = side == "source" ? flow.sourceTable : flow.targetTable,
            column = side == "source" ? flow.sourceColumn : flow.targetColumn;
        return (
            <li title={`${table}.${column}${flow.entityType ? ` · ${flow.entityType}` : ""}`}>
                <span data-col-table>{shortTable(table)}</span>
                <b>{column}</b>
                {flow.entityType && <small data-col-entity>{flow.entityType.toLowerCase().replace(/_/g, " ")}</small>}
            </li>
        );
    },
};

/**
 * Column-level lineage of the base table: one row per column with the columns it is computed from (left) and the
 * columns computed from it (right), as reported by the source system (Databricks Unity Catalog lineage).
 */
export const ColumnLineage: m.ClosureComponent<{ columns?: Flow[]; refreshedAt?: string; mini?: boolean }> = ({ attrs }) => {
    let open = !attrs.mini,
        filter = "";
    return {
        view: ({ attrs: { columns = [], refreshedAt, mini } }) => {
            const rows = columnRows(columns),
                needle = filter.trim().toLowerCase(),
                shown = needle
                    ? rows.filter(
                          (r) =>
                              r.column.toLowerCase().includes(needle) ||
                              [...r.from, ...r.to].some((f) =>
                                  `${f.sourceTable}.${f.sourceColumn} ${f.targetTable}.${f.targetColumn}`.toLowerCase().includes(needle),
                              ),
                      )
                    : rows,
                hasUp = rows.some((r) => r.from.length),
                hasDown = rows.some((r) => r.to.length),
                layout = hasUp && hasDown ? "both" : hasUp ? "up" : "down";
            if (!open)
                return (
                    <aside class="ColumnLineage" data-col-closed>
                        <button class="vp:btn vp:btn-xs vp:btn-soft" onclick={() => (open = true)} disabled={!columns.length}>
                            <i class={$A.icons.ui.lineage} />
                            {$L.l1834}
                            <b>{columns.length}</b>
                        </button>
                    </aside>
                );
            return (
                <aside class="ColumnLineage" data-col-mini={mini}>
                    <header>
                        <h4>
                            <i class={$A.icons.ui.lineage} />
                            {$L.l1834}
                            <small>
                                {columns.length} {$L.l1840}
                            </small>
                        </h4>
                        <button class="vp:btn vp:btn-ghost vp:btn-xs vp:btn-square" onclick={() => (open = false)} title={$L.l1834}>
                            <i class={$A.icons.ui.chevronRight} />
                        </button>
                    </header>
                    {columns.length ? (
                        <>
                            <label class="vp:input vp:input-sm vp:w-full">
                                <i class={$A.icons.ui.searchLens} />
                                <input
                                    type="search"
                                    placeholder={$L.l1837}
                                    value={filter}
                                    oninput={(e: InputEvent) => (filter = (e.target as HTMLInputElement).value)}
                                />
                            </label>
                            <div data-col-head data-col-layout={layout}>
                                {hasUp && <span>{$L.l1835}</span>}
                                <span>{$L.l1841}</span>
                                {hasDown && <span>{$L.l1836}</span>}
                            </div>
                            <ol>
                                {shown.map((r) => (
                                    <li data-col-layout={layout}>
                                        {hasUp && (
                                            <ul data-col-from>
                                                {r.from.map((flow) => m(Endpoint, { flow, side: "source" }))}
                                            </ul>
                                        )}
                                        <strong data-col-self>{r.column}</strong>
                                        {hasDown && (
                                            <ul data-col-to>{r.to.map((flow) => m(Endpoint, { flow, side: "target" }))}</ul>
                                        )}
                                    </li>
                                ))}
                            </ol>
                        </>
                    ) : (
                        <p class="vp:text-sm vp:opacity-70">{$L.l1838}</p>
                    )}
                    {refreshedAt && (
                        <footer>
                            {$L.l1839} {new Date(refreshedAt).toLocaleString()}
                        </footer>
                    )}
                </aside>
            );
        },
    };
};
