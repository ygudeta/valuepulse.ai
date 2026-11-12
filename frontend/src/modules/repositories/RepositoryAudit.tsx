import m from "mithril";
import { NoData } from "@elements/NoData";
import { SkeletonRecord } from "@elements/SkeletonRecord";

interface RepositoryAudit {
    entity: VPTypeRepositories.RepositoryCompound;
    state: VPTypeApp.ArchetypeState<VPTypeRepositories.RepositoryCompound>;
    dialog: VPTypeApp.DialogAttributes;
}

export const RepositoryAudit: m.ClosureComponent<RepositoryAudit> = ({ attrs }) => {
    const { state } = attrs;
    state.touched || state.get();
    return {
        view: () => {
            const audit = state.data;
            return !state.touched ? m(SkeletonRecord) : !audit ? m(NoData, { state }) : <div>Repository Audit</div>;
        },
    };
};
