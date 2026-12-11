import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { FormImage } from "@elements/FormImage";
import { FormInput } from "@elements/FormInput";
import { FormToggle } from "@elements/FormToggle";
import { EntityPick } from "@elements/EntityPick";
import { FormSelect } from "@elements/FormSelect";
import { PanelToggle } from "@elements/PanelToggle";
import { DialogControls } from "@elements/DialogControls";

interface UserUpsert extends VPTypeApp.DialogAttributes {
    entity?: VPTypeUsers.UserLight;
    callback?: () => void;
}

export const UserUpsert: m.ClosureComponent<UserUpsert> = ({ attrs }) => {
    const { entity, callback } = attrs,
        panelsOpened = !entity,
        saveStatus = { busy: false },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        userState = $U.http.document<VPTypeUsers.UserFull>({
            path: $V.api.endpoints.users.document,
            params: { id: entity?.id },
            status: attrs._status,
        }),
        rolesState = $U.http.collection<VPTypeRoles.RoleFull>({
            path: $V.api.endpoints.roles.collection,
            status: attrs._status,
        }),
        userGet = () => userState.get().then((response) => $U.object.populate(payload, response)),
        payload = {
            name: "",
            status: "active",
            email: "",
            image: null,
            department: null,
            role: { id: null },
        },
        // checked here first so an empty or mistyped form says what's wrong instead of "Something went wrong"
        errors: { name?: string; email?: string; role?: string } = {},
        validate = () => {
            delete errors.name;
            delete errors.email;
            delete errors.role;
            if (!payload.name?.trim()) errors.name = $L.l6013;
            if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(payload.email?.trim() ?? "")) errors.email = $L.l6014;
            if (!payload.role?.id) errors.role = $L.l6015;
            return !errors.name && !errors.email && !errors.role;
        },
        save = () => (validate() ? send() : undefined),
        send = () =>
            $U.http
                .query({
                    method: entity
                        ? "PUT" //Edit
                        : "POST", //Add
                    body: $U.object.clone(payload, (cloned: any) => {
                        cloned.department = cloned?.department?.id;
                        cloned.role = cloned?.role?.id;
                        cloned?.image?.startsWith?.("http") && (cloned.image = null);
                    }),
                    url: entity
                        ? $V.api.endpoints.users.document //Edit
                        : $V.api.endpoints.users.collection, //Add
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
                })
                // the request already showed its message (e.g. "… already has an account."); don't leave it unhandled
                .catch(() => undefined);
    dialog._screen.size = "small";
    entity && userGet();
    rolesState.get();
    return {
        view: () => {
            const isBusy = attrs._status?.busy || saveStatus.busy,
                role = rolesState.data?.find(({ id }) => id == payload.role.id);
            return (
                <article class={`UserUpsert ${userState.loading ? "vp:skeleton" : ""}`.trim()}>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">
                                {entity ? $L.l044 : $L.l046} {$L.l196}
                            </h3>
                            {entity?.name && <p class="vp:text-xs vp:opacity-80">{entity.name}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {entity && userState.touched && !userState.data ? (
                        /** No Data */
                        m(NoData, { state: userState, className: "vp:pt-8" })
                    ) : (
                        /** Upsert Form */
                        <>
                            <fieldset disabled={isBusy} class="vp:sh-record-grid">
                                {/** Image */}
                                {m(FormImage, { target: payload, field: "image", title: $L.l134, edit: !!entity })}
                                {/** Status */}
                                {m(FormToggle, {
                                    target: payload,
                                    field: "status",
                                    positive: "active",
                                    negative: "disabled",
                                    title: $L.l485,
                                    description: $L.l6016,
                                    required: true,
                                })}
                                {/** Name */}
                                <div class="vp:grid vp:gap-1">
                                    {m(FormInput, { title: $L.l064, target: payload, field: "name", required: true })}
                                    {errors.name && <small class="vp:text-xs vp:text-error">{errors.name}</small>}
                                </div>
                                {/** Email */}
                                <div class="vp:grid vp:gap-1">
                                    {m(FormInput, {
                                        title: $L.l204,
                                        target: payload,
                                        field: "email",
                                        required: true,
                                        type: "email",
                                    })}
                                    {errors.email && <small class="vp:text-xs vp:text-error">{errors.email}</small>}
                                </div>
                                {/** Department */}
                                {m(EntityPick, {
                                    target: payload,
                                    field: "department",
                                    path: $V.api.endpoints.companies.document,
                                    params: { id: $V.user.me.company?.id },
                                    from: "department",
                                    title: $L.l094,
                                    required: true,
                                    attached: "departments",
                                    profiles: { anchor: { border: true }, floating: { border: true } },
                                })}
                                {/** Role */}
                                <div class="vp:grid vp:gap-1">
                                    {m(FormSelect, {
                                        title: $L.l093,
                                        target: payload.role,
                                        field: "id",
                                        required: true,
                                        options: rolesState.data,
                                    })}
                                    {errors.role && <small class="vp:text-xs vp:text-error">{errors.role}</small>}
                                </div>
                                {/** Scopes & Permissions */}
                                <div class="vp:grid vp:gap-4">
                                    {m(PanelToggle, { title: $L.l081, opened: panelsOpened })}
                                    {role ? (
                                        <ol data-scope-permissions>
                                            {role?.scopes.map(({ label, permissions }) => (
                                                <li>
                                                    <b>{label}</b>
                                                    <ul>
                                                        {permissions.map(({ label }) => (
                                                            <li>
                                                                <i class={$A.icons.ui.tick} /> {label}
                                                            </li>
                                                        ))}
                                                    </ul>
                                                </li>
                                            ))}
                                        </ol>
                                    ) : (
                                        <small class="vp:opacity-50">{$L.l133}</small>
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
