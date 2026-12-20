import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSort } from "@elements/ListSort";
import { ListSearch } from "@elements/ListSearch";
import { ListDelete } from "@elements/ListDelete";
import { ListSelect } from "@elements/ListSelect";
import { PageWrapper } from "@elements/PageWrapper";
import { ListFilter } from "@elements/ListFilter";
import { ListPaginate } from "@elements/ListPaginate";
import { JobRecords } from "@modules/jobs/JobRecords";
import { JobProfile } from "@modules/jobs/JobProfile";
import { JobOptions } from "@modules/jobs/JobOptions";
import { RunProfile } from "@modules/jobs/RunProfile";
import { SkeletonTable } from "@elements/SkeletonTable";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";

export const JobsList: m.ClosureComponent = () => {
    let alive = true,
        timeout: ReturnType<typeof setTimeout>;
    const jobsState = $U.http.collection<VPTypeJobs.JobLight>({
            path: $V.api.endpoints.jobs.collection,
            route: $V.routes.list.jobs,
            params: $V.routes.resolved.args,
        }),
        stop = () => {
            alive = false;
            clearTimeout(timeout);
            jobsState.xhr?.abort();
        },
        reloadAfterAWhile = () => {
            if (!alive || $V.routes.resolved.route !== $V.routes.list.jobs) return;
            clearTimeout(timeout);
            timeout = setTimeout(() => {
                if (!alive) return;
                load(true);
            }, $V.sizes.pool.normal);
        },
        load = (silent?: boolean) => {
            if (!alive || $V.routes.resolved.route !== $V.routes.list.jobs) return;
            const selected = silent ? [...jobsState.selection!.set] : undefined;
            jobsState
                .get({ drop: true, reset: false, options: silent ? { background: true } : undefined })
                .then(() => {
                    if (!alive || $V.routes.resolved.route !== $V.routes.list.jobs) return;
                    selected?.forEach((id) => jobsState.selection!.set.add(id));
                })
                .finally(() => {
                    if (!alive || $V.routes.resolved.route !== $V.routes.list.jobs) return;
                    reloadAfterAWhile();
                });
        },
        getFreshList = () => load(),
        callbacks = {
            update: getFreshList,
            delete: getFreshList,
        },
        filterOptions = [
            {
                field: "status",
                title: $L.l040,
                options: [
                    { id: "succeeded", name: $L.l634, color: "success" },
                    //{ id: "completed", name: $L.l634, color: "success" },
                    { id: "running", name: $L.l630, color: "primary" },
                    { id: "queued", name: $L.l631, color: "secondary" },
                    { id: "failed", name: $L.l633, color: "error" },
                ],
                allowed: () => true,
            },
            {
                field: "source",
                title: $L.l237,
                options: [
                    { id: "product", name: $L.l175 },
                    { id: "repository", name: $L.l042 },
                    { id: "biboard", name: $L.l593 },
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
    load();
    return {
        onbeforeremove: stop,
        onremove: stop,
        view: () => {
            const selections = jobsState.selection?.get(),
                canBulkDelete = $U.auth.can($A.permissions.jobsBulkDelete, $A.scopes.jobs);
            return m(
                PageWrapper,
                { className: "JobsList" },
                <section class="vp:sh-container-md" data-scroll-content>
                    {/** Page Header */}
                    <div class="vp:sh-page-header">
                        {/** Title */}
                        <b data-pageheader-title>
                            <i class={$A.icons.ui.watchDT} />
                            {$L.l016}
                        </b>
                        {/** Search */}
                        {m(ListSearch, { state: jobsState })}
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
                                                        title: $L.l016,
                                                        field: "jobs",
                                                        from: "job",
                                                        callback: callbacks.delete,
                                                        path: $V.api.endpoints.jobs.collection,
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
                                {m(ListFilter, { state: jobsState, options: filterOptions })}
                                {/** Sort */}
                                {m(ListSort, {
                                    state: jobsState,
                                    options: [
                                        { value: "name", title: $L.l064 }, //Name
                                        { value: "source", title: $L.l268 }, //Source
                                        { value: "owner", title: $L.l088 }, //Owner
                                        { value: "created", title: $L.l089 }, //Created
                                    ],
                                })}
                            </div>
                        </div>
                    </div>
                    {!jobsState.touched ? (
                        /** Skeleton List */
                        m(SkeletonTable)
                    ) : !jobsState.data?.length ? (
                        /** No Data */
                        m(NoData, { state: jobsState })
                    ) : (
                        /** Page Items */
                        <div class="vp:sh-list-table">
                            <table
                                class="vp:table"
                                aria-rowcount={(Number(jobsState.meta?.total) || jobsState.data?.length || 0) + 1}
                            >
                                <thead>
                                    <tr aria-rowindex={1}>
                                        {canBulkDelete && <td>{m(ListSelect, { state: jobsState })}</td>}
                                        <td>
                                            {$L.l268} & {$L.l088}
                                        </td>
                                        <td>
                                            {$L.l064} & {$L.l089}
                                        </td>
                                        <td>{$L.l629}</td>
                                        <td>{$L.l061}</td>
                                    </tr>
                                </thead>
                                <tbody>
                                    {jobsState.data?.map((job, index) => {
                                        const { source, owner } = job,
                                            isSelected = jobsState.selection?.set.has(job.id),
                                            canDetailsRead = $U.auth.can(
                                                $A.permissions.jobDetailsRead,
                                                $A.scopes.jobs,
                                                job,
                                            );
                                        return (
                                            <tr
                                                aria-rowindex={(Number(jobsState.params?.skip) || 0) + index + 2}
                                                data-no-details={!canDetailsRead}
                                                class={isSelected ? "vp:sh-selected-item" : undefined}
                                                onclick={() =>
                                                    canDetailsRead &&
                                                    $U.dialog.open(JobRecords, {
                                                        entity: job,
                                                        tab: "details",
                                                        callbacks,
                                                    })
                                                }
                                            >
                                                {/** Select Job */}
                                                {canBulkDelete && (
                                                    <td>{m(ListSelect, { state: jobsState, item: job })}</td>
                                                )}
                                                {/** Source & Owner */}
                                                <td>
                                                    {m(EntityProfile, {
                                                        source,
                                                        profile: {
                                                            link: false,
                                                            sub: (
                                                                <>
                                                                    {$A.safe.label("entities", source?.from) + " - "}
                                                                    <b>{owner?.name}</b>
                                                                </>
                                                            ),
                                                        },
                                                    })}
                                                </td>
                                                {/** Name & Created */}
                                                <td>
                                                    {m(JobProfile, {
                                                        entity: job,
                                                        profile: {
                                                            bold: true,
                                                            host: true,
                                                            link: false,
                                                            alternate: true,
                                                        },
                                                    })}
                                                </td>
                                                {/** Latest Runs */}
                                                <td>
                                                    <div class="vp:flex vp:gap-1">
                                                        {job.runs.slice(0, 5).map((run) => m(RunProfile, { run }))}
                                                    </div>
                                                </td>
                                                {/** Job Options */}
                                                <td>
                                                    {m(JobOptions, {
                                                        entity: job,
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
                    {m(ListPaginate, { state: jobsState })}
                </section>,
            );
        },
    };
};
