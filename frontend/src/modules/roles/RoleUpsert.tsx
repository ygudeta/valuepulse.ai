import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { FormInput } from "@elements/FormInput";
import { FormToggle } from "@elements/FormToggle";
import { FormTextarea } from "@elements/FormTextarea";
import { DialogControls } from "@elements/DialogControls";
import { accessOf, RoleAccessBadge, TECHNICAL_AREAS } from "@modules/roles/RoleAccess";

interface RoleUpsert extends VPTypeApp.DialogAttributes {
    entity?: VPTypeRoles.RoleLight;
    callback?: () => void;
}

export const RoleUpsert: m.ClosureComponent<RoleUpsert> = ({ attrs }) => {
    const { entity, callback } = attrs,
        saveStatus = { busy: false },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        roleState = $U.http.document<VPTypeRoles.RoleFull>({
            path: $V.api.endpoints.roles.document,
            params: { id: entity?.id },
            status: attrs._status,
        }),
        permissionsState = $U.http.collection<VPTypeEnums.ScopedPermission>({
            path: $V.api.endpoints.enums.permissions,
            status: attrs._status,
        }),
        templatesState = $U.http.collection<VPTypeRoles.RoleTemplate>({ path: $V.api.endpoints.enums.roleTemplates }),
        /** what the role could reach when the form opened (or the chosen template): gaining raw-data access is flagged */
        baseline = { technical: !!entity?.access?.technical, template: "" },
        applyTemplate = (t?: VPTypeRoles.RoleTemplate) => {
            baseline.template = t?.key ?? "blank";
            baseline.technical = !!t?.technical;
            permissionsState.data?.forEach((scope) => {
                scope.selection.set.clear();
                (t?.scopes[scope.key] ?? []).forEach((k) => scope.permissions.some((p) => p.key == k) && scope.selection.set.add(k));
                scope._expanded = false;
            });
            if (t) {
                const labels = (templatesState.data ?? []).map((x) => x.label);
                if (!payload.name || labels.includes(payload.name)) payload.name = t.label;
                const notes = (templatesState.data ?? []).map((x) => x.description);
                if (!payload.note || notes.includes(payload.note)) payload.note = t.description;
            }
        },
        liveAccess = () =>
            accessOf(Object.fromEntries((permissionsState.data ?? []).map((sc) => [sc.key, sc.selection?.set ?? []]))),
        permissionsGet = () => permissionsState.get({ drop: true, callback: prepareScopes }),
        roleGet = () =>
            roleState.get({ callback: prepareScopes }).then((response) => $U.object.populate(payload, response)),
        prepareScopes = () => {
            const roleScopes = roleState.data?.scopes || [],
                enumScopes = permissionsState.data;
            enumScopes?.forEach((enumScope) => {
                const roleScope = roleScopes.find((roleScope) => roleScope.key == enumScope.key);
                enumScope.selection = $U.selection(enumScope.permissions, "key");
                roleScope?.permissions?.forEach((rolePermission) => enumScope.selection.set.add(rolePermission?.key));
            });
        },
        payload = {
            name: "",
            status: "active",
            note: "",
            scopes: [] as Array<VPTypeEnums.ScopedPermission>,
        },
        save = () =>
            $U.http
                .query({
                    method: entity
                        ? "PUT" //Edit
                        : "POST", //Add
                    body: $U.object.clone(payload, (cloned: any) => {
                        cloned.scopes = {};
                        permissionsState.data?.forEach(
                            ({ key, selection }) =>
                                selection.set.size && (cloned.scopes[key as string] = [...selection.set]),
                        );
                    }),
                    url: entity
                        ? $V.api.endpoints.roles.document //Edit
                        : $V.api.endpoints.roles.collection, //Add
                    params: entity ? { id: entity.id } : {},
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
    dialog._screen.size = "small";
    entity && roleGet();
    permissionsGet();
    entity || templatesState.get();
    return {
        view: () => {
            const isBusy = attrs._status?.busy || saveStatus.busy;
            return (
                <article class={`RoleUpsert ${roleState.loading ? "vp:skeleton" : ""}`.trim()}>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">
                                {entity ? $L.l044 : $L.l046} {$L.l093}
                            </h3>
                            {entity?.name && <p class="vp:text-xs vp:opacity-80">{entity.name}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {entity && roleState.touched && !roleState.data ? (
                        /** No Data */
                        m(NoData, { state: roleState, className: "vp:pt-8" })
                    ) : (
                        /** Upsert Form */
                        <>
                            <fieldset disabled={isBusy} class="vp:sh-record-grid">
                                {/** Start from a ready-made role (new roles only) */}
                                {!entity && !!templatesState.data?.length && (
                                    <div data-role-templates>
                                        <span>{$L.l1766}</span>
                                        <div>
                                            {[...templatesState.data, undefined].map((t) => (
                                                <button
                                                    type="button"
                                                    aria-pressed={baseline.template == (t?.key ?? "blank") ? "true" : "false"}
                                                    disabled={!permissionsState.data?.length}
                                                    onclick={() => applyTemplate(t)}
                                                >
                                                    <b>
                                                        <i
                                                            class={
                                                                !t
                                                                    ? "vp:i-[tabler--square-dashed]"
                                                                    : t.technical
                                                                      ? "vp:i-[tabler--database]"
                                                                      : "vp:i-[tabler--layout-dashboard]"
                                                            }
                                                        />
                                                        {t?.label ?? $L.l1767}
                                                    </b>
                                                    <small>{t?.description ?? $L.l1768}</small>
                                                </button>
                                            ))}
                                        </div>
                                    </div>
                                )}
                                {/** Status */}
                                {m(FormToggle, {
                                    target: payload,
                                    field: "status",
                                    positive: "active",
                                    negative: "disabled",
                                    title: $L.l485,
                                    description: $L.l486,
                                    required: true,
                                })}
                                {/** Name */}
                                {m(FormInput, { title: $L.l064, target: payload, field: "name", required: true })}
                                {/** Note */}
                                {m(FormTextarea, { title: $L.l069, target: payload, field: "note" })}
                                {/** Technical vs business access, live from the ticked permissions */}
                                {permissionsState.data?.length
                                    ? (() => {
                                          const access = liveAccess();
                                          return (
                                              <div data-role-access-live>
                                                  <span>{$L.l1774}</span>
                                                  {m(RoleAccessBadge, { access, explain: true })}
                                                  {access.technical && !baseline.technical && (
                                                      <p data-role-access-warn>
                                                          <i class="vp:i-[tabler--alert-triangle]" />
                                                          {$L.l1773.replace("%a%", access.areas.join(", "))}
                                                      </p>
                                                  )}
                                              </div>
                                          );
                                      })()
                                    : null}
                                {/** Scopes & Permissions */}
                                <div class="vp:grid vp:gap-2">
                                    <span>{$L.l081}</span>
                                    {!permissionsState.touched ? (
                                        <div class="vp:grid vp:gap-2">
                                            {[0, 0, 0, 0].map(() => (
                                                <p class="vp:h-7 vp:rounded-md vp:bg-base-200"></p>
                                            ))}
                                        </div>
                                    ) : !permissionsState.data?.length ? (
                                        m(NoData, { state: permissionsState, mini: true })
                                    ) : (
                                        <ul>
                                            {permissionsState.data?.map((scope) => {
                                                const _expanded = scope._expanded,
                                                    selection = scope.selection,
                                                    size = selection.set.size,
                                                    selections = selection.get();
                                                return (
                                                    <li>
                                                        <button
                                                            data-scope-title
                                                            data-has-permissions={!!size}
                                                            onclick={() => (scope._expanded = !_expanded)}
                                                        >
                                                            <b>
                                                                {scope.label}
                                                                {TECHNICAL_AREAS[scope.key] && <em data-technical-scope>{$L.l1775}</em>}
                                                            </b>
                                                            <small>
                                                                ({size && <strong>{size}</strong>}/
                                                                {scope.permissions.length})
                                                            </small>
                                                            <i
                                                                class={
                                                                    _expanded
                                                                        ? "vp:i-[solar--alt-arrow-up-linear]"
                                                                        : "vp:i-[solar--alt-arrow-down-linear]"
                                                                }
                                                            />
                                                        </button>
                                                        {_expanded && (
                                                            <div data-permissions-list>
                                                                {scope.permissions.length > 1 && (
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
                                                                {scope.permissions.map((permission) => {
                                                                    const selected = selection.set.has(permission.key);
                                                                    return (
                                                                        <label>
                                                                            <input
                                                                                type="checkbox"
                                                                                class="vp:checkbox vp:checkbox-primary"
                                                                                checked={selected}
                                                                                onchange={() =>
                                                                                    selection?.set[
                                                                                        selected ? "delete" : "add"
                                                                                    ](permission.key)
                                                                                }
                                                                            />
                                                                            {permission.label}
                                                                        </label>
                                                                    );
                                                                })}
                                                            </div>
                                                        )}
                                                    </li>
                                                );
                                            })}
                                        </ul>
                                    )}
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
                    )}
                </article>
            );
        },
    };
};
