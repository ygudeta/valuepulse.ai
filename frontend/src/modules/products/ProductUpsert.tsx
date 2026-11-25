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
import { RepositoryPick } from "@modules/repositories/RepositoryPick";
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
    dialog._screen.size = "small";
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
    return {
        view: () => {
            const isBusy = attrs._status?.busy || status.save.busy || status.generate.busy,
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
                                    required: true,
                                })}
                                {/** Name */}
                                {m(FormInput, { title: $L.l064, target: payload, field: "name", required: true })}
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
                                                onchange={() => (payload.sensitivity = v)}
                                            />
                                            <span data-sens={v}>{label}</span>
                                            <small>{hint}</small>
                                        </label>
                                    ))}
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
                                                            {m(RepositoryPick, {
                                                                anchor: (
                                                                    <button class="vp:btn vp:w-full vp:btn-sm">
                                                                        <i class={$A.icons.ui.plus} />
                                                                        {entity ? $L.l118 : $L.l046}
                                                                    </button>
                                                                ),
                                                                disable: (repository) =>
                                                                    payload.repository?.some(
                                                                        ({ id }) => id == repository.id,
                                                                    ),
                                                                onclick: (repository, { isFoundation }) => {
                                                                    if (isFoundation) {
                                                                        entity
                                                                            ? (payload.repository = [repository])
                                                                            : payload.repository.push(repository);
                                                                        return true;
                                                                    }
                                                                },
                                                                onPick: (connection /* , close */) => {
                                                                    payload.connection =
                                                                        connection as VPTypeConnections.ConnectionLight;
                                                                    //close();
                                                                },
                                                            })}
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
                                                            {m(EntityPick, {
                                                                path: $V.api.endpoints.products.collection,
                                                                params: { kit: "asset" },
                                                                from: "product",
                                                                anchor: (
                                                                    <button class="vp:btn vp:w-full vp:btn-sm">
                                                                        <i class={$A.icons.ui.plus} />
                                                                        {$L.l046}
                                                                    </button>
                                                                ),
                                                                disable: (product) =>
                                                                    payload.assets?.some(
                                                                        (asset) => asset.id == product.id,
                                                                    ),
                                                                profiles: {
                                                                    floating: {
                                                                        onclick: (asset /* , close */) => {
                                                                            payload.assets?.push(
                                                                                asset as VPTypeProducts.AssetLight,
                                                                            );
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
                                                                <button class="vp:btn vp:w-full vp:btn-sm">
                                                                    <i class={$A.icons.ui.plus} />
                                                                    {$L.l046}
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
                                                                <button class="vp:btn vp:w-full vp:btn-sm">
                                                                    <i class={$A.icons.ui.plus} />
                                                                    {$L.l046}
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
                                            <button disabled={isBusy} class="vp:btn vp:ml-auto" onclick={generate}>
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
                                        content: <p class="vp:max-w-40!">{$L.l210}</p>,
                                    })}
                                {/** Save */}
                                <button disabled={isBusy} class="vp:btn vp:btn-primary" onclick={save}>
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
