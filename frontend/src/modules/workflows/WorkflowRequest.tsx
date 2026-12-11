import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FormInput } from "@elements/FormInput";
import { EntityPick } from "@elements/EntityPick";
import { FormSelect } from "@elements/FormSelect";
import { BoxesSelect } from "@elements/BoxesSelect";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FormTextarea } from "@elements/FormTextarea";
import { RequiredField } from "@elements/RequiredField";
import { DialogControls } from "@elements/DialogControls";

interface WorkflowRequest extends VPTypeApp.DialogAttributes {
    product?: VPTypeProducts.CompoundLight;
    callback?: () => void;
}

export const WorkflowRequest: m.ClosureComponent<WorkflowRequest> = ({ attrs }) => {
    const { product, callback } = attrs,
        submit = { busy: false },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        payload = {
            product,
            initiative: "",
            justification: "",
            efficacy: "",
            expected: "roi" as "roi" | "saving" | undefined,
            roi: {
                money: { unit: null, value: null },
                time: { unit: null, value: null },
            },
            saving: {
                time: { unit: null, value: null },
                frequency: null,
                people: null,
            },
        },
        sumbit = () =>
            $U.http
                .query({
                    method: "POST",
                    body: $U.object.clone(payload, (cloned) => {
                        cloned.product = (cloned.product as any)?.id;
                        delete cloned.expected;
                    }),
                    url: $V.api.endpoints.workflows.collection,
                    status: submit,
                })
                .then(() => {
                    $U.toast.open({
                        type: "success",
                        message: payload.product?.name + " : " + $L.l125,
                    });
                    $U.dialog.close(attrs);
                    callback?.();
                });
    dialog._screen.size = "small";
    return {
        view: () => {
            const isBusy = attrs._status?.busy || submit.busy;
            return (
                <article>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l163}</h3>
                            {<p class="vp:text-xs vp:opacity-80">{$L.l583}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <fieldset disabled={isBusy} class="vp:sh-record-grid">
                        {/** Product */}
                        {m(EntityPick, {
                            target: payload,
                            field: "product",
                            path: $V.api.endpoints.products.collection,
                            from: "product",
                            title: $L.l175,
                            required: true,
                            profiles: { anchor: { border: true }, floating: { border: true } },
                        })}
                        {/** Initiative */}
                        {m(FormInput, { title: $L.l171, target: payload, field: "initiative", required: true })}
                        {/** Justification */}
                        {m(FormTextarea, {
                            title: $L.l172,
                            description: $L.l206,
                            required: true,
                            target: payload,
                            field: "justification",
                        })}
                        {/** Expected gain*/}
                        <div class="FormControl">
                            <span>
                                {$L.l567} {m(RequiredField)}
                            </span>
                            {m(BoxesSelect, {
                                target: payload,
                                field: "expected",
                                tone: "primary",
                                options: [
                                    {
                                        value: "roi",
                                        content: (isSelected) => (
                                            <>
                                                {m(EntityAvatar, {
                                                    symbol: $A.icons.columns.money,
                                                    border: true,
                                                    color: isSelected ? `var(${$A.colors.named.primary})` : undefined,
                                                })}
                                                <span>
                                                    {$L.l568}
                                                    <small>{$L.l569}</small>
                                                </span>
                                            </>
                                        ),
                                    },
                                    {
                                        value: "saving",
                                        content: (isSelected) => (
                                            <>
                                                {m(EntityAvatar, {
                                                    symbol: $A.icons.columns.timestamp,
                                                    border: true,
                                                    color: isSelected ? `var(${$A.colors.named.primary})` : undefined,
                                                })}
                                                <span>
                                                    {$L.l570}
                                                    <small>{$L.l571}</small>
                                                </span>
                                            </>
                                        ),
                                    },
                                ],
                            })}
                        </div>
                        {
                            /** ROI */
                            payload.expected == "roi" ? (
                                <>
                                    <div class="vp:join vp:*:flex-1">
                                        {/** Money */}
                                        {m(FormInput, {
                                            type: "number",
                                            title: $L.l572,
                                            placeholder: $L.l233,
                                            target: payload.roi.money,
                                            field: "value",
                                            required: true,
                                        })}
                                        {/** Currency */}
                                        {m(FormSelect, {
                                            title: $L.l232,
                                            target: payload.roi.money,
                                            field: "unit",
                                            options: $A.currencies,
                                            required: true,
                                        })}
                                    </div>
                                    <div class="vp:join vp:*:flex-1">
                                        {/** Time */}
                                        {m(FormInput, {
                                            type: "number",
                                            title: $L.l573,
                                            placeholder: $L.l235,
                                            target: payload.roi.time,
                                            field: "value",
                                            required: true,
                                        })}
                                        {/** Interval */}
                                        {m(FormSelect, {
                                            title: $L.l574,
                                            placeholder: $L.l234,
                                            target: payload.roi.time,
                                            field: "unit",
                                            options: $A.time.durations,
                                            required: true,
                                        })}
                                    </div>
                                </>
                            ) : (
                                /** Savings */
                                <>
                                    <div class="vp:join vp:*:flex-1">
                                        {/** Time */}
                                        {m(FormInput, {
                                            type: "number",
                                            title: $L.l575,
                                            placeholder: $L.l581,
                                            target: payload.saving.time,
                                            field: "value",
                                            required: true,
                                        })}
                                        {/** Unit */}
                                        {m(FormSelect, {
                                            title: $L.l576,
                                            target: payload.saving.time,
                                            field: "unit",
                                            options: $A.time.durations,
                                            required: true,
                                        })}
                                        {/** Frequency */}
                                        {m(FormSelect, {
                                            title: $L.l577,
                                            target: payload.saving,
                                            field: "frequency",
                                            options: $A.time.intervals,
                                            required: true,
                                            name: (item) => $L.l582 + " " + item.name,
                                        })}
                                    </div>
                                    {/** People impacted */}
                                    {m(FormInput, {
                                        type: "number",
                                        title: $L.l578,
                                        placeholder: $L.l579,
                                        target: payload.saving,
                                        field: "people",
                                        required: true,
                                    })}
                                </>
                            )
                        }
                        {/** Outcome (Efficacy) */}
                        {m(FormTextarea, {
                            title: $L.l174,
                            description: $L.l208,
                            required: true,
                            target: payload,
                            field: "efficacy",
                        })}
                    </fieldset>
                    <footer class={isBusy ? "vp:skeleton" : undefined}>
                        {/** Submit */}
                        <button disabled={isBusy} class="vp:btn vp:ml-auto vp:btn-primary" onclick={sumbit}>
                            <i class={submit.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.fileAdd} />
                            {$L.l580}
                        </button>
                    </footer>
                </article>
            );
        },
    };
};
