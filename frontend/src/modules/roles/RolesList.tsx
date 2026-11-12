import m from "mithril";
import { RoleAccessBadge } from "@modules/roles/RoleAccess";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSort } from "@elements/ListSort";
import { ListSelect } from "@elements/ListSelect";
import { ListSearch } from "@elements/ListSearch";
import { ListDelete } from "@elements/ListDelete";
import { ListFilter } from "@elements/ListFilter";
import { PageWrapper } from "@elements/PageWrapper";
import { ListPaginate } from "@elements/ListPaginate";
import { RoleUpsert } from "@modules/roles/RoleUpsert";
import { SkeletonTable } from "@elements/SkeletonTable";
import { RoleProfile } from "@modules/roles/RoleProfile";
import { RoleOptions } from "@modules/roles/RoleOptions";
import { RoleRecords } from "@modules/roles/RoleRecords";
import { FloatingPopper } from "@elements/FloatingPopper";

export const RolesList: m.ClosureComponent = () => {
    const scopesList: Array<{ id: string; name: string }> = [],
        rolesState = $U.http.collection<VPTypeRoles.RoleLight>({
            path: $V.api.endpoints.roles.collection,
            route: $V.routes.list.roles,
            params: $V.routes.resolved.args,
        }),
        permissionsState = $U.http.collection<VPTypeEnums.ScopedPermission>({
            path: $V.api.endpoints.enums.permissions,
        }),
        getFreshList = () => rolesState.get({ drop: true }),
        callbacks = {
            update: getFreshList,
            delete: getFreshList,
        },
        filterOptions = [
            {
                field: "scope",
                title: $L.l091,
                options: scopesList,
                allowed: () => true,
            },
            {
                field: "owner",
                title: $L.l170,
                pick: {
                    store: {},
                    from: "user",
                    path: $V.api.endpoints.users.collection,
                },
                allowed: () => $U.auth.can($A.permissions.usersList, $A.scopes.users),
            },
        ];
    getFreshList();
    permissionsState.get().then((scopes) => scopes.map(({ key, label }) => scopesList.push({ id: key, name: label })));
    return {
        view: () => {
            const selections = rolesState.selection?.get(),
                canBulkDelete = $U.auth.can($A.permissions.rolesBulkDelete, $A.scopes.roles);
            return m(
                PageWrapper,
                { className: "RolesList" },
                <section class="vp:sh-container-md" data-scroll-content>
                    {/** Page Header */}
                    <div class="vp:sh-page-header">
                        {/** Title */}
                        <b data-pageheader-title>
                            <i class={$A.icons.ui.validation} />
                            {$L.l036}
                        </b>
                        {/** Search */}
                        {m(ListSearch, { state: rolesState })}
                        {/** Tools */}
                        <div data-pageheader-tools>
                            {/** Delete, Filter & Sort */}
                            <div class="vp:join vp:opacity-80">
                                {/** Delete */}
                                {canBulkDelete &&
                                    m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: (
                                            <button
                                                class="vp:btn vp:join-item vp:btn-square vp:btn-error"
                                                disabled={!selections?.any}
                                                onclick={() =>
                                                    $U.dialog.open(ListDelete, {
                                                        title: $L.l036,
                                                        field: "roles",
                                                        from: "role",
                                                        callback: callbacks.delete,
                                                        path: $V.api.endpoints.roles.collection,
                                                        entities: selections?.list,
                                                    })
                                                }
                                            >
                                                <i class={$A.icons.ui.delete} />
                                            </button>
                                        ),
                                        content: $L.l117,
                                    })}
                                {/** Filter */}
                                {m(ListFilter, { state: rolesState, options: filterOptions })}
                                {/** Sort */}
                                {m(ListSort, {
                                    state: rolesState,
                                    options: [
                                        { value: "name", title: $L.l064 }, //Name
                                        { value: "created", title: $L.l089 }, //Created
                                        { value: "members", title: $L.l090 }, //Members
                                        { value: "scopes", title: $L.l091 }, //Scopes
                                        { value: "permissions", title: $L.l092 }, //Permissions
                                    ],
                                })}
                            </div>
                            {/** Add */}
                            {$U.auth.can($A.permissions.roleCreate, $A.scopes.roles) && (
                                <button
                                    class="vp:btn vp:btn-primary"
                                    onclick={() => $U.dialog.open(RoleUpsert, { callback: callbacks.update })}
                                >
                                    <i class={$A.icons.ui.plus} />
                                    {$L.l046}
                                </button>
                            )}
                        </div>
                    </div>
                    {!rolesState.touched ? (
                        /** Skeleton List */
                        m(SkeletonTable)
                    ) : !rolesState.data?.length ? (
                        /** No Data */
                        m(NoData, { state: rolesState })
                    ) : (
                        /** Page Items */
                        <div class="vp:sh-list-table">
                            <table class="vp:table">
                                <thead>
                                    <tr>
                                        {canBulkDelete && <td>{m(ListSelect, { state: rolesState })}</td>}
                                        <td>{$L.l093}</td>
                                        <td>{$L.l1774}</td>
                                        <td>{$L.l069}</td>
                                        <td>{$L.l061}</td>
                                    </tr>
                                </thead>
                                <tbody>
                                    {rolesState.data?.map((role) => {
                                        const canDetailsRead = $U.auth.can(
                                            $A.permissions.roleDetailsRead,
                                            $A.scopes.roles,
                                            role,
                                        );
                                        return (
                                            <tr
                                                data-no-details={!canDetailsRead}
                                                class={
                                                    rolesState.selection?.set.has(role.id)
                                                        ? "vp:sh-selected-item"
                                                        : undefined
                                                }
                                                onclick={() =>
                                                    canDetailsRead &&
                                                    $U.dialog.open(RoleRecords, {
                                                        entity: role,
                                                        tab: "details",
                                                        callbacks,
                                                    })
                                                }
                                            >
                                                {canBulkDelete && (
                                                    <td>{m(ListSelect, { state: rolesState, item: role })}</td>
                                                )}
                                                <td class="vp:w-1/3 vp:whitespace-nowrap">
                                                    {m(RoleProfile, {
                                                        entity: role,
                                                        profile: {
                                                            bold: true,
                                                            host: true,
                                                            alternate: true,
                                                            link: false,
                                                        },
                                                    })}
                                                </td>
                                                <td>{m(RoleAccessBadge, { access: role.access })}</td>
                                                <td class="vp:text-xs vp:text-base-content/74">
                                                    {$U.text.ellipsis(role.note, 220)}
                                                </td>
                                                <td>
                                                    {m(RoleOptions, {
                                                        entity: role,
                                                        propagate: false,
                                                        callbacks,
                                                    })}
                                                </td>
                                            </tr>
                                        );
                                    })}
                                </tbody>
                            </table>
                        </div>
                    )}
                    {/** Page Footer */}
                    {m(ListPaginate, { state: rolesState })}
                </section>,
            );
        },
    };
};
