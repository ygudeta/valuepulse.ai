import m from "mithril";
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
import { UserUpsert } from "@modules/users/UserUpsert";
import { SkeletonTable } from "@elements/SkeletonTable";
import { UserProfile } from "@modules/users/UserProfile";
import { UserOptions } from "@modules/users/UserOptions";
import { UserRecords } from "@modules/users/UserRecords";
import { FloatingPopper } from "@elements/FloatingPopper";

export const UsersList: m.ClosureComponent = () => {
    const usersState = $U.http.collection<VPTypeUsers.UserLight>({
            path: $V.api.endpoints.users.collection,
            route: $V.routes.list.users,
            params: $V.routes.resolved.args,
        }),
        getFreshList = () => usersState.get({ drop: true }),
        callbacks = {
            update: getFreshList,
            delete: getFreshList,
        },
        filterOptions = [
            {
                field: "department",
                title: $L.l073,
                pick: {
                    store: {},
                    from: "department",
                    attached: "departments",
                    path: $V.api.endpoints.companies.document,
                    params: { id: $V.user.me.company?.id },
                },
                allowed: () => true,
            },
            {
                field: "role",
                title: $L.l036,
                pick: {
                    store: {},
                    from: "user",
                    path: $V.api.endpoints.roles.collection,
                },
                allowed: () => $U.auth.can($A.permissions.rolesList, $A.scopes.roles),
            },
            {
                field: "owner",
                title: $L.l501,
                pick: {
                    store: {},
                    from: "user",
                    path: $V.api.endpoints.users.collection,
                },
                allowed: () => $U.auth.can($A.permissions.usersList, $A.scopes.users),
            },
        ];
    getFreshList();
    return {
        view: () => {
            const selections = usersState.selection?.get(),
                canBulkDelete = $U.auth.can($A.permissions.usersBulkDelete, $A.scopes.users);
            return m(
                PageWrapper,
                { className: "UsersList" },
                <section class="vp:sh-container-md" data-scroll-content>
                    {/** Page Header */}
                    <div class="vp:sh-page-header">
                        {/** Title */}
                        <b data-pageheader-title>
                            <i class={$A.icons.ui.users} />
                            {$L.l037}
                        </b>
                        {/** Search */}
                        {m(ListSearch, { state: usersState })}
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
                                                        title: $L.l037,
                                                        field: "users",
                                                        from: "user",
                                                        callback: callbacks.delete,
                                                        path: $V.api.endpoints.users.collection,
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
                                {m(ListFilter, { state: usersState, options: filterOptions })}
                                {/** Sort */}
                                {m(ListSort, {
                                    state: usersState,
                                    options: [
                                        { value: "name", title: $L.l064 }, //Name
                                        { value: "created", title: $L.l089 }, //Created
                                        { value: "department", title: $L.l094 }, //Department
                                        { value: "role", title: $L.l093 }, //Role
                                    ],
                                })}
                            </div>
                            {/** Add */}
                            {$U.auth.can($A.permissions.userCreate, $A.scopes.users) && (
                                <button
                                    class="vp:btn vp:btn-primary"
                                    onclick={() => $U.dialog.open(UserUpsert, { callback: callbacks.update })}
                                >
                                    <i class={$A.icons.ui.plus} />
                                    {$L.l046}
                                </button>
                            )}
                        </div>
                    </div>
                    {!usersState.touched ? (
                        /** Skeleton List */
                        m(SkeletonTable)
                    ) : !usersState.data?.length ? (
                        /** No Data */
                        m(NoData, { state: usersState })
                    ) : (
                        /** Page Items */
                        <div class="vp:sh-list-table">
                            <table class="vp:table">
                                <thead>
                                    <tr>
                                        {canBulkDelete && <td>{m(ListSelect, { state: usersState })}</td>}
                                        <td>{$L.l196}</td>
                                        <td>{$L.l094}</td>
                                        <td>{$L.l061}</td>
                                    </tr>
                                </thead>
                                <tbody>
                                    {usersState.data?.map((user) => {
                                        const { role, department } = user,
                                            canDetailsRead = $U.auth.can(
                                                $A.permissions.userDetailsRead,
                                                $A.scopes.users,
                                                user,
                                            );
                                        return (
                                            <tr
                                                data-no-details={!canDetailsRead}
                                                class={
                                                    usersState.selection?.set.has(user.id)
                                                        ? "vp:sh-selected-item"
                                                        : undefined
                                                }
                                                onclick={() =>
                                                    canDetailsRead &&
                                                    $U.dialog.open(UserRecords, {
                                                        entity: user,
                                                        tab: "details",
                                                        callbacks,
                                                    })
                                                }
                                            >
                                                {canBulkDelete && (
                                                    <td>{m(ListSelect, { state: usersState, item: user })}</td>
                                                )}
                                                <td>
                                                    {m(UserProfile, {
                                                        entity: user,
                                                        profile: {
                                                            bold: true,
                                                            host: true,
                                                            alternate: true,
                                                            link: false,
                                                        },
                                                    })}
                                                </td>
                                                <td>
                                                    <div class="vp:sh-row-info">
                                                        <p>{department?.name}</p>
                                                        <small>{role?.name}</small>
                                                    </div>
                                                </td>
                                                <td>
                                                    {m(UserOptions, {
                                                        entity: user,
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
                    {m(ListPaginate, { state: usersState })}
                </section>,
            );
        },
    };
};
