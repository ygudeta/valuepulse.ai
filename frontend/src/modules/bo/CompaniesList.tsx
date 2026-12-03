import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSort } from "@elements/ListSort";
import { BOLinks } from "@elements/BOLinks";
import { ListSelect } from "@elements/ListSelect";
import { ListSearch } from "@elements/ListSearch";
import { ListDelete } from "@elements/ListDelete";
import { ListFilter } from "@elements/ListFilter";
import { PageWrapper } from "@elements/PageWrapper";
import { ListPaginate } from "@elements/ListPaginate";
import { SkeletonTable } from "@elements/SkeletonTable";
import { FloatingPopper } from "@elements/FloatingPopper";
import { CompanyUpsert } from "@modules/bo/CompanyUpsert";
import { CompanyProfile } from "@modules/bo/CompanyProfile";
import { CreatedProfile } from "./CreatedProfile";
import { DialogControls } from "@elements/DialogControls";

/** The API sends UTC times without a zone (timestamp columns); read them as UTC. */
const utc = (s: string) => new Date(/[zZ]|[+-]\d\d:?\d\d$/.test(s) ? s : s + "Z");

/** Provider support: open an organisation that has granted access, with a reason (shown in its audit log). */
interface OpenOrganisation extends VPTypeApp.DialogAttributes {
    companyId: number;
    name: string;
    until: string;
}
const OpenOrganisation: m.ClosureComponent<OpenOrganisation> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "small";
    let reason = "",
        busy = false,
        error = "";
    const open = async () => {
        busy = true;
        error = "";
        const r = await fetch(`${$V.api.endpoints.root}/bo/support/${attrs.companyId}/enter`, {
            method: "POST",
            credentials: "include",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ reason }),
        }).catch(() => null);
        if (r?.ok) return window.location.assign("/");
        error = (await r?.json().catch(() => null))?.message || $L.l5690;
        busy = false;
        m.redraw();
    };
    return {
        view: () => (
            <article data-open-org>
                <header>
                    <div>
                        <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l5686}</h3>
                        <p class="vp:text-xs vp:opacity-80">
                            {attrs.name} · {$L.l5689.replace("%s", utc(attrs.until).toLocaleString())}
                        </p>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <label>
                    {$L.l5687}
                    <textarea rows={3} value={reason} oninput={(e: Event) => (reason = (e.target as HTMLTextAreaElement).value)} />
                </label>
                {error && <p data-error>{error}</p>}
                <footer>
                    <button class="vp:btn vp:ml-auto vp:btn-primary" disabled={busy || reason.trim().length < 5} onclick={open}>
                        {$L.l5688}
                    </button>
                </footer>
            </article>
        ),
    };
};

export const CompaniesList: m.ClosureComponent = () => {
    // only once the profile has loaded: on a direct link it arrives after this runs (the server checks access anyway)
    $V.user.me.id && !$V.user.me.isBO && m.route.set($V.routes.list.home);
    const companiesState = $U.http.collection<VPTypeBO.Company>({
            path: $V.api.endpoints.bo.companies.collection,
            route: $V.routes.list.boCompanies,
            params: $V.routes.resolved.args,
        }),
        getFreshList = () => (companiesState.get({ drop: true }), loadGrants()),
        grants = {} as Record<string, { expiresAt: string; note?: string }>,
        loadGrants = () =>
            fetch(`${$V.api.endpoints.root}/bo/support`, { credentials: "include" })
                .then((r) => (r.ok ? r.json() : {}))
                .then((g) => { for (const k of Object.keys(grants)) delete grants[k]; Object.assign(grants, g || {}); m.redraw(); })
                .catch(() => {}),
        callbacks = {
            update: getFreshList,
            delete: getFreshList,
        },
        filterOptions = [
            {
                field: "status",
                title: $L.l040,
                options: [
                    { id: "active", name: $A.safe.label("status", "active"), color: "success" },
                    { id: "disabled", name: $A.safe.label("status", "disabled"), color: "error" },
                ],
                allowed: () => true,
            },
        ];
    getFreshList();
    return {
        view: () => {
            const selections = companiesState.selection?.get();
            return m(
                PageWrapper,
                { className: "CompaniesList" },
                <section class="vp:sh-container-lg" data-scroll-content>
                    <div class="vp:sh-page-header">
                        {m(BOLinks)}
                        {m(ListSearch, { state: companiesState })}
                        <div data-pageheader-tools>
                            <div class="vp:join vp:opacity-80">
                                {m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button
                                            class="vp:btn vp:join-item vp:btn-square vp:btn-error"
                                            disabled={!selections?.any}
                                            onclick={() =>
                                                $U.dialog.open(ListDelete, {
                                                    title: $L.l742,
                                                    field: "companies",
                                                    from: "company",
                                                    callback: callbacks.delete,
                                                    path: $V.api.endpoints.bo.companies.collection,
                                                    entities: selections?.list,
                                                })
                                            }
                                        >
                                            <i class={$A.icons.ui.delete} />
                                        </button>
                                    ),
                                    content: $L.l117,
                                })}
                                {m(ListFilter, { state: companiesState, options: filterOptions })}
                                {m(ListSort, {
                                    state: companiesState,
                                    options: [
                                        { value: "name", title: $L.l064 },
                                        { value: "created", title: $L.l089 },
                                        { value: "status", title: $L.l040 },
                                    ],
                                })}
                            </div>
                            <button
                                class="vp:btn vp:btn-primary"
                                onclick={() => $U.dialog.open(CompanyUpsert, { callback: callbacks.update })}
                            >
                                <i class={$A.icons.ui.plus} />
                                {$L.l046}
                            </button>
                        </div>
                    </div>
                    {!companiesState.touched ? (
                        m(SkeletonTable)
                    ) : !companiesState.data?.length ? (
                        m(NoData, { state: companiesState })
                    ) : (
                        <div class="vp:sh-list-table">
                            <table class="vp:table">
                                <thead>
                                    <tr>
                                        <td>{m(ListSelect, { state: companiesState })}</td>
                                        <td>{$L.l035}</td>
                                        <td>{$L.l203}</td>
                                        <td>{$L.l089}</td>
                                        <td>{$L.l5664}</td>
                                        <td>{$L.l061}</td>
                                    </tr>
                                </thead>
                                <tbody>
                                    {companiesState.data?.map((company) => {
                                        const { custodian, name, owner, created } = company;
                                        return (
                                            <tr
                                                data-no-details
                                                class={
                                                    companiesState.selection?.set.has(company.id)
                                                        ? "vp:sh-selected-item"
                                                        : undefined
                                                }
                                            >
                                                <td>{m(ListSelect, { state: companiesState, item: company })}</td>
                                                {/** Company */}
                                                <td class="vp:font-medium vp:whitespace-nowrap">
                                                    {m(CompanyProfile, { entity: company, profile: { bold: true } })}
                                                </td>
                                                {/** Custodian */}
                                                <td>
                                                    {m(FloatingPopper, {
                                                        options: { mode: "tooltip", placement: "right" },
                                                        anchor: (
                                                            <div class="vp:sh-row-profile">
                                                                <div class="vp:sh-row-info">
                                                                    <p>
                                                                        <span class="vp:font-semibold">
                                                                            {custodian?.name}
                                                                        </span>
                                                                        <i class={$A.icons.ui.info} />
                                                                    </p>
                                                                    <small>{custodian?.email}</small>
                                                                </div>
                                                            </div>
                                                        ),
                                                        content: (
                                                            <div>
                                                                <b>
                                                                    {name}
                                                                    <small>{$L.l203}</small>
                                                                </b>
                                                                <small>
                                                                    <b>{custodian?.email}</b>
                                                                    <small>{custodian.phone}</small>
                                                                </small>
                                                            </div>
                                                        ),
                                                    })}
                                                </td>
                                                {/** Created (Owner / Date) */}
                                                <td>{m(CreatedProfile, { owner, created })}</td>
                                                {/** Provider support access */}
                                                <td data-support-cell>
                                                    {company.companyId && grants[String(company.companyId)] ? (
                                                        <>
                                                            <small>
                                                                {$L.l5689.replace(
                                                                    "%s",
                                                                    utc(grants[String(company.companyId)].expiresAt).toLocaleString(undefined, {
                                                                        month: "short",
                                                                        day: "numeric",
                                                                        hour: "2-digit",
                                                                        minute: "2-digit",
                                                                    }),
                                                                )}
                                                            </small>
                                                            <button
                                                                type="button"
                                                                class="vp:btn vp:btn-xs vp:btn-primary"
                                                                data-open-org-button
                                                                onclick={() =>
                                                                    $U.dialog.open(OpenOrganisation as any, {
                                                                        companyId: company.companyId,
                                                                        name,
                                                                        until: grants[String(company.companyId)].expiresAt,
                                                                    } as any)
                                                                }
                                                            >
                                                                {$L.l5688}
                                                            </button>
                                                        </>
                                                    ) : (
                                                        <small class="vp:opacity-60">{$L.l5690}</small>
                                                    )}
                                                </td>
                                                {/** Options */}
                                                <td>
                                                    {m(FloatingPopper, {
                                                        options: { trigger: "hover", placement: "bottom-end" },
                                                        anchor: (
                                                            <button class="vp:btn vp:join-item vp:btn-square vp:cursor-default vp:text-base vp:btn-sm">
                                                                <i class={$A.icons.ui.dotsThree} />
                                                            </button>
                                                        ),
                                                        content: (
                                                            <ul class="vp:sh-menu vp:text-smx">
                                                                <li>
                                                                    <button
                                                                        class="vp:text-primary"
                                                                        onclick={() =>
                                                                            $U.dialog.open(CompanyUpsert, {
                                                                                entity: company,
                                                                                callback: callbacks.update,
                                                                            })
                                                                        }
                                                                    >
                                                                        <i class={$A.icons.ui.edit} />
                                                                        {$L.l044}
                                                                    </button>
                                                                </li>
                                                                <li>
                                                                    <button
                                                                        class="vp:text-error"
                                                                        onclick={() =>
                                                                            $U.dialog.open(ListDelete, {
                                                                                callback: callbacks?.delete,
                                                                                title: $L.l742,
                                                                                field: "companies",
                                                                                from: "company",
                                                                                entities: [company],
                                                                                path: $V.api.endpoints.bo.companies
                                                                                    .collection,
                                                                            })
                                                                        }
                                                                    >
                                                                        <i class={$A.icons.ui.delete} />
                                                                        {$L.l045}
                                                                    </button>
                                                                </li>
                                                            </ul>
                                                        ),
                                                    })}
                                                </td>
                                            </tr>
                                        );
                                    })}
                                </tbody>
                            </table>
                        </div>
                    )}
                    {m(ListPaginate, { state: companiesState })}
                </section>,
            );
        },
    };
};
