import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ChartBoard } from "@elements/ChartBoard";
import { ExpanderPanel } from "@elements/ExpanderPanel";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { FloatingPopper } from "@elements/FloatingPopper";

interface ProductInsights {
    entity: VPTypeProducts.CompoundLight;
    state: VPTypeApp.ArchetypeState<VPTypeProducts.Insights>;
    dialog: VPTypeApp.DialogAttributes;
}

export const ProductInsights: m.ClosureComponent<ProductInsights> = ({ attrs }) => {
    const { state, entity } = attrs;
    state.touched || state.get();
    return {
        view: () => {
            const insights = state.data;
            if (!state.touched) return m(SkeletonRecord);
            if (!insights) return m(NoData, { state });
            const { charts, kpis, metrics } = insights;
            return (
                <>
                    <div class="ProductInsights vp:sh-record-grid vp:gap-8">
                        {/** KPIs */}
                        <div class="vp:sh-row-info">
                            <small>{$L.l211}</small>
                            <ul class="vp:mt-3 vp:grid vp:grid-cols-3 vp:gap-5">
                                {kpis.map(({ label, value }) => (
                                    <li class="vp:rounded-xl vp:border vp:border-base-content/7 vp:bg-ash/3 vp:px-5 vp:py-4">
                                        <div class="vp:font-outfit vp:text-3xl">{value}</div>
                                        <small class="vp:opacity-70">{label}</small>
                                    </li>
                                ))}
                            </ul>
                        </div>
                        {/** Metrics */}
                        <div class="vp:sh-row-info">
                            <small>{$L.l328}</small>
                            <table class="vp:table vp:mt-3 vp:table-fixed vp:rounded-xl vp:border vp:border-base-content/7 vp:table-sm">
                                <tbody>
                                    {metrics.map(({ label, value }) => (
                                        <tr>
                                            <td>{label}</td>
                                            <th>{value}</th>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        </div>
                        {/** Charts */}
                        <div class="vp:grid vp:grid-cols-2 vp:gap-5">
                            {charts.map(({ name, option }) => (
                                <div class="vp:sh-row-info vp:gap-3">
                                    <small>{name}</small>
                                    {m(
                                        ExpanderPanel,
                                        { className: "vp:p-2 vp:rounded-xl vp:border vp:border-base-content/7" },
                                        m(ChartBoard, {
                                            option,
                                            className: "vp:max-h-196 vp:min-h-64!",
                                        }),
                                    )}
                                </div>
                            ))}
                        </div>
                    </div>
                    {/* FAB */}
                    <fieldset class="vp:fab">
                        {/** Print */}
                        {m(FloatingPopper, {
                            options: { mode: "tooltip" },
                            anchor: (
                                <button
                                    class="vp:btn vp:btn-circle vp:btn-soft vp:btn-lg vp:btn-primary"
                                    onclick={(event: Event) =>
                                        $U.export.print(
                                            (event.target as HTMLButtonElement)
                                                .closest("section")
                                                ?.querySelector(".ProductInsights"),
                                            `${entity.name} - ${$L.l164} - ${Date.now()}`,
                                        )
                                    }
                                >
                                    <i class={`${$A.icons.ui.printer} vp:text-base`} />
                                </button>
                            ),
                            content: $L.l503,
                        })}
                    </fieldset>
                </>
            );
        },
    };
};
