import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FormInput } from "@elements/FormInput";
import { EntityPick } from "@elements/EntityPick";
import { AIProviderProfile } from "./AIProviderProfile";
import { DialogControls } from "@elements/DialogControls";
import { AIComponentProfile } from "@modules/aimodels/AIComponentProfile";

interface AIModelUpdate extends VPTypeApp.DialogAttributes {
    entity: VPTypeAIModels.Component;
    fallback?: boolean;
    callback?: () => void;
}

export const AIModelUpdate: m.ClosureComponent<AIModelUpdate> = ({ attrs }) => {
    const { entity, fallback, callback } = attrs,
        stores = { providers: {} },
        status = {
            save: { busy: false },
            generate: { busy: false },
        },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        payload = {
            model: undefined as undefined | VPTypeAIModels.Model,
            provider: undefined as undefined | VPTypeAIModels.Provider,
            settings: {},
        },
        save = () =>
            $U.http
                .query({
                    method: "POST",
                    body: {
                        model: payload.model?.id,
                        settings: payload.settings,
                    },
                    url: $V.api.endpoints.aimodels.components,
                    params: { id: entity.id },
                    status: status.save,
                })
                .then(() => {
                    $U.toast.open({
                        type: "success",
                        message: entity.name + " : " + $L.l106,
                    });
                    callback?.();
                    $U.dialog.close(attrs);
                });
    dialog._screen.size = "tiny";
    $U.object.populate(payload, $U.object.clone(entity));
    return {
        view: () => {
            const isBusy = attrs._status?.busy || status.save.busy,
                payloadModel = payload.model;
            return (
                <article>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{fallback ? $L.l719 : $L.l710}</h3>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <fieldset disabled={isBusy} class="vp:sh-record-grid">
                        {/** Component */}
                        {m(AIComponentProfile, { entity, profile: { bold: true } })}
                        {/** Model */}
                        {m(EntityPick, {
                            target: payload,
                            field: "model",
                            arrow: true,
                            store: stores.providers,
                            placement: "right",
                            path: $V.api.endpoints.aimodels.providers,
                            from: "aimodel",
                            title: $L.l616,
                            required: true,
                            item: (provider, close) => {
                                provider._stateModels ||
                                    (provider._stateModels = $U.http.collection({
                                        path: $V.api.endpoints.aimodels.models,
                                        params: {
                                            id: provider.id,
                                        },
                                    }));
                                return m(EntityPick, {
                                    store: provider,
                                    placement: "right",
                                    path: $V.api.endpoints.aimodels.models,
                                    params: { id: provider.id },
                                    from: "aimodel",
                                    anchor: m(AIProviderProfile, {
                                        entity: provider as VPTypeAIModels.Provider,
                                        profile: {
                                            arrow: true,
                                        },
                                    }),
                                    disable: (model) => payload.model?.id == model.id,
                                    profiles: {
                                        floating: {
                                            onclick: (model) => {
                                                payload.model = model;
                                                payload.provider = provider as VPTypeAIModels.Provider;
                                                close();
                                            },
                                        },
                                    },
                                });
                            },
                        })}
                        {/** Counts */}
                        <small class="vp:opacity-70">{payloadModel?.description}</small>
                        {payloadModel && (
                            <div class="vp:rounded-lg vp:border vp:border-base-content/9 vp:bg-warning/3">
                                <table class="vp:table vp:table-xs">
                                    {/** Tokens */}
                                    <thead>
                                        <tr>
                                            <th colspan="2" class="vp:text-xs">
                                                {$L.l713}
                                            </th>
                                        </tr>
                                    </thead>
                                    <tbody>
                                        <tr>
                                            <td>{$L.l718}</td>
                                            <th>{$U.number.humanized(payloadModel.limits.context)}</th>
                                        </tr>
                                        <tr>
                                            <td>{$L.l714}</td>
                                            <th>{$U.number.humanized(payloadModel.limits.input) || "-"}</th>
                                        </tr>
                                        <tr>
                                            <td>{$L.l715}</td>
                                            <th>{$U.number.humanized(payloadModel.limits.output) || "-"}</th>
                                        </tr>
                                    </tbody>
                                    {/** Costs */}
                                    <thead>
                                        <tr>
                                            <th colspan="2" class="vp:text-xs">
                                                {$L.l712}
                                            </th>
                                        </tr>
                                    </thead>
                                    <tbody>
                                        <tr>
                                            <td>{$L.l714}</td>
                                            <th>${$U.number.fixed(payloadModel.costs.input)}</th>
                                        </tr>
                                        <tr>
                                            <td>{$L.l715}</td>
                                            <th>${$U.number.fixed(payloadModel.costs.output)}</th>
                                        </tr>
                                        <tr>
                                            <td>{$L.l716}</td>
                                            {payloadModel.costs.reason ? (
                                                <th>${$U.number.fixed(payloadModel.costs.reason)}</th>
                                            ) : (
                                                <th>-</th>
                                            )}
                                        </tr>
                                        <tr>
                                            <td>{$L.l717}</td>
                                            {payloadModel.costs.cache ? (
                                                <th>${$U.number.fixed(payloadModel.costs.cache)}</th>
                                            ) : (
                                                <th>-</th>
                                            )}
                                        </tr>
                                    </tbody>
                                </table>
                            </div>
                        )}
                        {/** Provider */}
                        {payload.provider && (
                            <div class="FormControl">
                                <span>{$L.l711}</span>
                                {m(AIProviderProfile, { entity: payload.provider, profile: { truncate: true } })}
                            </div>
                        )}
                        {/** Settings */}
                        {payload?.provider?.settings?.map(({ key, label, required }) =>
                            m(FormInput, {
                                title: label,
                                target: payload.settings,
                                field: key,
                                required,
                            }),
                        )}
                    </fieldset>
                    <footer class={isBusy ? "vp:skeleton" : undefined}>
                        {/** Save */}
                        <button disabled={isBusy} class="vp:btn vp:ml-auto vp:btn-primary" onclick={save}>
                            <i class={status.save.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                            {$L.l047}
                        </button>
                    </footer>
                </article>
            );
        },
    };
};
