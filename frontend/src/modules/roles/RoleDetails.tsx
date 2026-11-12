import m from "mithril";
import { NoData } from "@elements/NoData";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { $A } from "@core/associatives";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { UserProfile } from "@modules/users/UserProfile";
import { RoleAccessBadge } from "@modules/roles/RoleAccess";

interface RoleDetails {
    entity: VPTypeRoles.RoleLight;
    state: VPTypeApp.ArchetypeState<VPTypeRoles.RoleFull>;
    dialog: VPTypeApp.DialogAttributes;
}

export const RoleDetails: m.ClosureComponent<RoleDetails> = ({ attrs }) => {
    const { state } = attrs;
    state.touched || state.get();
    return {
        view: () => {
            const role = state.data;
            return !state.touched ? (
                m(SkeletonRecord)
            ) : !role ? (
                m(NoData, { state })
            ) : (
                <div class="vp:sh-record-grid">
                    {m(RoleAccessBadge, { access: role.access, explain: true })}
                    <p>{role.note}</p>
                    <div class="vp:grid vp:grid-cols-2 vp:gap-5">
                        <div class="vp:sh-row-info">
                            <small>{$L.l091}</small>
                            <b>{role.counts?.scopes}</b>
                        </div>
                        <div class="vp:sh-row-info">
                            <small>{$L.l092}</small>
                            <b>{role.counts?.permissions}</b>
                        </div>
                    </div>
                    <ol data-scope-permissions>
                        {role?.scopes.map(({ label, permissions }) => (
                            <li>
                                <b>{label}</b>
                                <ul>
                                    {permissions.map(({ label }) => (
                                        <li>
                                            <i class={$A.icons.ui.tick} /> {label}
                                        </li>
                                    ))}
                                </ul>
                            </li>
                        ))}
                    </ol>
                    <div class="vp:sh-row-info">
                        <small>{$L.l089}</small>
                        <p>{$U.date.local(role.created)}</p>
                    </div>
                    <div class="vp:sh-row-info">
                        <small>{$L.l088}</small>
                        {m(UserProfile, { entity: role.owner, profile: { className: "vp:mt-1" } })}
                    </div>
                </div>
            );
        },
    };
};
