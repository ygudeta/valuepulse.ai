import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { DialogControls } from "@elements/DialogControls";

type Provider = VPTypeAIModels.Provider;

const READY = new Set(["platform", "configured", "connected", "running"]);
const isSecret = (key: string) => /key|secret|token|password|credential/i.test(key);

/** Status label for a provider: what an admin needs to know before picking its models */
export const providerStatus = (status?: string) =>
    status == "platform"
        ? $L.l1901 // the platform's own provider
        : status == "connected"
        ? $L.l1871 // via the Databricks connection
        : status == "running"
          ? $L.l1872
          : status == "configured"
            ? $L.l1873
            : status == "invalid"
              ? $L.l1874
              : status == "offline"
                ? $L.l1875
                : $L.l1876;

/**
 * Model providers the AI Models page can use: connect one (key, workspace or server address), check it, and its
 * models become available to override any AI component.
 */
export const AIProvidersDialog: m.ClosureComponent<VPTypeApp.DialogAttributes & { callback?: () => void }> = ({ attrs }) => {
    let open = undefined as undefined | string,
        filter = "";
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        state = $U.http.collection<Provider>({ path: $V.api.endpoints.aimodels.providers }),
        form = {} as Record<string, Record<string, string>>,
        status = {} as Record<string, { busy: boolean; ok?: boolean; message?: string }>,
        load = () => state.get({ drop: true }),
        save = (provider: Provider) => {
            const s = (status[provider.id] = { busy: true });
            return $U.http
                .query({
                    method: "PUT",
                    url: $V.api.endpoints.aimodels.providerSettings,
                    params: { id: provider.id },
                    body: { settings: form[provider.id] || {} },
                })
                .then(() => test(provider))
                .catch(() => Object.assign(s, { busy: false, ok: false, message: $L.l1877 }));
        },
        test = (provider: Provider) => {
            const s = (status[provider.id] = { busy: true });
            return $U.http
                .query<{ ok: boolean; message: string }>({
                    method: "POST",
                    url: $V.api.endpoints.aimodels.providerTest,
                    params: { id: provider.id },
                })
                .then((r) => Object.assign(s, { busy: false, ok: !!r?.ok, message: r?.message }))
                .catch(() => Object.assign(s, { busy: false, ok: false, message: $L.l1877 }))
                .finally(() => (load(), attrs.callback?.()));
        };
    dialog._screen.size = "medium";
    load();
    return {
        view: () => {
            const needle = filter.trim().toLowerCase(),
                providers = (state.data || []).filter((p) => !needle || p.name.toLowerCase().includes(needle));
            return (
                <article class="AIProvidersDialog">
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l1878}</h3>
                            <small class="vp:opacity-70">{$L.l1879}</small>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <section>
                        <label class="vp:input vp:input-sm vp:w-full">
                            <i class={$A.icons.ui.searchLens} />
                            <input
                                type="search"
                                placeholder={$L.l1880}
                                value={filter}
                                oninput={(e: InputEvent) => (filter = (e.target as HTMLInputElement).value)}
                            />
                        </label>
                        <ul data-providers>
                            {providers.map((provider) => {
                                const ready = READY.has(provider.status || ""),
                                    isOpen = open == provider.id,
                                    s = status[provider.id],
                                    values = (form[provider.id] ||= {});
                                return (
                                    <li key={provider.id} data-provider-open={isOpen ? "on" : undefined}>
                                        <button type="button" data-provider-row onclick={() => (open = isOpen ? undefined : provider.id)}>
                                            {m(EntityAvatar, {
                                                src: provider.image,
                                                border: true,
                                                symbol: $A.icons.ui.brain,
                                                opacity: "0%",
                                            })}
                                            <span>
                                                <b>{provider.name}</b>
                                                <small>{$U.text.ellipsis(provider.description, 110)}</small>
                                            </span>
                                            <em data-provider-status={ready ? "ready" : provider.status}>{providerStatus(provider.status)}</em>
                                            <i class={isOpen ? $A.icons.ui.chevronUp : $A.icons.ui.chevronDown} />
                                        </button>
                                        {isOpen && (
                                            <div data-provider-form>
                                                {provider.settings.map(({ key, label, required }) => (
                                                    <label class="vp:floating-label">
                                                        <span>
                                                            {label}
                                                            {required ? " *" : ""}
                                                        </span>
                                                        <input
                                                            class="vp:input vp:input-sm vp:w-full"
                                                            type={isSecret(key) ? "password" : "text"}
                                                            autocomplete="off"
                                                            placeholder={
                                                                isSecret(key) && ready ? $L.l1881 : label + (required ? "" : ` (${$L.l1882})`)
                                                            }
                                                            value={values[key] || ""}
                                                            oninput={(e: InputEvent) => (values[key] = (e.target as HTMLInputElement).value)}
                                                        />
                                                    </label>
                                                ))}
                                                <div data-provider-actions>
                                                    {s?.message && (
                                                        <span data-provider-result={s.ok ? "ok" : "fail"}>
                                                            <i class={s.ok ? $A.icons.ui.checkBadge : $A.icons.ui.info} />
                                                            {s.message}
                                                        </span>
                                                    )}
                                                    <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" disabled={s?.busy} onclick={() => test(provider)}>
                                                        {$L.l1883}
                                                    </button>
                                                    <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={s?.busy} onclick={() => save(provider)}>
                                                        <i class={s?.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                                        {$L.l1884}
                                                    </button>
                                                </div>
                                            </div>
                                        )}
                                    </li>
                                );
                            })}
                        </ul>
                    </section>
                </article>
            );
        },
    };
};
