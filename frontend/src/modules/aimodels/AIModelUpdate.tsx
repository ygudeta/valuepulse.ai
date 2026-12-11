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

/** "Anthropic: Claude Sonnet 5.5" → "Claude Sonnet 5.5" (only a "Provider: " prefix, never "gpt-oss:20b") */
const shortName = (name?: string) => (name || "").replace(/^[^:]+:\s+/, "");

interface AIModelUpdate extends VPTypeApp.DialogAttributes {
    entity: VPTypeAIModels.Component;
    fallback?: boolean;
    callback?: () => void;
}

export const AIModelUpdate: m.ClosureComponent<AIModelUpdate> = ({ attrs }) => {
    const { entity, fallback, callback } = attrs,
        stores = { providers: {} },
        status = { save: { busy: false } },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        ownModel = fallback ? entity.source == "company" : entity.source == "override",
        ownTokens = fallback ? entity.maxTokensSource == "company" : entity.maxTokensSource == "override",
        payload = {
            /** undefined = keep the inherited model */
            model: (ownModel ? entity.model : undefined) as undefined | VPTypeAIModels.Model,
            providerId: (ownModel ? entity.provider?.id : undefined) as undefined | string,
            limits: { maxTokens: ownTokens && entity.maxTokens ? String(entity.maxTokens) : "" } as Record<string, string>,
        },
        maxTokens = () => {
            const n = parseInt(payload.limits.maxTokens, 10);
            return Number.isFinite(n) ? n : undefined;
        },
        tokensInvalid = () => {
            const n = maxTokens();
            return payload.limits.maxTokens.trim() != "" && (n == undefined || n < 256 || n > 64000);
        },
        done = () => {
            $U.toast.open({ type: "success", message: entity.name + " : " + $L.l106 });
            callback?.();
            $U.dialog.close(attrs);
        },
        save = () => {
            if (tokensInvalid()) return;
            const tokens = maxTokens();
            // nothing set here any more: remove the override so the component follows its inherited model again
            if (!payload.model && !tokens)
                return ownModel || ownTokens
                    ? $U.http
                          .query({ method: "DELETE", url: $V.api.endpoints.aimodels.components, params: { id: entity.id }, status: status.save })
                          .then(done)
                    : $U.dialog.close(attrs);
            return $U.http
                .query({
                    method: "POST",
                    body: {
                        model: payload.model?.id,
                        providerId: payload.model ? payload.providerId : undefined,
                        settings: tokens ? { maxTokens: tokens } : undefined,
                    },
                    url: $V.api.endpoints.aimodels.components,
                    params: { id: entity.id },
                    status: status.save,
                })
                .then(done);
        };
    dialog._screen.size = "small";
    return {
        view: () => {
            const isBusy = attrs._status?.busy || status.save.busy,
                model = payload.model,
                shown = model || entity.inherited?.model;
            return (
                <article class="AIModelUpdate" data-ai-simple>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{fallback ? $L.l1846 : $L.l1866}</h3>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <fieldset disabled={isBusy} class="vp:sh-record-grid">
                        {/** Component */}
                        {m(AIComponentProfile, { entity, profile: { bold: true } })}
                        {/** What it runs on without an override */}
                        <p data-ai-inherited>
                            <small>{$L.l1856}</small>
                            <b>{shortName(entity.inherited?.model?.name)}</b>
                            <small>{entity.inherited?.sourceLabel}</small>
                        </p>
                        {/** Model */}
                        {m(EntityPick, {
                            target: payload,
                            field: "model",
                            arrow: true,
                            search: true,
                            store: stores.providers,
                            // below the field, so each provider's models have room to open on its right
                            placement: "bottom-start",
                            path: $V.api.endpoints.aimodels.providers,
                            from: "aimodel",
                            title: $L.l1857,
                            item: (provider, close) => {
                                provider._stateModels ||
                                    (provider._stateModels = $U.http.collection({
                                        path: $V.api.endpoints.aimodels.models,
                                        params: { id: provider.id },
                                    }));
                                return m(EntityPick, {
                                    store: provider,
                                    placement: "right",
                                    path: $V.api.endpoints.aimodels.models,
                                    params: { id: provider.id },
                                    from: "aimodel",
                                    anchor: m(AIProviderProfile, {
                                        entity: provider as VPTypeAIModels.Provider,
                                        profile: { arrow: true },
                                    }),
                                    search: true,
                                    disable: (option) => payload.model?.id == option.id && payload.providerId == provider.id,
                                    profiles: {
                                        floating: {
                                            onclick: (option) => {
                                                payload.model = option;
                                                payload.providerId = provider.id;
                                                close();
                                            },
                                        },
                                    },
                                });
                            },
                        })}
                        {model ? (
                            <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost vp:justify-self-start" onclick={() => ((payload.model = undefined), (payload.providerId = undefined))}>
                                <i class={$A.icons.ui.cancelX} />
                                {$L.l1858}
                            </button>
                        ) : (
                            <small class="vp:opacity-60">
                                {$L.l1865}: {shortName(entity.inherited?.model?.name)}
                            </small>
                        )}
                        {/** Max output tokens */}
                        {m(FormInput, {
                            type: "number",
                            title: $L.l1859,
                            target: payload.limits,
                            field: "maxTokens",
                            min: 256,
                            max: 64000,
                            placeholder: $L.l1852,
                            description: $L.l1860,
                        })}
                        {/** Limits and pricing of the model it will run on */}
                        {shown && (
                            <div class="vp:rounded-lg vp:border vp:border-base-content/9 vp:bg-warning/3">
                                <table class="vp:table vp:table-xs">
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
                                            <th>{$U.number.humanized(shown.limits?.context) || "-"}</th>
                                        </tr>
                                        <tr>
                                            <td>{$L.l715}</td>
                                            <th>{$U.number.humanized(shown.limits?.output) || "-"}</th>
                                        </tr>
                                    </tbody>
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
                                            <th>${$U.number.fixed(shown.costs?.input)}</th>
                                        </tr>
                                        <tr>
                                            <td>{$L.l715}</td>
                                            <th>${$U.number.fixed(shown.costs?.output)}</th>
                                        </tr>
                                        <tr>
                                            <td>{$L.l717}</td>
                                            <th>{shown.costs?.cache ? `$${$U.number.fixed(shown.costs.cache)}` : "-"}</th>
                                        </tr>
                                    </tbody>
                                </table>
                            </div>
                        )}
                    </fieldset>
                    <footer class={isBusy ? "vp:skeleton" : undefined}>
                        <button disabled={isBusy || tokensInvalid()} class="vp:btn vp:ml-auto vp:btn-primary" onclick={save}>
                            <i class={status.save.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                            {$L.l047}
                        </button>
                    </footer>
                </article>
            );
        },
    };
};
