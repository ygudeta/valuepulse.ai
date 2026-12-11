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
import { SkeletonTable } from "@elements/SkeletonTable";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ConnectionUpsert } from "@modules/connections/ConnectionUpsert";
import { WorkIqStorageSettings } from "@modules/workiq/WorkIqStorageSettings";
import { ConnectionOptions } from "@modules/connections/ConnectionOptions";
import { ConnectionProfile } from "@modules/connections/ConnectionProfile";
import { ConnectionRecords } from "@modules/connections/ConnectionRecords";
import { ComposableEngines } from "@modules/connections/ComposableEngines";
import { PlatformServices } from "@modules/connections/PlatformServices";

export const ConnectionsList: m.ClosureComponent = () => {
    const authenticationsList: Array<{ id: string; name: string }> = [],
        platformsList: Array<{ id: string; name: string; image?: string | null }> = [],
        connectionsState = $U.http.collection<VPTypeConnections.ConnectionLight>({
            path: $V.api.endpoints.connections.collection,
            route: $V.routes.list.connections,
            params: $V.routes.resolved.args,
        }),
        authenticationsState = $U.http.collection<VPTypeEnums.Authentication>({
            path: $V.api.endpoints.enums.authentications,
        }),
        platformsState = $U.http.collection<VPTypeEnums.PlatformProfile>({
            path: $V.api.endpoints.enums.platforms,
        }),
        getFreshList = () => connectionsState.get({ drop: true }),
        callbacks = {
            update: getFreshList,
            delete: getFreshList,
        },
        filterOptions = [
            {
                field: "platform",
                title: $L.l083,
                options: platformsList,
                allowed: () => true,
            },
            {
                field: "authentication",
                title: $L.l039,
                options: authenticationsList,
                allowed: () => true,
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
    authenticationsState
        .get()
        .then((authentications) =>
            authentications.map(({ method, label }) => authenticationsList.push({ id: method, name: label })),
        );
    platformsState
        .get()
        .then((platforms) =>
            platforms.map(({ key, label, image }) => platformsList.push({ id: key, name: label, image })),
        );

    return {
        view: () => {
            const selections = connectionsState.selection?.get(),
                canBulkDelete = $U.auth.can($A.permissions.connectionBulkDelete, $A.scopes.connections);
            return m(
                PageWrapper,
                { className: "ConnectionsList" },
                <section class="vp:sh-container-md" data-scroll-content>
                    {/** Page Header */}
                    <div class="vp:sh-page-header">
                        {/** Title */}
                        <b data-pageheader-title>
                            <i class={$A.icons.ui.cloudServer} />
                            {$L.l033}
                        </b>
                        {/** Search */}
                        {m(ListSearch, { state: connectionsState })}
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
                                                class="vp:join-item vp:btn vp:btn-square vp:btn-error"
                                                disabled={!selections?.any}
                                                onclick={() =>
                                                    $U.dialog.open(ListDelete, {
                                                        title: $L.l033,
                                                        field: "connections",
                                                        from: "connection",
                                                        callback: callbacks.delete,
                                                        path: $V.api.endpoints.connections.collection,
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
                                {m(ListFilter, { state: connectionsState, options: filterOptions })}
                                {/** Sort */}
                                {m(ListSort, {
                                    state: connectionsState,
                                    options: [
                                        { value: "name", title: $L.l064 }, //Name
                                        { value: "created", title: $L.l089 }, //Created
                                        { value: "platform", title: $L.l083 }, //Platform
                                        { value: "authentication", title: $L.l039 }, //Authentication
                                    ],
                                })}
                            </div>
                            {/** Add */}
                            {$U.auth.can($A.permissions.connectionCreate, $A.scopes.connections) && (
                                <button
                                    class="vp:btn vp:btn-primary"
                                    onclick={() => $U.dialog.open(ConnectionUpsert, { callback: callbacks.update })}
                                >
                                    <i class={$A.icons.ui.plus} />
                                    {$L.l046}
                                </button>
                            )}
                        </div>
                    </div>
                    {/** WorkIQ storage: S3 / ADLS connection, or local drive copied to one (Roles › WorkIQ › Storage Manage) */}
                    {$U.auth.can($A.permissions.workiqStorageManage, $A.scopes.workiq) &&
                        m(WorkIqStorageSettings, {
                            addConnection: () => $U.dialog.open(ConnectionUpsert, { callback: callbacks.update }),
                        })}
                    {!connectionsState.touched ? (
                        /** Skeleton List */
                        m(SkeletonTable)
                    ) : !connectionsState.data?.length ? (
                        /** No Data */
                        m(NoData, { state: connectionsState })
                    ) : (
                        /** Page Items */
                        <div class="vp:sh-list-table">
                            <table class="vp:table">
                                <thead>
                                    <tr>
                                        {canBulkDelete && <td>{m(ListSelect, { state: connectionsState })}</td>}
                                        <td>{$L.l038}</td>
                                        <td>{$L.l039}</td>
                                        <td>{$L.l061}</td>
                                    </tr>
                                </thead>
                                <tbody>
                                    {connectionsState.data?.map((connection) => {
                                        const { auth, platform } = connection,
                                            canDetailsRead = $U.auth.can(
                                                $A.permissions.connectionDetailsRead,
                                                $A.scopes.connections,
                                                connection,
                                            );
                                        return (
                                            <tr
                                                data-no-details={!canDetailsRead}
                                                class={
                                                    connectionsState.selection?.set.has(connection.id)
                                                        ? "vp:sh-selected-item"
                                                        : undefined
                                                }
                                                onclick={() =>
                                                    canDetailsRead &&
                                                    $U.dialog.open(ConnectionRecords, {
                                                        entity: connection,
                                                        tab: "details",
                                                        callbacks,
                                                    })
                                                }
                                            >
                                                {canBulkDelete && (
                                                    <td>
                                                        {m(ListSelect, { state: connectionsState, item: connection })}
                                                    </td>
                                                )}
                                                <td>
                                                    {m(ConnectionProfile, {
                                                        entity: connection,
                                                        profile: {
                                                            bold: true,
                                                            host: true,
                                                            link: false,
                                                        },
                                                    })}
                                                </td>
                                                <td>
                                                    <div class="vp:sh-row-info">
                                                        {/* the stored label is often empty or the raw method key: name the method from the enum */}
                                                        <p>
                                                            {/* the list payload carries only authMethod (no credentials) */}
                                                            {authenticationsList.find(
                                                                ({ id }) => id == (auth?.method || connection.authMethod),
                                                            )?.name ||
                                                                auth?.label ||
                                                                auth?.method ||
                                                                connection.authMethod ||
                                                                "—"}
                                                        </p>
                                                        <small>{$A.safe.label("repository", platform.type)}</small>
                                                    </div>
                                                </td>
                                                <td>
                                                    {m(ConnectionOptions, {
                                                        entity: connection,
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
                    {m(ListPaginate, { state: connectionsState })}
                    {/** Composable engines (Trino, Spark, DuckDB) reading Iceberg REST catalogs of these connections */}
                    {m(ComposableEngines)}
                    {/** The servers the platform itself runs on, by module (solver service, mail, video, storage, AI) */}
                    {/* platform services are the provider's, not the company's: back-office admins only */}
                    {$V.user.me.isBO && m(PlatformServices)}
                </section>,
            );
        },
    };
};
