import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import { FormInput } from "@elements/FormInput";
import { FormTextarea } from "@elements/FormTextarea";
import { WorkflowProfile } from "@modules/workflows/WorkflowProfile";

interface WorkflowStage extends VPTypeApp.DialogAttributes {
    status: "approved" | "rejected";
    entity: VPTypeWorkflows.WorkflowLight;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const WorkflowStage: m.ClosureComponent<WorkflowStage> = ({ attrs }) => {
    const { status, entity } = attrs,
        submit = { busy: false },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        payload = {
            status,
            note: "",
            expiry: null,
        },
        callbacks = {
            update: () => {
                attrs.callbacks?.update?.(); //Update incoming
            },
            delete: () => {
                $U.dialog.close(attrs); //Close dialog
                attrs.callbacks?.delete?.(); //Delete incoming
            },
        },
        sumbit = () =>
            $U.http
                .query({
                    method: "PUT",
                    body: $U.object.clone(payload),
                    url: $V.api.endpoints.workflows.operate,
                    params: { id: entity.id },
                    status: submit,
                })
                .then(() => {
                    $U.toast.open({
                        type: "success",
                        message: entity.initiative + " : " + $A.safe.label("status", status),
                    });
                    $U.dialog.close(attrs);
                    callbacks.update();
                });
    dialog._screen.size = "tiny";
    return {
        view: () => {
            const isBusy = attrs._status?.busy || submit.busy,
                isApproval = status == "approved",
                title = isApproval ? $L.l176 : $L.l177;
            return (
                <article>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{title}</h3>
                            {<p class="vp:text-xs vp:opacity-80">{$L.l162}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <fieldset disabled={isBusy} class="vp:sh-record-grid">
                        {/** Workflow */}
                        {m(WorkflowProfile, { entity, profile: { callbacks } })}
                        {/** Expiry */}
                        {isApproval && m(FormInput, { title: $L.l179, target: payload, field: "expiry", type: "date" })}
                        {/** Note */}
                        {m(FormTextarea, {
                            title: $L.l069,
                            required: true,
                            target: payload,
                            field: "note",
                        })}
                    </fieldset>
                    <footer class={isBusy ? "vp:skeleton" : undefined}>
                        {/** Submit */}
                        <button
                            disabled={isBusy}
                            class={`vp:btn vp:ml-auto vp:text-white ${isApproval ? "vp:btn-success" : "vp:btn-error"}`}
                            onclick={sumbit}
                        >
                            <i
                                class={
                                    submit.busy
                                        ? $A.icons.ui.spinnerRing
                                        : isApproval
                                          ? $A.icons.ui.stamp
                                          : $A.icons.ui.banCircle
                                }
                            />
                            {title}
                        </button>
                    </footer>
                </article>
            );
        },
    };
};
