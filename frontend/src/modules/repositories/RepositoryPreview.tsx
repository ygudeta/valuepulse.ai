import m from "mithril";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { EntityExport } from "@elements/EntityExport";
import { SkeletonTable } from "@elements/SkeletonTable";
import { FloatingPopper } from "@elements/FloatingPopper";
import { DataGrid } from "@elements/lazyViews";

/** A preview is a small sample: the full result belongs in Explorer. */
const PREVIEW_ROWS = 100;

interface RepositoryPreview {
    entity: VPTypeRepositories.RepositoryCompound;
    state: VPTypeApp.ArchetypeState<VPTypeExplorer.ResultCompound>;
    dialog: VPTypeApp.DialogAttributes;
}

export const RepositoryPreview: m.ClosureComponent<RepositoryPreview> = ({ attrs }) => {
    let previewTableDOM = null as null | Element;
    const { state, entity } = attrs;
    // the canvas grid over a small Arrow sample (sort, filter and profile it in the browser); the old table if that fails
    let grid: DataGrid | null = null,
        gridFailed = false;
    const tabular = ["table", "view"].includes(entity.type.toLocaleLowerCase()) && !!entity.path;
    if (tabular)
        // the Arrow reader and DuckDB-WASM are downloaded only when a table preview is opened
        import("@elements/DataGrid/arrowQuery")
            .then(({ runArrowQuery }) =>
                runArrowQuery(
                    String(entity.id),
                    `select * from ${entity.path}`,
                    PREVIEW_ROWS,
                    `preview_${String(entity.id).replace(/\W/g, "_")}`,
                ),
            )
            .then(
                ({ grid: g, plain }) => (
                    (grid = { ...g, capped: false }),
                    (state.data = plain as any),
                    (state.touched = true)
                ),
            )
            .catch(() => {
                gridFailed = true;
                if (!state.touched) state.get();
            })
            .finally(() => m.redraw());
    else state.touched || state.get();
    return {
        view: () => {
            const repositoryPreview = state.data;
            if (!state.touched)
                return <div class="vp:sh-record-grid vp:pt-6">{m(SkeletonTable, { repeat: 12, border: true })}</div>;
            if (!repositoryPreview) return m(NoData, { state });
            switch (entity.type.toLocaleLowerCase()) {
                /** Tabular Types */
                case "table":
                case "view":
                case "procedure":
                    const table = repositoryPreview as VPTypeExplorer.ResultTable;
                    return (
                        <>
                            {/** Table */}
                            <div class="RepositoryPreview" data-preview-tabular data-preview-grid={!!grid}>
                                {grid && !gridFailed ? (
                                    m(DataGrid, grid)
                                ) : (
                                    <table
                                        class="vp:table-pin-cols vp:table-pin-rows vp:table vp:table-sm"
                                        oncreate={({ dom }) => (previewTableDOM = dom)}
                                    >
                                        <thead>
                                            <tr>
                                                <th class="vp:z-1">
                                                    <i class={$A.icons.ui.number} />
                                                </th>
                                                {table?.columns.map(({ name, type }) => (
                                                    <td>
                                                        {m(FloatingPopper, {
                                                            options: { mode: "tooltip" },
                                                            anchor: (
                                                                <span>
                                                                    <i class={$A.safe.icon("columns", type)} />
                                                                    <small>{name}</small>
                                                                </span>
                                                            ),
                                                            content: type,
                                                        })}
                                                    </td>
                                                ))}
                                            </tr>
                                        </thead>
                                        <tbody>
                                            {table?.rows.map((row, index) => (
                                                <tr>
                                                    <th>{index + 1}</th>
                                                    {row.map((cell) => (
                                                        <td>{typeof cell == "object" ? JSON.stringify(cell) : cell}</td>
                                                    ))}
                                                </tr>
                                            ))}
                                        </tbody>
                                    </table>
                                )}
                            </div>
                            {/* FAB */}
                            <fieldset class="vp:fab">
                                {/** Print */}
                                {m(EntityExport, {
                                    title: entity.name + "_preview",
                                    output: table,
                                    omit: ["sql", "copy"],
                                    anchor: (
                                        <button class="vp:btn vp:btn-circle vp:btn-soft vp:btn-lg vp:btn-primary vp:data-floating-active:text-white">
                                            <i class={`${$A.icons.ui.download} vp:text-base`} />
                                        </button>
                                    ),
                                    print: () => previewTableDOM,
                                })}
                            </fieldset>
                        </>
                    );
                /** Others (not ready) */
                default:
                    return <div class="RepositoryPreview">{entity.type}</div>;
            }
        },
    };
};
