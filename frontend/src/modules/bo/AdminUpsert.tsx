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

interface AdminUpsert extends VPTypeApp.DialogAttributes {
    entity?: VPTypeBO.Admin;
    callback?: () => void;
}

export const AdminUpsert: m.ClosureComponent<AdminUpsert> = ({ attrs }) => {
    const { entity, callback } = attrs,
        saveStatus = { busy: false },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        adminState = $U.http.document<VPTypeBO.Admin>({
            path: $V.api.endpoints.bo.admins.document,
            params: { id: entity?.id },
            status: attrs._status,
        }),
        adminGet = () => adminState.get().then((response) => $U.object.populate(payload, response)),
        payload = {
            name: "",
            email: "",
            phone: "",
            status: "active" as VPTypeEntities.Status,
            note: "",
        },
        save = () =>
            $U.http
                .query({
                    method: entity ? "PUT" : "POST",
                    body: payload,
                    url: entity ? $V.api.endpoints.bo.admins.document : $V.api.endpoints.bo.admins.collection,
                    params: entity ? { id: entity.id } : {},
                    status: saveStatus,
                })
                .then(() => {
                    $U.toast.open({ type: "success", message: payload.name + " : " + $L.l106 });
                    $U.dialog.close(attrs);
                    callback?.();
                });
    dialog._screen.size = "small";
    entity && adminGet();
    return {
        view: () => {
            const isBusy = attrs._status?.busy || saveStatus.busy;
            return (
                <article class={`AdminUpsert ${adminState.loading ? "vp:skeleton" : ""}`.trim()}>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">
                                {entity ? $L.l044 : $L.l046} {$L.l744}
                            </h3>
                            {entity?.name && <p class="vp:text-xs vp:opacity-80">{entity.name}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {entity && adminState.touched && !adminState.data ? (
                        m(NoData, { state: adminState, className: "vp:pt-8" })
                    ) : (
                        <>
                            <fieldset disabled={isBusy} class="vp:sh-record-grid">
                                {m(FormToggle, {
                                    target: payload,
                                    field: "status",
                                    positive: "active",
                                    negative: "disabled",
                                    title: $L.l485,
                                    description: $L.l486,
                                    required: true,
                                })}
                                {m(FormInput, { title: $L.l064, target: payload, field: "name", required: true })}
                                <div class="vp:join vp:*:flex-1">
                                    {m(FormInput, {
                                        title: $L.l066,
                                        target: payload,
                                        field: "email",
                                        required: true,
                                        type: "email",
                                    })}
                                    {m(FormInput, { title: $L.l067, target: payload, field: "phone" })}
                                </div>
                                {m(FormTextarea, { title: $L.l069, target: payload, field: "note" })}
                            </fieldset>
                            <footer class={isBusy ? "vp:skeleton" : undefined}>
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
