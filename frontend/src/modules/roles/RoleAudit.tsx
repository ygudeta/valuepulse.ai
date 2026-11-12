import m from "mithril";
import { NoData } from "@elements/NoData";
import { SkeletonRecord } from "@elements/SkeletonRecord";

interface RoleAudit {
    entity: VPTypeRoles.RoleLight;
    state: VPTypeApp.ArchetypeState<VPTypeRoles.RoleFull>;
    dialog: VPTypeApp.DialogAttributes;
}

export const RoleAudit: m.ClosureComponent<RoleAudit> = ({ attrs }) => {
    const { state } = attrs;
    state.touched || state.get();
    return {
        view: () => {
            const audit = state.data;
            return !state.touched ? m(SkeletonRecord) : !audit ? m(NoData, { state }) : <div>Role Audit</div>;
        },
    };
};
