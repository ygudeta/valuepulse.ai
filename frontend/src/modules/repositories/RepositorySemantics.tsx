import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { SemanticView } from "@elements/SemanticView";
import { SkeletonTable } from "@elements/SkeletonTable";
import { FloatingPopper } from "@elements/FloatingPopper";
import { OssieSemantics } from "@elements/OssieSemantics";

interface RepositorySemantics {
    entity: VPTypeRepositories.RepositoryCompound;
    state: VPTypeApp.ArchetypeState<VPTypeData.SemanticsViews>;
    dialog: VPTypeApp.DialogAttributes;
}

export const RepositorySemantics: m.ClosureComponent<RepositorySemantics> = ({ attrs }) => {
    const { state, entity } = attrs;
    state.touched || state.get();
    return {
        view: () => {
            const semantics = state.data;
            if (!state.touched)
                return (
                    <div class="vp:sh-record-grid vp:pt-6">
                        {m(SkeletonTable, { border: true })}
                        {m(SkeletonTable, { border: true })}
                    </div>
                );
            if (!semantics) return m(NoData, { state });
            // the familiar table view stays the default; View · YAML switches to the Ossie document (edit, PulseIQ, certify)
            return m(OssieSemantics, {
                base: "/repository/:id/semantics/ossie",
                id: entity.id,
                name: entity.name,
                canEdit: $U.auth.can($A.permissions.repositoryDetailsUpdate, $A.scopes.repositories, entity),
                canCertify: $U.auth.can($A.permissions.repositoryDetailsUpdate, $A.scopes.repositories, entity),
                onCertified: () => state.get(),
                table: () => (
                    <>
                        <div class="vp:px-5 vp:pb-7 vp:text-sm" data-semantics-rendered>
                            {/** Measures */}
                            {m(SemanticView, { list: semantics.measures, title: $L.l443 })}
                            {/** Dimensions */}
                            {m(SemanticView, { list: semantics.dimensions, title: $L.l442 })}
                            {/** Relationships */}
                            {m(SemanticView, { list: semantics.relationships, title: $L.l444 })}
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
                                                    ?.querySelector("[data-semantics-rendered]"),
                                                `${entity.name} - ${$L.l441} - ${Date.now()}`,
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
                ),
            });
        },
    };
};
