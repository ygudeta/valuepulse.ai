import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import { FormInput } from "@elements/FormInput";
import { FormTextarea } from "@elements/FormTextarea";
import { ThreadProfile } from "@modules/aichats/ThreadProfile";

interface ThreadUpdate extends VPTypeApp.DialogAttributes {
    entity: VPTypeAIChats.ThreadLight;
    callback?: () => void;
}

export const ThreadUpdate: m.ClosureComponent<ThreadUpdate> = ({ attrs }) => {
    const { entity, callback } = attrs,
        submit = { busy: false },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        payload = {
            name: entity.name,
            note: entity.note || "",
        },
        original = payload.note,
        update = () => {
            // the description is sent only when changed, so a rename never rewrites a generated one
            const body = { name: payload.name, ...(payload.note !== original && { note: payload.note }) };
            return $U.http
                .query({
                    method: "PATCH",
                    body,
                    url: $V.api.endpoints.threads.document,
                    params: { id: entity.id },
                    status: submit,
                })
                .then(() => {
                    // the open drawer's header reads this same object
                    Object.assign(entity, { name: body.name.trim().slice(0, 120) }, "note" in body && { note: payload.note.trim() });
                    $U.toast.open({
                        type: "success",
                        message: entity.name + " : " + $L.l106,
                    });
                    $U.dialog.close(attrs);
                    callback?.();
                });
        };
    dialog._screen.size = "tiny";
    return {
        view: () => {
            const isBusy = attrs._status?.busy || submit.busy;
            return (
                <article>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">
                                {$L.l044} : {$L.l266}
                            </h3>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <fieldset disabled={isBusy} class="vp:sh-record-grid">
                        {/** Thread */}
                        {m(ThreadProfile, { entity, profile: { link: false } })}
                        {/** Name */}
                        {m(FormInput, { title: $L.l064, target: payload, field: "name" })}
                        {/** Note */}
                        {m(FormTextarea, {
                            title: $L.l069,
                            target: payload,
                            field: "note",
                        })}
                    </fieldset>
                    <footer class={isBusy ? "vp:skeleton" : undefined}>
                        {/** Submit */}
                        <button disabled={isBusy} class="vp:btn vp:ml-auto vp:btn-primary" onclick={update}>
                            <i class={submit.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                            {$L.l047}
                        </button>
                    </footer>
                </article>
            );
        },
    };
};
