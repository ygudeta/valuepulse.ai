import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSplice } from "@elements/ListSplice";
import { ListSearch } from "@elements/ListSearch";
import { EntityPick } from "@elements/EntityPick";
import { ListPaginate } from "@elements/ListPaginate";
import { UserProfile } from "@modules/users/UserProfile";
import { SkeletonRecord } from "@elements/SkeletonRecord";

interface RoleMembers {
    entity: VPTypeRoles.RoleLight;
    state: VPTypeApp.ArchetypeState<VPTypeUsers.UserLight, true>;
    dialog: VPTypeApp.DialogAttributes;
}

export const RoleMembers: m.ClosureComponent<RoleMembers> = ({ attrs }) => {
    const { state, entity } = attrs,
        updateStatus = { busy: false };
    state.touched || state.get();
    return {
        view: () => {
            const members = state.data,
                isBusy = updateStatus.busy;
            return !state.touched ? (
                m(SkeletonRecord)
            ) : (
                <fieldset disabled={isBusy} class="RoleMembers vp:sh-record-grid">
                    <div class="vp:flex vp:justify-between vp:gap-2">
                        <small class="vp:opacity-60">{$L.l496}</small>
                        <span class="vp:badge vp:badge-soft vp:badge-sm vp:badge-success">
                            {entity.counts?.members}
                        </span>
                    </div>
                    <div class="vp:join">
                        {/** Search */}
                        {m(ListSearch, { state, mode: "virtual", className: "vp:input-sm vp:grow vp:join-item" })}
                        {/** Add */}
                        {$U.auth.can($A.permissions.roleCreate, $A.scopes.roles, entity) &&
                            m(EntityPick, {
                                path: $V.api.endpoints.users.collection,
                                from: "user",
                                anchor: (
                                    <button class="vp:btn vp:join-item vp:btn-sm">
                                        <i class={updateStatus.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.plus} />
                                        {$L.l046}
                                    </button>
                                ),
                                disable: (user) =>
                                    state.data?.some((member) => member.id == (user as VPTypeUsers.UserLight).id) ||
                                    false,
                                profiles: {
                                    floating: {
                                        onclick: (user, close) => {
                                            state.data?.push(user as VPTypeUsers.UserLight);
                                            close?.();
                                            $U.http
                                                .query({
                                                    method: "POST",
                                                    body: { member: user.id },
                                                    url: $V.api.endpoints.roles.members,
                                                    params: { id: entity.id },
                                                    status: updateStatus,
                                                })
                                                .then(() => {
                                                    $U.toast.open({
                                                        type: "success",
                                                        message: user.name + " : " + $L.l106,
                                                    });
                                                });
                                        },
                                    },
                                },
                            })}
                    </div>
                    {!members ? (
                        m(NoData, { state })
                    ) : (
                        <>
                            <ul class="vp:grid vp:gap-5">
                                {state.data?.map((member, index) => (
                                    <li class="vp:flex vp:justify-between vp:gap-2" key={member.id}>
                                        {/** Member */}
                                        {m(UserProfile, { entity: member })}
                                        {/** Remove */}
                                        {$U.auth.can($A.permissions.roleDelete, $A.scopes.roles, entity) &&
                                            m(ListSplice, {
                                                index,
                                                name: member.name,
                                                list: state.data,
                                                small: true,
                                                action: (user) => {
                                                    $U.http
                                                        .query({
                                                            method: "DELETE",
                                                            body: { member: user.id },
                                                            url: $V.api.endpoints.roles.members,
                                                            params: { id: entity.id },
                                                            status: updateStatus,
                                                        })
                                                        .then(() => {
                                                            $U.toast.open({
                                                                type: "success",
                                                                message: user.name + " : " + $L.l138,
                                                            });
                                                        });
                                                },
                                            })}
                                    </li>
                                ))}
                            </ul>
                            {/** Page Footer */}
                            {m(ListPaginate, {
                                state,
                                mode: "virtual",
                                className: "vp:mt-auto vp:!pb-0",
                                compact: true,
                            })}
                        </>
                    )}
                </fieldset>
            );
        },
    };
};
