import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSort } from "@elements/ListSort";
import { ListSearch } from "@elements/ListSearch";
import { ListSelect } from "@elements/ListSelect";
import { ListDelete } from "@elements/ListDelete";
import { ListFilter } from "@elements/ListFilter";
import { PageWrapper } from "@elements/PageWrapper";
import { EntityAvatar } from "@elements/EntityAvatar";
import { ListPaginate } from "@elements/ListPaginate";
import { SkeletonTable } from "@elements/SkeletonTable";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ThreadOptions } from "@modules/aichats/ThreadOptions";
import { ThreadProfile } from "@modules/aichats/ThreadProfile";
import { ThreadDrawer } from "@modules/aichats/ThreadDrawer";

export const ThreadsList: m.ClosureComponent = () => {
    const threadsState = $U.http.collection<VPTypeAIChats.ThreadLight>({
            path: $V.api.endpoints.threads.collection,
            route: $V.routes.list.threads,
            params: $V.routes.resolved.args,
        }),
        getFreshList = () => threadsState.get({ drop: true }),
        callbacks = {
            update: getFreshList,
            delete: getFreshList,
        },
        filterOptions = [
            {
                field: "source",
                title: $L.l237,
                options: [
                    { id: "product", name: $L.l175 },
                    { id: "repository", name: $L.l042 },
                    { id: "biboard", name: $L.l593 },
                    { id: "biwidget", name: $L.l592 },
                    { id: "workflow", name: $L.l162 },
                    { id: "query", name: $L.l298 },
                    { id: "job", name: $L.l265 },
                    { id: "connection", name: $L.l038 },
                ],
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
    return {
        view: () => {
            const selections = threadsState.selection?.get(),
                canBulkDelete = $U.auth.can($A.permissions.threadsBulkDelete, $A.scopes.threads);
            return m(
                PageWrapper,
                { className: "ThreadsList" },
                <section class="vp:sh-container-sd" data-scroll-content>
                    {/** Page Header */}
                    <div class="vp:sh-page-header">
                        {/** Title */}
                        <b data-pageheader-title>
                            <i class={$A.icons.ui.chatDT} />
                            {$L.l018}
                        </b>
                        {/** Search */}
                        {m(ListSearch, { state: threadsState })}
                        {/** Tools */}
                        <div data-pageheader-tools>
                            {/** Select All */}
                            {canBulkDelete && m(ListSelect, { state: threadsState })}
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
                                                        title: $L.l018,
                                                        field: "threads",
                                                        from: "thread",
                                                        callback: callbacks.delete,
                                                        path: $V.api.endpoints.threads.collection,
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
                                {m(ListFilter, { state: threadsState, options: filterOptions })}
                                {/** Sort */}
                                {m(ListSort, {
                                    state: threadsState,
                                    options: [
                                        { value: "name", title: $L.l064 }, //Name
                                        { value: "created", title: $L.l089 }, //Created
                                        { value: "owner", title: $L.l088 }, //Owner
                                        { value: "chats", title: $L.l586 }, //Chats
                                    ],
                                })}
                            </div>
                        </div>
                    </div>
                    {!threadsState.touched ? (
                        /** Skeleton List */
                        m(SkeletonTable)
                    ) : !threadsState.data?.length ? (
                        /** No Data */
                        m(NoData, { state: threadsState })
                    ) : (
                        /** Page Items */
                        <ul data-threads-list>
                            {threadsState.data?.map((thread, index) => {
                                const canDetailsRead = $U.auth.can(
                                    $A.permissions.threadDetailsRead,
                                    $A.scopes.threads,
                                    thread,
                                );
                                return (
                                    <li
                                        aria-setsize={Number(threadsState.meta?.total) || threadsState.data?.length}
                                        aria-posinset={(Number(threadsState.params?.skip) || 0) + index + 1}
                                        data-no-details={!canDetailsRead}
                                        class={
                                            threadsState.selection?.set.has(thread.id)
                                                ? "vp:sh-selected-item"
                                                : undefined
                                        }
                                        onclick={() =>
                                            canDetailsRead &&
                                            $U.dialog.open(ThreadDrawer, { entity: thread, callbacks })
                                        }
                                    >
                                        {canBulkDelete && m(ListSelect, { state: threadsState, item: thread })}
                                        {m(EntityAvatar, {
                                            src: thread.owner?.image,
                                            symbol: $A.icons.ui.userDT,
                                            border: true,
                                        })}
                                        {m(ThreadProfile, { entity: thread, profile: { host: true, link: false } })}
                                        <div class="" data-chat-stats>
                                            <b>{thread.counts?.conversations}</b>
                                            <i class={$A.icons.ui.aiChat} />
                                        </div>
                                        {m(ThreadOptions, { entity: thread, callbacks })}
                                    </li>
                                );
                            })}
                        </ul>
                    )}
                    {/** Page Footer */}
                    {m(ListPaginate, { state: threadsState })}
                </section>,
            );
        },
    };
};
