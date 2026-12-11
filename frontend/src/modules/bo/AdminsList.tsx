import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSort } from "@elements/ListSort";
import { BOLinks } from "@elements/BOLinks";
import { ListSelect } from "@elements/ListSelect";
import { ListSearch } from "@elements/ListSearch";
import { ListDelete } from "@elements/ListDelete";
import { ListFilter } from "@elements/ListFilter";
import { PageWrapper } from "@elements/PageWrapper";
import { ListPaginate } from "@elements/ListPaginate";
import { SkeletonTable } from "@elements/SkeletonTable";
import { FloatingPopper } from "@elements/FloatingPopper";
import { AdminUpsert } from "@modules/bo/AdminUpsert";
import { AdminProfile } from "@modules/bo/AdminProfile";
import { CreatedProfile } from "./CreatedProfile";

export const AdminsList: m.ClosureComponent = () => {
    // only once the profile has loaded: on a direct link it arrives after this runs (the server checks access anyway)
    $V.user.me.id && !$V.user.me.isBO && m.route.set($V.routes.list.home);
    const adminsState = $U.http.collection<VPTypeBO.Admin>({
            path: $V.api.endpoints.bo.admins.collection,
            route: $V.routes.list.boAdmins,
            params: $V.routes.resolved.args,
        }),
        getFreshList = () => adminsState.get({ drop: true }),
        callbacks = {
            update: getFreshList,
            delete: getFreshList,
        },
        filterOptions = [
            {
                field: "status",
                title: $L.l040,
                options: [
                    { id: "active", name: $A.safe.label("status", "active"), color: "success" },
                    { id: "disabled", name: $A.safe.label("status", "disabled"), color: "error" },
                ],
                allowed: () => true,
            },
        ];
    getFreshList();
    return {
        view: () => {
            const selections = adminsState.selection?.get();
            return m(
                PageWrapper,
                { className: "AdminsList" },
                <section class="vp:sh-container-lg" data-scroll-content>
                    <div class="vp:sh-page-header">
                        {m(BOLinks)}
                        {m(ListSearch, { state: adminsState })}
                        <div data-pageheader-tools>
                            <div class="vp:join vp:opacity-80">
                                {m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button
                                            class="vp:btn vp:join-item vp:btn-square vp:btn-error"
                                            disabled={!selections?.any}
                                            onclick={() =>
                                                $U.dialog.open(ListDelete, {
                                                    title: $L.l743,
                                                    field: "admins",
                                                    from: "admin",
                                                    callback: callbacks.delete,
                                                    path: $V.api.endpoints.bo.admins.collection,
                                                    entities: selections?.list,
                                                })
                                            }
                                        >
                                            <i class={$A.icons.ui.delete} />
                                        </button>
                                    ),
                                    content: $L.l117,
                                })}
                                {m(ListFilter, { state: adminsState, options: filterOptions })}
                                {m(ListSort, {
                                    state: adminsState,
                                    options: [
                                        { value: "name", title: $L.l064 },
                                        { value: "created", title: $L.l089 },
                                        { value: "status", title: $L.l040 },
                                    ],
                                })}
                            </div>
                            <button
                                class="vp:btn vp:btn-primary"
                                onclick={() => $U.dialog.open(AdminUpsert, { callback: callbacks.update })}
                            >
                                <i class={$A.icons.ui.plus} />
                                {$L.l046}
                            </button>
                        </div>
                    </div>
                    {!adminsState.touched ? (
                        m(SkeletonTable)
                    ) : !adminsState.data?.length ? (
                        m(NoData, { state: adminsState })
                    ) : (
                        <div class="vp:sh-list-table">
                            <table class="vp:table">
                                <thead>
                                    <tr>
                                        <td>{m(ListSelect, { state: adminsState })}</td>
                                        <td>{$L.l744}</td>
                                        <td>{$L.l089}</td>
                                        <td>{$L.l061}</td>
                                    </tr>
                                </thead>
                                <tbody>
                                    {adminsState.data?.map((admin) => {
                                        const { owner, created } = admin;
                                        return (
                                            <tr
                                                data-no-details
                                                class={
                                                    adminsState.selection?.set.has(admin.id)
                                                        ? "vp:sh-selected-item"
                                                        : undefined
                                                }
                                            >
                                                <td>{m(ListSelect, { state: adminsState, item: admin })}</td>
                                                {/** Admin */}
                                                <td>{m(AdminProfile, { entity: admin, profile: { bold: true } })}</td>
                                                {/** Created (Owner / Date) */}
                                                <td>{m(CreatedProfile, { owner, created })}</td>
                                                {/** Options */}
                                                <td>
                                                    {m(FloatingPopper, {
                                                        options: { trigger: "hover", placement: "bottom-end" },
                                                        anchor: (
                                                            <button class="vp:btn vp:join-item vp:btn-square vp:cursor-default vp:text-base vp:btn-sm">
                                                                <i class={$A.icons.ui.dotsThree} />
                                                            </button>
                                                        ),
                                                        content: (
                                                            <ul class="vp:sh-menu vp:text-smx">
                                                                <li>
                                                                    <button
                                                                        class="vp:text-primary"
                                                                        onclick={() =>
                                                                            $U.dialog.open(AdminUpsert, {
                                                                                entity: admin,
                                                                                callback: callbacks.update,
                                                                            })
                                                                        }
                                                                    >
                                                                        <i class={$A.icons.ui.edit} />
                                                                        {$L.l044}
                                                                    </button>
                                                                </li>
                                                                <li>
                                                                    <button
                                                                        class="vp:text-error"
                                                                        onclick={() =>
                                                                            $U.dialog.open(ListDelete, {
                                                                                callback: callbacks?.delete,
                                                                                title: $L.l743,
                                                                                field: "admins",
                                                                                from: "admin",
                                                                                entities: [admin],
                                                                                path: $V.api.endpoints.bo.admins
                                                                                    .collection,
                                                                            })
                                                                        }
                                                                    >
                                                                        <i class={$A.icons.ui.delete} />
                                                                        {$L.l045}
                                                                    </button>
                                                                </li>
                                                            </ul>
                                                        ),
                                                    })}
                                                </td>
                                            </tr>
                                        );
                                    })}
                                </tbody>
                            </table>
                        </div>
                    )}
                    {m(ListPaginate, { state: adminsState })}
                </section>,
            );
        },
    };
};
