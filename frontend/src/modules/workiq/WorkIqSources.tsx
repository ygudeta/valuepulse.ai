import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { connectors, connectorIcon, ConnectorsDialog } from "@modules/home/Connectors";

/**
 * Where PulseIQ looks, as in PulseIQ's own + menu: Auto (it decides: company sources, the web, your apps), or only
 * Enterprise (company files and catalog), or only Web Search. A named product (Product ›) is always the one used.
 */
export type SourcesState = { mode: "auto" | "enterprise" | "websearch" };
export const researchOf = (s: SourcesState) =>
    s.mode == "enterprise" ? "enterprise" : s.mode == "websearch" ? "web" : "auto";

/** The + button and its menu (Enterprise, Web Search, Connectors ›, Product ›) */
export const WorkIqSourcesButton: m.Component<{
    state: SourcesState;
    /** Product › Data product (360) or Asset */
    product: (kit: "360" | "asset") => void;
    disabled?: boolean;
}> = {
    oninit: () => {
        if (!connectors.loaded) connectors.load();
    },
    view: ({ attrs: { state, product, disabled } }) =>
        m(FloatingPopper, {
            options: { placement: "top-start", arrow: true },
            anchor: (
                <button
                    type="button"
                    data-sources-plus
                    class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm"
                    disabled={disabled}
                    title={$L.l2112}
                >
                    <i class="vp:i-[solar--add-circle-linear] vp:text-lg" />
                </button>
            ),
            content: (close: () => void) => (
                <ul class="vp:sh-menu" data-sources-menu>
                    {/** modes: switches, the menu stays open */}
                    <li>
                        <button
                            data-menu-toggle
                            onclick={() => (state.mode = state.mode == "enterprise" ? "auto" : "enterprise")}
                        >
                            <i class={$A.icons.ui.building} />
                            <span>{$L.l424}</span>
                            <span data-switch data-on={state.mode == "enterprise" ? "" : undefined} />
                        </button>
                    </li>
                    <li>
                        <button
                            data-menu-toggle
                            onclick={() => (state.mode = state.mode == "websearch" ? "auto" : "websearch")}
                        >
                            <i class={$A.icons.ui.globe} />
                            <span>{$L.l423}</span>
                            <span data-switch data-on={state.mode == "websearch" ? "" : undefined} />
                        </button>
                    </li>
                    <li data-menu-divider />
                    {/** connected apps, in a flyout */}
                    <li>
                        {m(FloatingPopper, {
                            options: { placement: "right-start" },
                            anchor: (
                                <button data-menu-flyout>
                                    <i class="vp:i-[hugeicons--plug-socket]" />
                                    <span>{$L.l2876}</span>
                                    <span data-app-stack>
                                        {connectors.connected
                                            .filter((c) => c.status == "connected")
                                            .slice(0, 3)
                                            .map((c) => (
                                                <i class={connectorIcon[c.provider] ?? connectorIcon.custom} />
                                            ))}
                                    </span>
                                    <i data-flyout-chevron class="vp:i-[solar--alt-arrow-right-linear]" />
                                </button>
                            ),
                            content: (closeFlyout: () => void) => {
                                const apps = connectors.connected.filter((c) => c.status == "connected");
                                return (
                                    <div data-connectors-flyout>
                                        <ul class="vp:sh-menu">
                                            {apps.map((c) => (
                                                <li
                                                    data-app-status
                                                    title={c.account ? `${c.name} · ${c.account}` : c.name}
                                                >
                                                    <span data-app-tile>
                                                        <i class={connectorIcon[c.provider] ?? connectorIcon.custom} />
                                                    </span>
                                                    <span data-app-name>
                                                        <b>{c.name}</b>
                                                        {c.account && <small>{c.account}</small>}
                                                    </span>
                                                    <span data-app-ok aria-label={$L.l1073} />
                                                </li>
                                            ))}
                                            {!!apps.length && (
                                                <li data-flyout-note>
                                                    <small>{$L.l2898}</small>
                                                </li>
                                            )}
                                            <li data-menu-divider />
                                            <li>
                                                <button
                                                    onclick={() => (
                                                        closeFlyout(),
                                                        close(),
                                                        $U.dialog.open(ConnectorsDialog, {})
                                                    )}
                                                >
                                                    <i class="vp:i-[solar--add-circle-linear]" />
                                                    <span>{apps.length ? $L.l2894 : $L.l2897}</span>
                                                </button>
                                            </li>
                                        </ul>
                                    </div>
                                );
                            },
                        })}
                    </li>
                    {/** a specific data product or asset */}
                    <li>
                        {m(FloatingPopper, {
                            options: { placement: "right-start" },
                            anchor: (
                                <button data-menu-flyout>
                                    <i class="vp:i-[solar--widget-6-linear]" />
                                    <span>{$L.l175}</span>
                                    <span data-app-stack />
                                    <i data-flyout-chevron class="vp:i-[solar--alt-arrow-right-linear]" />
                                </button>
                            ),
                            content: (closeFlyout: () => void) => (
                                <ul class="vp:sh-menu">
                                    <li>
                                        <button onclick={() => (closeFlyout(), close(), product("360"))}>
                                            <i class="vp:i-[solar--widget-6-linear]" />
                                            <span>{$L.l2113}</span>
                                        </button>
                                    </li>
                                    <li>
                                        <button onclick={() => (closeFlyout(), close(), product("asset"))}>
                                            <i class="vp:i-[solar--database-linear]" />
                                            <span>{$L.l2114}</span>
                                        </button>
                                    </li>
                                </ul>
                            ),
                        })}
                    </li>
                </ul>
            ),
        }),
};

/** the pill beside +: where PulseIQ looks right now (click it to go back to Auto) */
export const WorkIqSourcesPill: m.Component<{ state: SourcesState }> = {
    view: ({ attrs: { state } }) => (
        <button
            type="button"
            data-sources-pill
            data-mode={state.mode}
            onclick={() => (state.mode = "auto")}
            title={state.mode != "auto" ? $L.l209 : undefined}
        >
            <i
                class={
                    state.mode == "enterprise"
                        ? $A.icons.ui.building
                        : state.mode == "websearch"
                          ? $A.icons.ui.globe
                          : "vp:i-[hugeicons--sparkles]"
                }
            />
            {state.mode == "enterprise" ? $L.l424 : state.mode == "websearch" ? $L.l423 : $L.l209}
            {state.mode != "auto" && <i class="vp:i-[hugeicons--cancel-01]" />}
        </button>
    ),
};
