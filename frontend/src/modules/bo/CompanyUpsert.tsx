import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { FormInput } from "@elements/FormInput";
import { FormToggle } from "@elements/FormToggle";
import { PanelToggle } from "@elements/PanelToggle";
import { industryCatalog } from "@modules/company/IndustryPicker";
import { FormTextarea } from "@elements/FormTextarea";
import { DialogControls } from "@elements/DialogControls";

interface CompanyUpsert extends VPTypeApp.DialogAttributes {
    entity?: VPTypeBO.Company;
    callback?: () => void;
}

export const CompanyUpsert: m.ClosureComponent<CompanyUpsert> = ({ attrs }) => {
    const { entity, callback } = attrs,
        saveStatus = { busy: false },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        companyState = $U.http.document<VPTypeBO.Company>({
            path: $V.api.endpoints.bo.companies.document,
            params: { id: entity?.id },
            status: attrs._status,
        }),
        companyGet = () => companyState.get().then((response) => $U.object.populate(payload, response)),
        payload = {
            name: "",
            email: "",
            phone: "",
            status: "active" as VPTypeEntities.Status,
            note: "",
            custodian: { name: "", email: "", phone: "" },
            /** New companies start with common domains plus this industry's domains. */
            industry: "" as string,
        },
        save = () =>
            $U.http
                .query({
                    method: entity ? "PUT" : "POST",
                    body: $U.object.clone(payload, (cloned: any) => {
                        cloned.owner = cloned.owner?.id || cloned.owner;
                    }),
                    url: entity ? $V.api.endpoints.bo.companies.document : $V.api.endpoints.bo.companies.collection,
                    params: entity ? { id: entity.id } : {},
                    status: saveStatus,
                })
                .then(() => {
                    $U.toast.open({ type: "success", message: payload.name + " : " + $L.l106 });
                    $U.dialog.close(attrs);
                    callback?.();
                });
    dialog._screen.size = "small";
    entity && companyGet();
    return {
        view: () => {
            const isBusy = attrs._status?.busy || saveStatus.busy;
            return (
                <article class={`CompanyUpsert ${companyState.loading ? "vp:skeleton" : ""}`.trim()}>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">
                                {entity ? $L.l044 : $L.l046} {$L.l035}
                            </h3>
                            {entity?.name && <p class="vp:text-xs vp:opacity-80">{entity.name}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {entity && companyState.touched && !companyState.data ? (
                        m(NoData, { state: companyState, className: "vp:pt-8" })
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
                                <div class="vp:grid vp:gap-5">
                                    {m(PanelToggle, { title: $L.l035, required: true })}
                                    {m(FormInput, { title: $L.l064, target: payload, field: "name", required: true })}
                                    <div class="vp:join vp:*:flex-1">
                                        {/** Email */}
                                        {m(FormInput, {
                                            title: $L.l066,
                                            target: payload,
                                            field: "email",
                                            required: true,
                                            type: "email",
                                        })}
                                        {/** Phone */}
                                        {m(FormInput, { title: $L.l067, target: payload, field: "phone" })}
                                    </div>
                                    {m(FormTextarea, { title: $L.l069, target: payload, field: "note" })}
                                    {/** Industry (new companies only: decides their starting domains) */}
                                    {!entity && (
                                        <label class="vp:floating-label">
                                            <span>{$L.l775}</span>
                                            <select
                                                class="vp:select vp:w-full"
                                                value={payload.industry}
                                                onchange={(e: Event) =>
                                                    (payload.industry = (e.target as HTMLSelectElement).value)
                                                }
                                            >
                                                <option value="">{$L.l777}</option>
                                                {industryCatalog()?.industries.map((i) => (
                                                    <option value={i.key}>{i.label}</option>
                                                ))}
                                            </select>
                                        </label>
                                    )}
                                </div>

                                <div class="vp:grid vp:gap-5">
                                    {m(PanelToggle, { title: $L.l203, required: true })}
                                    {m(FormInput, {
                                        title: $L.l064,
                                        target: payload.custodian,
                                        field: "name",
                                        required: true,
                                    })}
                                    <div class="vp:join vp:*:flex-1">
                                        {/** Email */}
                                        {m(FormInput, {
                                            title: $L.l066,
                                            target: payload.custodian,
                                            field: "email",
                                            required: true,
                                            type: "email",
                                        })}
                                        {/** Phone */}
                                        {m(FormInput, { title: $L.l067, target: payload.custodian, field: "phone" })}
                                    </div>
                                </div>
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
