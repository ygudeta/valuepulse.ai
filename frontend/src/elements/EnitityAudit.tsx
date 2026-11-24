import m from "mithril";
import { NoData } from "@elements/NoData";
import { SkeletonTable } from "@elements/SkeletonTable";
import { AuditTrail } from "@elements/AuditTrail";

interface EntityAudit {
    dialog: VPTypeApp.DialogAttributes;
    entity: VPTypeEntities.Source["entity"];
    state: VPTypeApp.ArchetypeState<any, true>;
    extras: { from: string };
}

/** Data products and connections get the full audit trail; other kinds keep the generic view for now. */
export const EntityAudit: m.ClosureComponent<EntityAudit> = ({ attrs }) => {
    const {
        state,
        entity,
        extras: { from },
    } = attrs;
    const full = (from == "product" || from == "connection") && (entity as any)?.id != null;
    full || state.touched || state.get();
    return {
        view: () => {
            if (full) return m(AuditTrail, { kind: from as "product" | "connection", id: (entity as any).id });
            const audit = state.data;
            return !state.touched ? m(SkeletonTable) : !audit ? m(NoData, { state }) : <div>Audit ({from})</div>;
        },
    };
};
