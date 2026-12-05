import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import { FormTextarea } from "@elements/FormTextarea";
import { ProductProfile } from "@modules/products/ProductProfile";

interface ProductStage extends VPTypeApp.DialogAttributes {
    status: VPTypeProducts.Lifecycle;
    entity: VPTypeProducts.CompoundLight;
    /** the ⋯ menu passes a single refresh callback */
    callback?: () => void;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const ProductStage: m.ClosureComponent<ProductStage> = ({ attrs }) => {
    const { status, entity } = attrs,
        submit = { busy: false },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        payload = {
            status,
            note: "",
        },
        callbacks = {
            update: () => {
                attrs.callbacks?.update?.(); //Update incoming
                attrs.callback?.(); //Refresh the list that opened it
            },
            delete: () => {
                $U.dialog.close(attrs); //Close dialog
                attrs.callbacks?.delete?.(); //Delete incoming
            },
        },
        save = () =>
            $U.http
                .query({
                    method: "PUT",
                    body: $U.object.clone(payload),
                    url: $V.api.endpoints.products.condition,
                    params: { id: entity.id },
                    status: submit,
                })
                .then(() => {
                    $U.toast.open({
                        type: "success",
                        message: entity.name + " : " + $A.safe.label("status", status),
                    });
                    $U.dialog.close(attrs);
                    callbacks.update();
                })
                .catch((e: any) => $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 }));
    dialog._screen.size = "tiny";
    return {
        view: () => {
            const isBusy = attrs._status?.busy || submit.busy,
                isCertify = status == "certified",
                isArchive = status == "archived",
                title = isCertify ? $L.l408 : isArchive ? $L.l409 : $L.l403;
            return (
                <article>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{title}</h3>
                            {<p class="vp:text-xs vp:opacity-80">{$L.l175}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <fieldset disabled={isBusy} class="vp:sh-record-grid">
                        {/** Product */}
                        {m(ProductProfile, { entity })}
                        {/** Note */}
                        {(isCertify || isArchive) &&
                            m(FormTextarea, {
                                title: $L.l069,
                                required: true,
                                target: payload,
                                field: "note",
                            })}
                    </fieldset>
                    <footer class={isBusy ? "vp:skeleton" : undefined}>
                        {/** Submit */}
                        {/* certify and archive need a note: the button waits for one */}
                        <button
                            disabled={isBusy || ((isCertify || isArchive) && !payload.note.trim())}
                            class={`vp:btn vp:ml-auto vp:text-white ${isCertify ? "vp:btn-success" : isArchive ? "vp:btn-secondary" : "vp:btn-neutral"}`}
                            onclick={save}
                        >
                            <i
                                class={
                                    submit.busy
                                        ? $A.icons.ui.spinnerRing
                                        : isCertify
                                          ? $A.icons.ui.rosetteBoldCheck
                                          : isArchive
                                            ? $A.icons.ui.archiveBold
                                            : $A.icons.ui.rosetteBold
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
