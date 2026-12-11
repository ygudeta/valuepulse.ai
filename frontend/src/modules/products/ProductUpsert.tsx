import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { FormInput } from "@elements/FormInput";
import { FormToggle } from "@elements/FormToggle";
import { ListSplice } from "@elements/ListSplice";
import { EntityPick } from "@elements/EntityPick";
import { PanelToggle } from "@elements/PanelToggle";
import { BoxesSelect } from "@elements/BoxesSelect";
import { FormTextarea } from "@elements/FormTextarea";
import { EntityAvatar } from "@elements/EntityAvatar";
import { UserProfile } from "@modules/users/UserProfile";
import { DialogControls } from "@elements/DialogControls";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ProductProfile } from "@modules/products/ProductProfile";
import {
    InlineRepositoryPick,
    InlineAssetPick,
    type PickTable,
    type PickAsset,
    loadTables,
    loadAssets,
    loadDomains,
    suggestFrom,
    invalidatePickCache,
} from "@modules/products/DataPicker";
import { RepositoryProfile } from "@modules/repositories/RepositoryProfile";

interface ProductUpsert extends VPTypeApp.DialogAttributes {
    entity?: VPTypeProducts.CompoundLight;
    callback?: () => void;
}

export const ProductUpsert: m.ClosureComponent<ProductUpsert> = ({ attrs }) => {
    let generated = null as null | VPTypeProducts.CompoundFull;
    const { entity, callback } = attrs,
        status = {
            save: { busy: false },
            generate: { busy: false },
        },
        panelsOpened = !entity,
        isKit360 = attrs.entity?.kit == "360",
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        productState = $U.http.document<VPTypeProducts.CompoundFull>({
            //path: $V.api.endpoints.products.document,
            path: $V.api.isProto
                ? isKit360
                    ? $V.api.endpoints.products[360]
                    : $V.api.endpoints.products.document
                : $V.api.endpoints.products.document,
            params: { id: entity?.id },
            status: attrs._status,
        }),
        payload = {
            name: "",
            status: "active",
            department: null as null | VPTypeProducts.BaseFull["department"],
            kit: isKit360 ? "360" : "asset",
            /** Who finds it and how its data is given (Access › Domains legend) */
            sensitivity: "internal" as "internal" | "confidential" | "restricted",
            note: "" as undefined | string,
            approvals: [] as VPTypeProducts.BaseFull["approvals"],
            custodians: [] as VPTypeProducts.BaseFull["custodians"],
            /** 360 */
            assets: [] as VPTypeProducts.ThreeSixtyFull["assets"],
            /** Asset */
            connection: null as null | VPTypeProducts.AssetFull["connection"],
            repository: [] as Array<VPTypeProducts.AssetFull["repository"]>,
        },
        payloadGet = () =>
            $U.object.clone(payload, (cloned) => {
                Object.assign(cloned, {
                    department: cloned?.department?.id,
                    connection: cloned.kit == "asset" ? cloned?.connection?.id : undefined,
                    repository: cloned.kit == "asset" ? cloned?.repository?.map(({ id }) => id) : undefined,
                    assets: cloned.kit == "360" ? cloned?.assets?.map(({ id }) => id) : undefined,
                    // Several tables at once: each keeps its own suggested level unless the person picked one
                    // (one PII table used to make every table Restricted).
                    sensitivityByRepository: perTableApplies() ? { ...perTable } : undefined,
                    custodians: cloned?.custodians?.map(({ id }) => id),
                    approvals: cloned?.approvals?.map((approval) => {
                        (approval.signatory as any) = approval?.signatory?.id;
                        return approval;
                    }),
                });
            }),
        save = () =>
            $U.http
                .query({
                    method: entity
                        ? "PUT" //Edit
                        : "POST", //Add
                    body: payloadGet(),
                    url: entity
                        ? $V.api.endpoints.products.document //Edit
                        : $V.api.endpoints.products.collection, //Add
                    params: {
                        kit: payload.kit,
                        ...(entity ? { id: entity.id } : {}),
                    },
                    status: status.save,
                })
                .then(() => {
                    invalidatePickCache();
                    $U.toast.open({
                        type: "success",
                        message: payload.name + " : " + $L.l106,
                    });
                    $U.dialog.close(attrs);
                    callback?.();
                }),
        generate = () =>
            $U.http
                .query({
                    url: $V.api.endpoints.products.generate,
                    method: "POST",
                    status: status.generate,
                    body: {
                        id: entity?.id,
                        ...payloadGet(),
                        note: undefined,
                    },
                    params: { kit: payload.kit },
                })
                .then((response) => {
                    generated = (response.data || response) as VPTypeProducts.CompoundFull;
                    payload.name = generated.name;
                    payload.note = generated.note;
                });
    dialog._screen.size = "big";
    // taller than the default box, so long table lists show without scrolling
    dialog._screen.className = "vp:max-h-[94dvh]";
    let canSetSensitivity = !entity;
    entity &&
        productState.get().then((response: any) => {
            response.repository = [response.repository];
            $U.object.populate(payload, response);
        });
    entity &&
        $U.http
            .query({ url: `/products/${entity.id}/audience`, method: "GET" } as any)
            .then((r: any) => {
                const a = r?.data ?? r;
                payload.sensitivity = a?.sensitivity ?? "internal";
                canSetSensitivity = !!a?.canChange;
            })
            .catch(() => undefined)
            .finally(() => m.redraw());
    /** "+ Add" pickers open inside the form */
    let repoAdding = false,
        assetAdding = false,
        sensTouched = !!entity,
        domainAuto = "";
    /**
     * Create only: who will be able to open it (General access), as the server will set it — by sensitivity, PII
     * columns in the picked tables and the company's access default — so it isn't a surprise after publishing.
     */
    let openDefault: { generalAccess: "company" | "restricted"; reason: string } | null = null,
        openDefaultKey = "";
    const loadOpenDefault = () => {
        if (entity) return;
        const ids =
            payload.kit == "360"
                ? payload.assets.map((a: any) => `asset=${encodeURIComponent(String(a.id))}`)
                : payload.repository.map((r: any) => `repository=${encodeURIComponent(String(r?.id))}`);
        const key = `${payload.sensitivity}|${ids.join("&")}`;
        if (key == openDefaultKey) return;
        openDefaultKey = key;
        $U.http
            .query<any>({
                url: `/products/general-access/default?sensitivity=${payload.sensitivity}&${ids.join("&")}`,
                method: "GET",
                background: true,
            } as any)
            .then((r: any) => key == openDefaultKey && ((openDefault = r?.data ?? r), m.redraw()))
            .catch(() => undefined);
    };
    /** Suggested level per picked table (asset kit, create only) */
    let perTable: Record<string, "internal" | "confidential" | "restricted"> = {};
    const perTableApplies = () =>
        !entity && payload.kit == "asset" && !sensTouched && payload.repository.length > 1 && !!Object.keys(perTable).length;
    /** After a pick: fill domain and sensitivity from the data until the person changes them (create only) */
    const picked = async () => {
        if (entity) return;
        const ids =
            payload.kit == "360"
                ? payload.assets.map((a: any) => String(a.id))
                : payload.repository.map((r: any) => String(r?.id));
        const [tables, assets, domains] = await Promise.all([
            payload.kit == "asset" ? loadTables().catch(() => []) : Promise.resolve([]),
            loadAssets().catch(() => []),
            loadDomains($V.user.me.company?.id).catch(() => []),
        ]);
        const sug = ids.length ? suggestFrom(payload.kit as any, ids, tables, assets, domains) : null;
        if (sug && !sensTouched) payload.sensitivity = sug.sensitivity;
        perTable = {};
        if (payload.kit == "asset")
            ids.forEach((id) => (perTable[id] = suggestFrom("asset", [id], tables, assets, domains).sensitivity));
        const current = (payload.department as any)?.id;
        if (sug?.domainId && (!current || current == domainAuto)) {
            const d =
                assets.find((x) => x.department?.id == sug.domainId)?.department ??
                domains.find((x) => x.id == sug.domainId);
            d && ((payload.department = d as any), (domainAuto = sug.domainId));
        }
        m.redraw();
    };
    // the person creating it owns it unless they pick others
    !entity && !payload.custodians.length && $V.user.me?.id && payload.custodians.push($V.user.me as any);
    return {
        view: () => {
            /** What still blocks publishing, in form order (shown beside Save) */
            const missing = [
                    payload.kit == "360" ? !payload.assets.length && $L.l5194 : !payload.repository.length && $L.l5193,
                    (entity || payload.kit == "360") && !payload.name?.trim() && $L.l5198,
                    !payload.department && $L.l5195,
                    // new products only: older ones may have been saved without these
                    !entity && !payload.approvals.length && $L.l5196,
                    !entity && !payload.custodians.length && $L.l5197,
                ].filter(Boolean) as Array<string>,
                isBusy = attrs._status?.busy || status.save.busy || status.generate.busy,
                canListUsers = $U.auth.can($A.permissions.usersList, $A.scopes.users);
            return (
                <article class={`ProductUpsert ${productState.loading ? "vp:skeleton" : ""}`.trim()}>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l498}</h3>
                            {entity?.name && <p class="vp:text-xs vp:opacity-80">{entity.name}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {entity && productState.touched && !productState.data ? (
                        /** No Data */
                        m(NoData, { state: productState, className: "vp:pt-8" })
                    ) : (
                        /** Upsert Form */
                        <>
                            <fieldset disabled={isBusy} class="vp:sh-record-grid">
                                {/** Kit */}
                                {!!entity ||
                                    m(BoxesSelect, {
                                        mark: true,
                                        target: payload,
                                        field: "kit",
                                        tone: "primary",
                                        options: [
                                            {
                                                value: "asset",
                                                content: (isSelected) => (
                                                    <>
                                                        {m(EntityAvatar, {
                                                            symbol: $A.icons.repository.table,
                                                            border: true,
                                                            color: isSelected
                                                                ? `var(${$A.colors.named.primary})`
                                                                : undefined,
                                                        })}
                                                        <span>
                                                            {$L.l159}
                                                            <small>{$L.l500}</small>
                                                        </span>
                                                    </>
                                                ),
                                            },
                                            {
                                                value: "360",
                                                content: (isSelected) => (
                                                    <>
                                                        {m(EntityAvatar, {
                                                            symbol: $A.icons.repository[360],
                                                            border: true,
                                                            color: isSelected
                                                                ? `var(${$A.colors.named.primary})`
                                                                : undefined,
                                                        })}
                                                        <span>
                                                            {$L.l160}
                                                            <small>{$L.l499}</small>
                                                        </span>
                                                    </>
                                                ),
                                            },
                                        ],
                                    })}
                                {/** Status */}
                                {m(FormToggle, {
                                    target: payload,
                                    field: "status",
                                    positive: "active",
                                    negative: "disabled",
                                    title: $L.l485,
                                    description: $L.l486,
                                })}
                                {/** Name */}
                                {m(FormInput, {
                                    title: $L.l064,
                                    target: payload,
                                    field: "name",
                                    // new assets are named after each table on the server
                                    required: !!entity || payload.kit == "360",
                                    description: !entity && payload.kit == "asset" ? $L.l5191 : undefined,
                                })}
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
                                {/** Sensitivity: who finds it, how its data is given */}
                                <fieldset data-sens-pick disabled={!canSetSensitivity || isBusy}>
                                    <legend>{$L.l1475}</legend>
                                    {(
                                        [
                                            ["internal", $L.l1468, $L.l5127],
                                            ["confidential", $L.l1469, $L.l5128],
                                            ["restricted", $L.l960, $L.l5129],
                                        ] as const
                                    ).map(([v, label, hint]) => (
                                        <label data-checked={payload.sensitivity == v ? "true" : undefined}>
                                            <input
                                                type="radio"
                                                name="sensitivity"
                                                value={v}
                                                checked={payload.sensitivity == v}
                                                // click (not change) so re-picking the suggested level also counts as a choice
                                                onclick={() => ((payload.sensitivity = v), (sensTouched = true))}
                                            />
                                            <span data-sens={v}>{label}</span>
                                            <small>{hint}</small>
                                        </label>
                                    ))}
                                    {!entity && (loadOpenDefault(), openDefault) && (
                                        <small class="vp:col-span-full vp:text-xs" data-open-default>
                                            <i
                                                class={`${openDefault.generalAccess == "restricted" ? "vp:i-[hugeicons--lock]" : "vp:i-[hugeicons--building-03]"} vp:mr-1 vp:align-middle`}
                                            />
                                            {openDefault.generalAccess == "company"
                                                ? $L.l6257
                                                : openDefault.reason == "pii"
                                                  ? $L.l6259
                                                  : openDefault.reason == "company"
                                                    ? $L.l6260
                                                    : $L.l6258}{" "}
                                            <span class="vp:opacity-70">{$L.l6261}</span>
                                        </small>
                                    )}
                                    {perTableApplies() && (
                                        <small class="vp:col-span-full vp:text-xs vp:opacity-70">
                                            {$L.l6050.replace(
                                                "%list%",
                                                payload.repository
                                                    .map(
                                                        (t: any) =>
                                                            `${t?.name ?? t?.id}: ${
                                                                { internal: $L.l1468, confidential: $L.l1469, restricted: $L.l960 }[
                                                                    perTable[String(t?.id)] ?? "internal"
                                                                ]
                                                            }`,
                                                    )
                                                    .join(", "),
                                            )}
                                        </small>
                                    )}
                                </fieldset>
                                {/** Note */}
                                {m(FormTextarea, {
                                    title: $L.l069,
                                    target: payload,
                                    field: "note",
                                    className: generated ? "vp:[&_textarea]:sh-text-gradient-linear" : undefined,
                                })}
                                {/** Repository */}
                                {payload.kit == "asset" && (
                                    <div class="vp:grid vp:gap-3">
                                        {m(PanelToggle, {
                                            title: (
                                                <>
                                                    {$L.l042}
                                                    <b class="vp:text-base vp:text-ash">
                                                        {" "}
                                                        - {payload.repository.length}
                                                    </b>
                                                </>
                                            ),
                                            required: true,
                                            lockOpen: !payload.repository.length,
                                            description: entity ? $L.l500 : $L.l330,
                                        })}
                                        <table>
                                            <tbody>
                                                {/** List */}
                                                {payload.repository.map((repository, index) => (
                                                    <tr key={repository.id}>
                                                        <td class="vp:pb-3">
                                                            {/** Repository */}
                                                            {m(RepositoryProfile, {
                                                                entity: repository,
                                                                profile: { alternate: true },
                                                            })}
                                                        </td>
                                                        <td class="vp:pb-3 vp:text-right">
                                                            {/** Remove */}
                                                            {m(ListSplice, {
                                                                index,
                                                                name: repository.name,
                                                                list: payload.repository,
                                                                small: true,
                                                            })}
                                                        </td>
                                                    </tr>
                                                ))}
                                                {/** Add */}
                                                {$U.auth.can($A.permissions.connectionsList, $A.scopes.connections) && (
                                                    <tr>
                                                        <td colspan="3">
                                                            {repoAdding ? (
                                                                m(InlineRepositoryPick, {
                                                                    selected: payload.repository.map((r: any) =>
                                                                        String(r?.id),
                                                                    ),
                                                                    close: () => (repoAdding = false),
                                                                    onpick: (row) => {
                                                                        const t = row as PickTable;
                                                                        entity
                                                                            ? (payload.repository = [t.node])
                                                                            : payload.repository.push(t.node);
                                                                        payload.connection = {
                                                                            id: t.connection.id,
                                                                            name: t.connection.name,
                                                                        } as any;
                                                                        picked();
                                                                    },
                                                                })
                                                            ) : (
                                                                <button
                                                                    type="button"
                                                                    class="vp:btn vp:w-fit vp:btn-sm"
                                                                    onclick={() => (repoAdding = true)}
                                                                >
                                                                    <i class={$A.icons.ui.plus} />
                                                                    {entity ? $L.l118 : $L.l5185}
                                                                </button>
                                                            )}
                                                        </td>
                                                    </tr>
                                                )}
                                            </tbody>
                                        </table>
                                    </div>
                                )}
                                {/** Assets */}
                                {payload.kit == "360" && (
                                    <div class="vp:grid vp:gap-3">
                                        {m(PanelToggle, {
                                            title: (
                                                <>
                                                    {$L.l169}
                                                    <b class="vp:text-base vp:text-ash"> - {payload.assets.length}</b>
                                                </>
                                            ),
                                            required: true,
                                            lockOpen: !payload.assets.length,
                                            description: $L.l499,
                                        })}
                                        <table>
                                            <tbody>
                                                {/** List */}
                                                {payload.assets.map((asset, index) => (
                                                    <tr key={asset.id}>
                                                        <td class="vp:pb-3">
                                                            {/** Custodian */}
                                                            {m(ProductProfile, {
                                                                entity: asset,
                                                                profile: { border: true },
                                                            })}
                                                        </td>
                                                        <td class="vp:pb-3 vp:text-right">
                                                            {/** Remove */}
                                                            {m(ListSplice, {
                                                                index,
                                                                name: asset.name,
                                                                list: payload.assets,
                                                                small: true,
                                                            })}
                                                        </td>
                                                    </tr>
                                                ))}
                                                {/** Add */}
                                                {$U.auth.can($A.permissions.productsList, $A.scopes.products) && (
                                                    <tr>
                                                        <td colspan="3">
                                                            {assetAdding ? (
                                                                m(InlineAssetPick, {
                                                                    selected: payload.assets.map((a: any) =>
                                                                        String(a.id),
                                                                    ),
                                                                    close: () => (assetAdding = false),
                                                                    onpick: (row) => {
                                                                        payload.assets.push((row as PickAsset).node);
                                                                        picked();
                                                                    },
                                                                })
                                                            ) : (
                                                                <button
                                                                    type="button"
                                                                    class="vp:btn vp:w-fit vp:btn-sm"
                                                                    onclick={() => (assetAdding = true)}
                                                                >
                                                                    <i class={$A.icons.ui.plus} />
                                                                    {$L.l5186}
                                                                </button>
                                                            )}
                                                        </td>
                                                    </tr>
                                                )}
                                            </tbody>
                                        </table>
                                    </div>
                                )}
                                {/** Approvers */}
                                <div class="vp:grid vp:gap-3">
                                    {m(PanelToggle, {
                                        title: (
                                            <>
                                                {$L.l197}
                                                <b class="vp:text-base vp:text-ash"> - {payload.approvals.length}</b>
                                            </>
                                        ),
                                        required: true,
                                        opened: panelsOpened,
                                        lockOpen: !payload.approvals.length,
                                        description: [$L.l201, $L.l202].join(", "),
                                    })}
                                    <table>
                                        <tbody>
                                            {/** List */}
                                            {payload.approvals.map((approver, index) => {
                                                const { signatory } = approver;
                                                return (
                                                    <tr key={signatory.id}>
                                                        <td class="vp:pb-3">
                                                            {/** Signatory */}
                                                            {m(UserProfile, {
                                                                entity: signatory,
                                                            })}
                                                        </td>
                                                        <td class="vp:px-3 vp:pb-3">
                                                            {m(FormInput, {
                                                                target: approver,
                                                                field: "sla",
                                                                type: "number",
                                                                placeholder: $L.l202,
                                                                className: "vp:[&_label]:input-sm vp:max-w-32",
                                                            })}
                                                        </td>
                                                        <td class="vp:pb-3 vp:text-right">
                                                            {/** Remove */}
                                                            {m(ListSplice, {
                                                                index,
                                                                name: signatory.name,
                                                                list: payload.approvals,
                                                                small: true,
                                                            })}
                                                        </td>
                                                    </tr>
                                                );
                                            })}
                                            {/** Add */}
                                            {canListUsers && (
                                                <tr>
                                                    <td colspan="3">
                                                        {m(EntityPick, {
                                                            path: $V.api.endpoints.users.collection,
                                                            from: "user",
                                                            anchor: (
                                                                <button class="vp:btn vp:w-fit vp:btn-sm">
                                                                    <i class={$A.icons.ui.plus} />
                                                                    {$L.l5187}
                                                                </button>
                                                            ),
                                                            disable: (user) =>
                                                                payload.approvals?.some(
                                                                    ({ signatory }) => signatory.id == user.id,
                                                                ) || false,
                                                            profiles: {
                                                                floating: {
                                                                    onclick: (user /* , close */) => {
                                                                        payload.approvals?.push({
                                                                            signatory: user as VPTypeUsers.UserLight,
                                                                            sla: 12,
                                                                            step: payload.approvals.length,
                                                                        });
                                                                        //close?.();
                                                                    },
                                                                },
                                                            },
                                                        })}
                                                    </td>
                                                </tr>
                                            )}
                                        </tbody>
                                    </table>
                                </div>
                                {/** Owners */}
                                <div class="vp:grid vp:gap-3">
                                    {m(PanelToggle, {
                                        title: (
                                            <>
                                                {$L.l198}
                                                <b class="vp:text-base vp:text-ash"> - {payload.custodians.length}</b>
                                            </>
                                        ),
                                        required: true,
                                        opened: panelsOpened,
                                        lockOpen: !payload.custodians.length,
                                        description: $L.l203,
                                    })}
                                    <table>
                                        <tbody>
                                            {/** List */}
                                            {payload.custodians.map((custodian, index) => (
                                                <tr key={custodian.id}>
                                                    <td class="vp:pb-3">
                                                        {/** Custodian */}
                                                        {m(UserProfile, {
                                                            entity: custodian,
                                                        })}
                                                    </td>
                                                    <td class="vp:pb-3 vp:text-right">
                                                        {/** Remove */}
                                                        {m(ListSplice, {
                                                            index,
                                                            name: custodian.name,
                                                            list: payload.custodians,
                                                            small: true,
                                                        })}
                                                    </td>
                                                </tr>
                                            ))}
                                            {/** Add */}
                                            {canListUsers && (
                                                <tr>
                                                    <td colspan="3">
                                                        {m(EntityPick, {
                                                            path: $V.api.endpoints.users.collection,
                                                            from: "user",
                                                            anchor: (
                                                                <button class="vp:btn vp:w-fit vp:btn-sm">
                                                                    <i class={$A.icons.ui.plus} />
                                                                    {$L.l5188}
                                                                </button>
                                                            ),
                                                            disable: (user) =>
                                                                payload.custodians?.some(
                                                                    (custodian) => custodian.id == user.id,
                                                                ) || false,
                                                            profiles: {
                                                                floating: {
                                                                    onclick: (user /* , close */) => {
                                                                        payload.custodians?.push(
                                                                            user as VPTypeUsers.UserLight,
                                                                        );
                                                                        /* close?.(); */
                                                                    },
                                                                },
                                                            },
                                                        })}
                                                    </td>
                                                </tr>
                                            )}
                                        </tbody>
                                    </table>
                                </div>
                            </fieldset>
                            <footer class={isBusy ? "vp:skeleton" : undefined}>
                                {/** Generate */}
                                {$U.auth.can($A.permissions.productFormGenerate, $A.scopes.products, entity) &&
                                    m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: (
                                            <button disabled={isBusy} class="vp:btn vp:btn-ghost" onclick={generate}>
                                                <i
                                                    class={
                                                        status.generate.busy
                                                            ? $A.icons.ui.spinnerRing
                                                            : $A.icons.ui.aiGenerate
                                                    }
                                                />
                                                {$L.l209}
                                            </button>
                                        ),
                                        content: <p class="vp:max-w-48!">{$L.l210}</p>,
                                    })}
                                {/** Save */}
                                {missing.length > 0 && (
                                    <small data-missing class="vp:ml-auto">
                                        <i class="vp:i-[hugeicons--information-circle]" />
                                        {$L.l5192.replace(
                                            "%list%",
                                            missing.length > 1
                                                ? missing.slice(0, -1).join(", ") + $L.l5199 + missing.at(-1)
                                                : missing[0],
                                        )}
                                    </small>
                                )}
                                <button
                                    disabled={isBusy || missing.length > 0}
                                    class={`vp:btn vp:btn-primary ${missing.length ? "" : "vp:ml-auto"}`.trim()}
                                    onclick={save}
                                >
                                    <i class={status.save.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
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
