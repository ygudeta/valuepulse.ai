import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSort } from "@elements/ListSort";
import { ListFilter } from "@elements/ListFilter";
import { ListSearch } from "@elements/ListSearch";
import { PageWrapper } from "@elements/PageWrapper";
import { ListPaginate } from "@elements/ListPaginate";
import { SkeletonTable } from "@elements/SkeletonTable";
import { ProductProfile } from "@modules/products/ProductProfile";
import { WorkflowOptions } from "@modules/workflows/WorkflowOptions";
import { WorkflowProfile } from "@modules/workflows/WorkflowProfile";
import { WorkflowRequest } from "@modules/workflows/WorkflowRequest";
import { WorkflowRecords } from "@modules/workflows/WorkflowRecords";

export const WorkflowsList: m.ClosureComponent = () => {
    const workflowsState = $U.http.collection<VPTypeWorkflows.WorkflowLight>({
            path: $V.api.endpoints.workflows.collection,
            route: $V.routes.list.workflows,
            params: $V.routes.resolved.args,
        }),
        getFreshList = () => workflowsState.get({ drop: true }),
        callbacks = {
            update: getFreshList,
            delete: getFreshList,
        },
        filterOptions = [
            {
                field: "status",
                title: $L.l040,
                options: [
                    { id: "approved", name: $L.l126, color: "success" },
                    { id: "pending", name: $L.l142, color: "warning" },
                    { id: "rejected", name: $L.l127, color: "error" },
                    { id: "escalated", name: $L.l145, color: "secondary" },
                    { id: "expired", name: $L.l128 },
                ],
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
            {
                field: "product",
                title: $L.l006,
                pick: {
                    store: {},
                    from: "product",
                    path: $V.api.endpoints.products.collection,
                },
                allowed: () => $U.auth.can($A.permissions.productsList, $A.scopes.products),
            },
        ];
    getFreshList();
    return {
        view: () =>
            m(
                PageWrapper,
                { className: "WorkflowsList" },
                <section class="vp:sh-container-md" data-scroll-content>
                    {/** Page Header */}
                    <div class="vp:sh-page-header">
                        {/** Title */}
                        <b data-pageheader-title>
                            <i class={$A.icons.ui.checklistDT} />
                            {$L.l014}
                        </b>
                        {/** Search */}
                        {m(ListSearch, { state: workflowsState })}
                        {/** Tools */}
                        <div data-pageheader-tools>
                            {/** Filter & Sort */}
                            <div class="vp:join vp:opacity-80">
                                {/** Filter */}
                                {m(ListFilter, { state: workflowsState, options: filterOptions })}
                                {/** Sort */}
                                {m(ListSort, {
                                    state: workflowsState,
                                    options: [
                                        { value: "initiative", title: $L.l171 }, //Initiative
                                        { value: "created", title: $L.l089 }, //Created
                                        { value: "status", title: $L.l040 }, //Status
                                        { value: "product", title: $L.l175 }, //Product
                                        { value: "applicant", title: $L.l170 }, //Applicant
                                    ],
                                })}
                            </div>
                            {/** Request */}
                            {$U.auth.can($A.permissions.productRequest, $A.scopes.products) && (
                                <button
                                    class="vp:btn vp:btn-primary"
                                    onclick={() => $U.dialog.open(WorkflowRequest, { callback: callbacks.update })}
                                >
                                    <i class={$A.icons.ui.fileAdd} />
                                    {$L.l163}
                                </button>
                            )}
                        </div>
                    </div>
                    {!workflowsState.touched ? (
                        /** Skeleton List */
                        m(SkeletonTable)
                    ) : !workflowsState.data?.length ? (
                        /** No Data */
                        m(NoData, { state: workflowsState })
                    ) : (
                        /** Page Items */
                        <div class="vp:sh-list-table">
                            <table class="vp:table">
                                <thead>
                                    <tr>
                                        <td>
                                            {$L.l175} & {$L.l170}
                                        </td>
                                        <td>{$L.l180}</td>
                                        <td>{$L.l040}</td>
                                        <td>{$L.l061}</td>
                                    </tr>
                                </thead>
                                <tbody>
                                    {workflowsState.data?.map((workflow) => {
                                        const { status, product, owner } = workflow;
                                        return (
                                            <tr
                                                onclick={() =>
                                                    $U.dialog.open(WorkflowRecords, {
                                                        entity: workflow,
                                                        tab: "details",
                                                        callbacks,
                                                    })
                                                }
                                            >
                                                <td>
                                                    {m(ProductProfile, {
                                                        entity: product,
                                                        profile: {
                                                            sub: owner.name,
                                                            link: false,
                                                        },
                                                    })}
                                                </td>
                                                <td>
                                                    {m(WorkflowProfile, {
                                                        entity: workflow,
                                                        profile: {
                                                            bold: true,
                                                            host: true,
                                                            link: false,
                                                        },
                                                    })}
                                                </td>
                                                <td>
                                                    <small
                                                        class="vp:sh-status-badge"
                                                        style={`--color: var(${$A.safe.color("flag", status)});`}
                                                    >
                                                        {$A.safe.label("status", status)}
                                                    </small>
                                                </td>
                                                <td>
                                                    {m(WorkflowOptions, {
                                                        entity: workflow,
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
                    {m(ListPaginate, { state: workflowsState })}
                </section>,
            ),
    };
};
