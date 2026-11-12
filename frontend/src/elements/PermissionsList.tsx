import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSearch } from "@elements/ListSearch";
import { ListSplice } from "@elements/ListSplice";
import { ListPaginate } from "@elements/ListPaginate";
import { SkeletonTable } from "@elements/SkeletonTable";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";
import { PermissionUpsert } from "@elements/PermissionUpsert";
import { AccessExpiryBadge, relativeTime } from "@elements/AccessExpiry";
import { ConnectionGrantDialog, ProductGrantDialog } from "@elements/ProductGrantDialog";
import { whoKinds } from "@elements/WhoHasAccess";
import { AccessTab } from "@elements/AccessTab";

interface PermissionsList {
    dialog: VPTypeApp.DialogAttributes;
    entity: VPTypeApp.ExtendExcept<VPTypeEntities.Source, "from", "biwidget" | "timezone" | "platform">["entity"];
    state: VPTypeApp.ArchetypeState<VPTypeAuth.Grant, true>;
    extras: {
        from: string;
        scope: string;
        create: string;
        update: string;
        delete: string;
    };
}

/** Products, connections, workflows and explorer views get the unified Access tab; other kinds keep this list. */
export const PermissionsList: m.Component<PermissionsList> = {
    view: ({ attrs }) =>
        whoKinds[attrs.extras.scope] && attrs.entity?.id != null ? m(AccessTab, attrs as any) : m(GrantsList, attrs),
};

const GrantsList: m.ClosureComponent<PermissionsList> = ({ attrs }) => {
    const { state, entity, extras } = attrs,
        upsertStatus = { busy: false },
        /** Bumped after any grant change so "Who has access" reloads. */
        who = { version: 0 },
        callbacks = {
            update: () => {
                who.version++;
                return state.get();
            },
        };
    state.touched || state.get();
    return {
        view: () => {
            const grants = state.data,
                isBusy = upsertStatus.busy;
            return !state.touched ? (
                <div class="vp:sh-record-grid">{m(SkeletonTable, { border: true })}</div>
            ) : (
                <fieldset disabled={isBusy} class="PermissionsList vp:sh-record-grid">
                    <div class="vp:flex vp:justify-between vp:gap-2">
                        <small class="vp:opacity-60">{$L.l694}</small>
                        <span class="vp:badge vp:badge-soft vp:badge-sm vp:badge-success">{grants?.length}</span>
                    </div>
                    <div class="vp:join">
                        {/** Search */}
                        {m(ListSearch, { state, mode: "virtual", className: "vp:input-sm vp:grow vp:join-item" })}
                        {/** Add */}
                        {$U.auth.can(extras.create, extras.scope, entity) &&
                            m(FloatingPopper, {
                                anchor: (
                                    <button
                                        class="vp:join-item vp:btn vp:btn-sm"
                                        onclick={() =>
                                            extras.scope == "products" || extras.scope == "connections"
                                                ? $U.dialog.open(
                                                      extras.scope == "connections"
                                                          ? ConnectionGrantDialog
                                                          : ProductGrantDialog,
                                                      {
                                                          state,
                                                          source: entity as any,
                                                          callback: callbacks.update,
                                                      },
                                                  )
                                                : $U.dialog.open(PermissionUpsert, {
                                                      state,
                                                      extras,
                                                      source: entity,
                                                      callback: callbacks.update,
                                                  })
                                        }
                                    >
                                        <i class={upsertStatus.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.plus} />
                                        {$L.l046}
                                    </button>
                                ),
                                content: undefined,
                            })}
                    </div>
                    {!grants?.length ? (
                        m(NoData, { state })
                    ) : (
                        <>
                            <table data-permissions-list class="vp:table vp:table-sm">
                                <thead>
                                    <tr>
                                        <th>
                                            <i class={$A.icons.ui.number} />
                                        </th>
                                        <th>{$L.l064}</th>
                                        <th>{$L.l696}</th>
                                        <th>{$L.l695}</th>
                                        <th>{$L.l874}</th>
                                        <th>{$L.l061}</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {grants.map((grant, index) => {
                                        const { id, name, note, permissions, principals, expiry, lastUsed, access } =
                                            grant;
                                        return (
                                            <tr>
                                                <td>{index + 1}</td>
                                                {/** Name & Note (Desciptions) */}
                                                <td>
                                                    <div data-grant-info>
                                                        <b>{name}</b>
                                                        {note && <small>{note}</small>}
                                                        <span>
                                                            <strong>{permissions.length}</strong> {$L.l696}
                                                        </span>
                                                    </div>
                                                </td>
                                                {/** Acceses (Permissions) */}
                                                <td>
                                                    <ul data-accesses-list>
                                                        {permissions.map((permission) => (
                                                            <li>{permission.label}</li>
                                                        ))}
                                                    </ul>
                                                </td>
                                                {/** Principals */}
                                                <td>
                                                    <ul data-principals-list>
                                                        {principals.map((principal) => (
                                                            <li>
                                                                {m(EntityProfile, {
                                                                    source: principal,
                                                                    profile: { mini: true },
                                                                })}
                                                            </li>
                                                        ))}
                                                    </ul>
                                                </td>
                                                {/** Expiration + usage */}
                                                <td>
                                                    <div data-grant-expiry>
                                                        {m(AccessExpiryBadge, { expiry })}
                                                        {access && (
                                                            <small data-access-level={access}>
                                                                {access == "elevated" ? $L.l863 : $L.l864}
                                                            </small>
                                                        )}
                                                        <small>
                                                            {$L.l871}: {relativeTime(lastUsed)}
                                                        </small>
                                                    </div>
                                                </td>
                                                {/** Options */}
                                                <td>
                                                    <div class="vp:join">
                                                        {/** Edit */}
                                                        {$U.auth.can(extras.update, extras.scope, entity) &&
                                                            m(FloatingPopper, {
                                                                options: { mode: "tooltip" },
                                                                anchor: (
                                                                    <button
                                                                        class="vp:join-item vp:btn vp:btn-square vp:text-primary vp:btn-sm"
                                                                        onclick={() =>
                                                                            extras.scope == "products" ||
                                                                            extras.scope == "connections"
                                                                                ? $U.dialog.open(
                                                                                      extras.scope == "connections"
                                                                                          ? ConnectionGrantDialog
                                                                                          : ProductGrantDialog,
                                                                                      {
                                                                                          state,
                                                                                          entity: grant,
                                                                                          source: entity as any,
                                                                                          callback: callbacks.update,
                                                                                      },
                                                                                  )
                                                                                : $U.dialog.open(PermissionUpsert, {
                                                                                      state,
                                                                                      extras,
                                                                                      entity: grant,
                                                                                      source: entity,
                                                                                      callback: callbacks.update,
                                                                                  })
                                                                        }
                                                                    >
                                                                        <i class={$A.icons.ui.edit} />
                                                                    </button>
                                                                ),
                                                                content: $L.l044,
                                                            })}
                                                        {/** Remove */}
                                                        {$U.auth.can(extras.delete, extras.scope, entity) &&
                                                            m(ListSplice, {
                                                                index,
                                                                name: name,
                                                                list: state.data,
                                                                small: true,
                                                                placementTooltip: "top",
                                                                action: (user) => {
                                                                    $U.http
                                                                        .query({
                                                                            method: "DELETE",
                                                                            body: { member: user.id },
                                                                            url: state.path + "/" + id,
                                                                            params: { id: entity.id },
                                                                            status: upsertStatus,
                                                                        })
                                                                        .then(() => {
                                                                            who.version++;
                                                                            $U.toast.open({
                                                                                type: "success",
                                                                                message: name + " : " + $L.l138,
                                                                            });
                                                                        });
                                                                },
                                                            })}
                                                    </div>
                                                </td>
                                            </tr>
                                        );
                                    })}
                                </tbody>
                            </table>
                            {/** Page Footer */}
                            {m(ListPaginate, {
                                state: state,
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
