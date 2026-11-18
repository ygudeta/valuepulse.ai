import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { FormInput } from "@elements/FormInput";
import { ListSplice } from "@elements/ListSplice";
import { PageWrapper } from "@elements/PageWrapper";
import { PanelToggle } from "@elements/PanelToggle";
import { FormTextarea } from "@elements/FormTextarea";
import { SymbolSelect } from "@elements/SymbolSelect";
import { IndustryPicker } from "@modules/company/IndustryPicker";

export const CompanyUpdate: m.ClosureComponent = () => {
    /** Domains added from industry suggestions and not saved yet (shown as "New"). */
    const suggested = new Set<string>();
    const status = {
            load: { busy: false },
            save: { busy: false },
        },
        companyState = $U.http.document<VPTypeCompanies.CompanyFull>({
            path: $V.api.endpoints.companies.document,
            status: status.load,
        });
    return {
        view: () => {
            const company = (companyState.data || { id: "", departments: [] }) as VPTypeCompanies.CompanyFull;
            // Payment details live under company.payment (bank / holder / account).
            company.payment ??= {};
            const isBusy = status.save.busy || status.load.busy,
                canUpdateCompany = $U.auth.can($A.permissions.companyUpdate, $A.scopes.company);
            return m(
                PageWrapper,
                { className: "CompanyUpdate" },
                <section
                    class="vp:sh-container-sm"
                    oncreate={() => {
                        companyState.params.id = $V.user.me.company?.id;
                        companyState.get();
                    }}
                    data-scroll-content
                >
                    {/** Page Header */}
                    <div class="vp:sh-page-header">
                        {/** Title */}
                        <b data-pageheader-title>
                            <i class={$A.icons.ui.building} />
                            {$L.l035}
                        </b>
                        <h4 class="vp:text-ash">{$V.user.me.company?.name}</h4>
                        {/** Save */}
                        {canUpdateCompany && (
                            <button
                                disabled={isBusy}
                                class="vp:btn vp:btn-primary"
                                onclick={() =>
                                    $U.http
                                        .query({
                                            method: "PUT",
                                            body: company,
                                            url: $V.api.endpoints.companies.document,
                                            params: { id: company?.id },
                                            status: status.save,
                                        })
                                        .then(() => {
                                            suggested.clear();
                                            companyState.get();
                                            $U.auth.getAndSetUser();
                                            $U.toast.open({ type: "success", message: $L.l106 });
                                        })
                                }
                            >
                                <i class={status.save.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                {$L.l047}
                            </button>
                        )}
                    </div>
                    {companyState.touched && !companyState.data ? (
                        /** No Data */
                        m(NoData, { state: companyState })
                    ) : (
                        <fieldset
                            disabled={isBusy || !canUpdateCompany}
                            class={`vp:mb-6 vp:grid vp:gap-5 vp:rounded-xl vp:p-5 vp:pb-7 vp:shadow-xs ${isBusy ? "vp:skeleton" : "vp:bg-base-100/70"}`}
                        >
                            {/** Information */}
                            <div class="vp:grid vp:gap-5">
                                {m(PanelToggle, { title: $L.l099 })}
                                {/** Name */}
                                {m(FormInput, { title: $L.l064, target: company, field: "name", required: true })}
                                <div class="vp:join vp:*:flex-1">
                                    {/** Address */}
                                    {m(FormInput, {
                                        title: $L.l065,
                                        target: company,
                                        field: "address",
                                        required: true,
                                    })}
                                    {/** Phone */}
                                    {m(FormInput, { title: $L.l067, target: company, field: "phone", required: true })}
                                </div>
                                <div class="vp:join vp:*:flex-1">
                                    {/** Email */}
                                    {m(FormInput, {
                                        title: $L.l066,
                                        target: company,
                                        field: "email",
                                        required: true,
                                        type: "email",
                                    })}
                                    {/** Handle */}
                                    {m(FormInput, { title: $L.l068, target: company, field: "handle", required: true })}
                                </div>
                                {/** note */}
                                {m(FormTextarea, { title: $L.l069, target: company, field: "note" })}
                            </div>
                            {/** Payment */}
                            <div class="vp:grid vp:gap-5">
                                {m(PanelToggle, { title: $L.l100 })}
                                <div class="vp:join vp:*:flex-1">
                                    {/** Bank */}
                                    {m(FormInput, {
                                        title: $L.l070,
                                        target: company.payment,
                                        field: "bank",
                                        required: true,
                                    })}
                                    {/** Holder */}
                                    {m(FormInput, {
                                        title: $L.l071,
                                        target: company.payment,
                                        field: "holder",
                                        required: true,
                                    })}
                                    {/** Account */}
                                    {m(FormInput, {
                                        title: $L.l072,
                                        target: company.payment,
                                        field: "account",
                                        required: true,
                                    })}
                                </div>
                            </div>
                            {/** Industry: picks suggested domains for the list below */}
                            <div class="vp:grid vp:gap-5">
                                {m(PanelToggle, { title: $L.l775 })}
                                {m(IndustryPicker, {
                                    target: company,
                                    added: suggested,
                                    disabled: isBusy || !canUpdateCompany,
                                })}
                            </div>
                            {/** Domains */}
                            <div class="vp:grid vp:gap-5">
                                {m(PanelToggle, {
                                    title: (
                                        <>
                                            {$L.l073}
                                            <b class="vp:text-base vp:text-ash">
                                                {" "}
                                                - {company?.departments?.length || 0}
                                            </b>
                                        </>
                                    ),
                                    description: [$L.l101, $L.l064, $L.l078].join(", "),
                                })}
                                {company?.departments?.map((department, index) => (
                                    <div
                                        class="vp:join"
                                        key={department.id}
                                        data-new-domain={suggested.has(department.id) ? "true" : undefined}
                                        title={suggested.has(department.id) ? $L.l781 : undefined}
                                    >
                                        {/** Symbol */}
                                        {m(SymbolSelect, { target: department })}
                                        {/** Name */}
                                        {m(FormInput, {
                                            target: department,
                                            field: "name",
                                            placeholder: $L.l064,
                                            className: "vp:flex-2",
                                        })}
                                        {/** Acronym */}
                                        {m(FormInput, {
                                            target: department,
                                            field: "short",
                                            placeholder: $L.l078,
                                            className: "vp:flex-1",
                                        })}
                                        {/** Remove */}
                                        {canUpdateCompany && (
                                            <div>
                                                {m(ListSplice, {
                                                    index,
                                                    list: company.departments,
                                                    name: department.name,
                                                })}
                                            </div>
                                        )}
                                    </div>
                                ))}
                                {canUpdateCompany && (
                                    <button
                                        class="vp:btn vp:btn-sm"
                                        onclick={() =>
                                            company?.departments?.push({ id: $U.random.id(), name: "" } as never)
                                        }
                                    >
                                        <i class={$A.icons.ui.plus} />
                                        {$L.l046} {$L.l094}
                                    </button>
                                )}
                            </div>
                        </fieldset>
                    )}
                </section>,
            );
        },
    };
};
