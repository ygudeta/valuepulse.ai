import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { FormInput } from "@elements/FormInput";
import { ListSplice } from "@elements/ListSplice";
import { EntityPick } from "@elements/EntityPick";
import { FormToggle } from "@elements/FormToggle";
import { FormTextarea } from "@elements/FormTextarea";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";
import { DialogControls } from "@elements/DialogControls";
import { AccessDurationPicker } from "@elements/AccessExpiry";

interface PermissionUpsert extends VPTypeApp.DialogAttributes {
    state: VPTypeApp.ArchetypeState<VPTypeAuth.Grant, true>;
    source: VPTypeApp.ExtendExcept<VPTypeEntities.Source, "from", "biwidget" | "timezone" | "platform">["entity"];
    extras: { from: string; scope: string };
    entity?: VPTypeAuth.Grant;
    callback?: () => void;
}

export const PermissionUpsert: m.ClosureComponent<PermissionUpsert> = ({ attrs }) => {
    const { state, entity, extras, source, callback } = attrs,
        saveStatus = { busy: false },
        stores = { users: {}, roles: {}, company: {} },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        permissionsState = $U.http.collection<VPTypeEnums.ScopedPermission>({
            path: $V.api.endpoints.enums.permissions,
            status: attrs._status,
        }),
        permissionsGet = () => permissionsState.get({ drop: true, callback: prepareScope }),
        prepareScope = () => {
            const enumScope = permissionsState.data?.find(({ key }) => key == extras.scope);
            if (enumScope) {
                enumScope.permissions = enumScope.permissions.filter((permission) => !permission.list);
                enumScope.selection = $U.selection(enumScope.permissions, "key");
                entity?.permissions?.forEach((grantPermission) => enumScope.selection.set.add(grantPermission?.key));
            }
        },
        payload = {
            name: "",
            status: "active",
            note: "",
            expiry: null,
            permissions: [] as VPTypeAuth.Grant["permissions"],
            principals: [] as VPTypeAuth.Grant["principals"],
        },
        save = () =>
            $U.http
                .query({
                    method: entity
                        ? "PUT" //Edit
                        : "POST", //Add
                    body: $U.object.clone(payload, (cloned: any) => {
                        cloned.principals = cloned?.principals?.map(({ from, entity }: any) => ({
                            from,
                            entity: entity?.id,
                        }));
                        const enumScope = permissionsState.data?.find(({ key }) => key == extras.scope),
                            selection = enumScope?.selection;
                        cloned.permissions = [...selection.set];
                    }),
                    url: entity
                        ? state.path + (entity ? "/" + entity?.id : "") //Edit
                        : state.path, //Add
                    params: { id: source?.id },
                    status: saveStatus,
                })
                .then(() => {
                    $U.toast.open({
                        type: "success",
                        message: payload.name + " : " + $L.l106,
                    });
                    $U.dialog.close(attrs);
                    callback?.();
                });
    dialog._screen.size = "tiny";
    permissionsGet();
    entity && $U.object.populate(payload, $U.object.clone(entity));
    return {
        view: () => {
            const isBusy = attrs._status?.busy || saveStatus.busy,
                enumScope = permissionsState.data?.find(({ key }) => key == extras.scope),
                selection = enumScope?.selection,
                selections = selection?.get?.();
            return (
                <article class="PermissionUpsert">
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">
                                {entity ? $L.l044 : $L.l046} {$L.l697}
                            </h3>
                            {entity?.name && <p class="vp:text-xs vp:opacity-80">{entity.name}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {
                        /** Upsert Form */
                        <>
                            <fieldset disabled={isBusy} class="vp:sh-record-grid">
                                {m(EntityProfile, {
                                    source: { from: extras.from, entity: source } as VPTypeEntities.Source,
                                })}
                                {/** Status */}
                                {m(FormToggle, {
                                    target: payload,
                                    field: "status",
                                    positive: "active",
                                    negative: "disabled",
                                    title: $L.l485,
                                    description: $L.l698,
                                    required: true,
                                })}
                                {/** Name */}
                                {m(FormInput, { title: $L.l064, target: payload, field: "name", required: true })}
                                {/** Expiry: data products only get time-bound access (policy enforced by the API) */}
                                {extras.scope == "products"
                                    ? m(AccessDurationPicker, { payload, keys: selection?.set ?? [] })
                                    : m(FormInput, { title: $L.l179, target: payload, field: "expiry", type: "date" })}
                                {/** Note */}
                                {m(FormTextarea, { title: $L.l069, target: payload, field: "note" })}
                                {/** Permissions */}
                                <div class="vp:grid vp:gap-2">
                                    <div class="vp:flex vp:justify-between vp:gap-4">
                                        <span>{$L.l092}</span>
                                        <small class="vp:font-bold vp:opacity-60">
                                            {selection?.set?.size}/{enumScope?.permissions?.length}
                                        </small>
                                    </div>
                                    {!permissionsState.touched ? (
                                        <div class="vp:grid vp:gap-2">
                                            {[0, 0, 0, 0].map(() => (
                                                <p class="vp:h-7 vp:rounded-md vp:bg-base-200"></p>
                                            ))}
                                        </div>
                                    ) : !permissionsState.data?.length ? (
                                        m(NoData, { state: permissionsState, mini: true })
                                    ) : (
                                        <div data-permissions-list>
                                            {enumScope && (
                                                <>
                                                    {enumScope.permissions.length > 1 && (
                                                        <label>
                                                            <input
                                                                type="checkbox"
                                                                class="vp:checkbox"
                                                                checked={selections.all}
                                                                indeterminate={selections?.odd}
                                                                onchange={() =>
                                                                    selections?.any
                                                                        ? selection?.set.clear()
                                                                        : selection?.all()
                                                                }
                                                            />
                                                            <b>{selections?.any ? $L.l115 : $L.l114}</b>
                                                        </label>
                                                    )}
                                                    {enumScope.permissions.map((permission) => {
                                                        const selected = selection.set.has(permission.key);
                                                        return (
                                                            <label>
                                                                <input
                                                                    type="checkbox"
                                                                    class="vp:checkbox vp:checkbox-primary"
                                                                    checked={selected}
                                                                    onchange={() =>
                                                                        selection?.set[selected ? "delete" : "add"](
                                                                            permission.key,
                                                                        )
                                                                    }
                                                                />
                                                                {permission.label}
                                                            </label>
                                                        );
                                                    })}
                                                </>
                                            )}
                                        </div>
                                    )}
                                </div>
                                {/** Principals */}
                                <div class="vp:grid vp:gap-2">
                                    <div class="vp:flex vp:justify-between vp:gap-4">
                                        <span>{$L.l695}</span>
                                        <small class="vp:font-bold vp:opacity-60">{payload.principals.length}</small>
                                    </div>
                                    <table>
                                        <tbody>
                                            {/** List */}
                                            {payload.principals.map((principal, index) => (
                                                <tr key={principal.entity.id}>
                                                    <td class="vp:pb-3">
                                                        {/** Principal */}
                                                        {m(EntityProfile, {
                                                            source: principal,
                                                            profile: { small: true },
                                                        })}
                                                    </td>
                                                    <td class="vp:pb-3 vp:font-mono vp:text-xsx vp:opacity-70">
                                                        {$A.safe.label("entities", principal.from)}
                                                    </td>
                                                    <td class="vp:pb-3 vp:text-right">
                                                        {/** Remove */}
                                                        {m(ListSplice, {
                                                            index,
                                                            name: principal.entity.name,
                                                            list: payload.principals,
                                                            small: true,
                                                        })}
                                                    </td>
                                                </tr>
                                            ))}
                                            {/** Add */}
                                            <tr>
                                                <td colspan="3">
                                                    {m(FloatingPopper, {
                                                        options: { arrow: true },
                                                        anchor: (
                                                            <button class="vp:btn vp:btn-block vp:btn-sm">
                                                                <i class={$A.icons.ui.plus} />
                                                                {$L.l046}
                                                            </button>
                                                        ),
                                                        content: (close) => (
                                                            <ul class="vp:sh-menu">
                                                                {/** Users */}
                                                                {$U.auth.can(
                                                                    $A.permissions.usersList,
                                                                    $A.scopes.users,
                                                                ) && (
                                                                    <li>
                                                                        {m(EntityPick, {
                                                                            arrow: true,
                                                                            store: stores.users,
                                                                            placement: "right",
                                                                            path: $V.api.endpoints.users.collection,
                                                                            from: "user",
                                                                            anchor: (
                                                                                <button class="vp:sh-menu-arrow">
                                                                                    <i class={$A.icons.ui.userCircle} />
                                                                                    {$L.l196}
                                                                                </button>
                                                                            ),
                                                                            disable: (user) =>
                                                                                !!payload.principals?.some(
                                                                                    ({ entity }) =>
                                                                                        entity.id == user.id,
                                                                                ),
                                                                            profiles: {
                                                                                floating: {
                                                                                    onclick: (user) => {
                                                                                        payload.principals?.push({
                                                                                            from: "user",
                                                                                            entity: user,
                                                                                        });
                                                                                        close();
                                                                                    },
                                                                                },
                                                                            },
                                                                        })}
                                                                    </li>
                                                                )}
                                                                {/** Roles */}
                                                                {$U.auth.can(
                                                                    $A.permissions.rolesList,
                                                                    $A.scopes.roles,
                                                                ) && (
                                                                    <li>
                                                                        {m(EntityPick, {
                                                                            arrow: true,
                                                                            store: stores.roles,
                                                                            placement: "right",
                                                                            path: $V.api.endpoints.roles.collection,
                                                                            from: "role",
                                                                            anchor: (
                                                                                <button class="vp:sh-menu-arrow">
                                                                                    <i class={$A.icons.ui.validation} />
                                                                                    {$L.l093}
                                                                                </button>
                                                                            ),
                                                                            disable: (role) =>
                                                                                !!payload.principals?.some(
                                                                                    ({ entity }) =>
                                                                                        entity.id == role.id,
                                                                                ),
                                                                            profiles: {
                                                                                floating: {
                                                                                    onclick: (role) => {
                                                                                        payload.principals?.push({
                                                                                            from: "role",
                                                                                            entity: role,
                                                                                        });
                                                                                        close();
                                                                                    },
                                                                                },
                                                                            },
                                                                        })}
                                                                    </li>
                                                                )}
                                                                {/** Departments are not offered: department membership does not drive
                                                                     access yet, and department principals can't be stored by the grant API. */}
                                                            </ul>
                                                        ),
                                                    })}
                                                </td>
                                            </tr>
                                        </tbody>
                                    </table>
                                </div>
                            </fieldset>
                            <footer class={isBusy ? "vp:skeleton" : undefined}>
                                {/** Save */}
                                <button disabled={isBusy} class="vp:btn vp:ml-auto vp:btn-primary" onclick={save}>
                                    <i class={saveStatus.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                    {$L.l047}
                                </button>
                            </footer>
                        </>
                    }
                </article>
            );
        },
    };
};
