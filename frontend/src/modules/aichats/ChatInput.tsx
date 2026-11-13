import m from "mithril";
import { PulseIqTeam } from "@modules/aichats/AnswerActions";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityPick } from "@elements/EntityPick";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";
import { BIBoardProfile } from "@modules/bi/BIBoardProfile";
import { RepositoryPick } from "@modules/repositories/RepositoryPick";

interface ChatInput {
    hub: VPTypeApp.HubInstance;
    transient: VPTypeAIChats.Transient;
    annex?: VPTypeAIChats.ChatAnnex;
    placeholder?: string;
    action?: () => void;
    size?: "small";
    disabled?: boolean;
    busy?: boolean;
    controls?: boolean;
    className?: string;
    onMount?: (ask: () => void) => void;
    onAnnex?: () => void;
}

const CloseModeSource: m.Component<{ action: () => void }> = {
    view: ({ attrs: { action } }) =>
        m(FloatingPopper, {
            options: { mode: "tooltip" },
            anchor: <em class={$A.icons.ui.cancelX} onclick={action} />,
            content: $L.l080,
        }),
};

export const ChatInput: m.ClosureComponent<ChatInput> = ({ attrs: { action, onMount, onAnnex } }) => {
    let textarea: HTMLInputElement,
        maxHeight = 0;
    const stores = { products: {}, connections: {}, biboards: {} },
        ask = () => {
            action?.();
            textarea.value = "";
            setHeight();
        },
        setHeight = () => {
            textarea.style.height = "auto"; //Reset before setting new value
            textarea.style.height = textarea.scrollHeight + "px";
            textarea.style.overflowY = textarea.scrollHeight > maxHeight ? "scroll" : "hidden";
        };
    return {
        oncreate: () => onMount?.(ask),
        view: ({
            attrs: {
                annex,
                hub,
                size,
                busy,
                transient,
                disabled,
                className = "",
                controls = true,
                placeholder = $L.l591,
            },
        }) => {
            const isAsking = transient.asking,
                isBusy = isAsking || hub.waiting || busy,
                isInactive = $V.api.isProto ? false : disabled || hub.waiting || !hub.connected,
                isEnterprise = annex?.mode == "enterprise",
                isWebsearch = annex?.mode == "websearch",
                // deep research needs a data product to research
                canResearch = annex?.source?.from == "product",
                isResearch = canResearch && !!annex?.research;
            return (
                <fieldset
                    data-chat-size={size}
                    class={`ChatInput ${isBusy ? "vp:skeleton" : "vp:bg-base-100"} ${className}`.trim()}
                    disabled={isInactive}
                >
                    <textarea
                        disabled={isAsking}
                        data-gramm={"false"}
                        data-gramm_editor={"false"}
                        data-enable-grammarly={"false"}
                        placeholder={placeholder}
                        oncreate={({ dom }) => {
                            textarea = dom as HTMLInputElement;
                            maxHeight = parseInt(window.getComputedStyle(textarea).maxHeight);
                            // a prompt handed over by the caller (e.g. typed on the dashboards page) shows ready to send
                            transient.html && !textarea.value && ((textarea.value = transient.html), setHeight());
                        }}
                        oninput={() => {
                            transient.html = textarea.value.trim();
                            setHeight();
                        }}
                        onkeydown={(event: KeyboardEvent) => {
                            (event.ctrlKey || event.metaKey) && event.key === "Enter" && ask();
                        }}
                    ></textarea>
                    {controls && (
                        <div>
                            {/** Annex (Modes & Sources) */}
                            {annex && (
                                <>
                                    {/** Set */}
                                    {m(FloatingPopper, {
                                        anchor: (
                                            <button class="vp:btn vp:btn-circle vp:text-lg">
                                                <i class={$A.icons.ui.plusThin} />
                                            </button>
                                        ),
                                        items: [
                                            {
                                                id: "tooltip",
                                                mode: "tooltip",
                                                placement: "left",
                                                content: `${$L.l426} / ${$L.l371}`,
                                            },
                                            {
                                                id: "dropdown",
                                                placement: "top-start",
                                                arrow: true,
                                                content: (close) => (
                                                    <ul class="vp:sh-menu">
                                                        <li data-menu-title>{$L.l597}</li>
                                                        {/** Enterprise */}
                                                        {annex.omit?.includes("enterprise") || (
                                                            <li>
                                                                <button
                                                                    data-menu-active={isEnterprise}
                                                                    onclick={() => {
                                                                        annex.mode = isEnterprise
                                                                            ? undefined
                                                                            : "enterprise";
                                                                        delete annex.source;
                                                                        close();
                                                                        onAnnex?.();
                                                                    }}
                                                                >
                                                                    <i class={$A.icons.ui.building} />
                                                                    {$L.l424}
                                                                    <i
                                                                        class={`${$A.icons.ui.dot} vp:scale-70 vp:opacity-40`}
                                                                    />
                                                                </button>
                                                            </li>
                                                        )}
                                                        {/** Deep research (product chats) */}
                                                        {canResearch && (
                                                            <li>
                                                                <button
                                                                    data-menu-active={isResearch}
                                                                    title={$L.l1793}
                                                                    onclick={() => {
                                                                        annex.research = !isResearch;
                                                                        close();
                                                                        onAnnex?.();
                                                                    }}
                                                                >
                                                                    <i class="vp:i-[hugeicons--search-visual]" />
                                                                    {$L.l1792}
                                                                    <i
                                                                        class={`${$A.icons.ui.dot} vp:scale-70 vp:opacity-40`}
                                                                    />
                                                                </button>
                                                            </li>
                                                        )}
                                                        {/** Web Search */}
                                                        {annex.omit?.includes("websearch") || (
                                                            <li>
                                                                <button
                                                                    data-menu-active={isWebsearch}
                                                                    onclick={() => {
                                                                        annex.mode = isWebsearch
                                                                            ? undefined
                                                                            : "websearch";
                                                                        close();
                                                                        onAnnex?.();
                                                                    }}
                                                                >
                                                                    <i class={$A.icons.ui.globe} />
                                                                    {$L.l423}
                                                                    <i
                                                                        class={`${$A.icons.ui.dot} vp:scale-70 vp:opacity-40`}
                                                                    />
                                                                </button>
                                                            </li>
                                                        )}
                                                        <li data-menu-title>{$L.l237}</li>
                                                        {/** Product */}
                                                        {annex.omit?.includes("product") ||
                                                            !$U.auth.can(
                                                                $A.permissions.productsList,
                                                                $A.scopes.products,
                                                            ) || (
                                                                <li>
                                                                    {m(EntityPick, {
                                                                        arrow: true,
                                                                        store: stores.products,
                                                                        placement: "right",
                                                                        path: $V.api.endpoints.products.collection,
                                                                        from: "product",
                                                                        anchor: (
                                                                            <button class="vp:sh-menu-arrow">
                                                                                <i class={$A.icons.ui.block} />
                                                                                {$L.l175}
                                                                            </button>
                                                                        ),
                                                                        disable: (product) =>
                                                                            (annex.source?.entity as any)?.id ==
                                                                            product.id,
                                                                        profiles: {
                                                                            floating: {
                                                                                onclick: (product) => {
                                                                                    annex.source = {
                                                                                        from: "product",
                                                                                        entity: product as VPTypeProducts.CompoundLight,
                                                                                    };
                                                                                    annex.mode == "enterprise" &&
                                                                                        delete annex.mode;
                                                                                    close();
                                                                                    onAnnex?.();
                                                                                },
                                                                            },
                                                                        },
                                                                    })}
                                                                </li>
                                                            )}
                                                        {/** Repository */}
                                                        {annex.omit?.includes("repository") ||
                                                            !$U.auth.can(
                                                                $A.permissions.connectionsList,
                                                                $A.scopes.connections,
                                                            ) || (
                                                                <li>
                                                                    {m(RepositoryPick, {
                                                                        arrow: true,
                                                                        store: stores.connections,
                                                                        placement: "right",
                                                                        anchor: (
                                                                            <button class="vp:sh-menu-arrow">
                                                                                <i class={$A.icons.ui.library} />
                                                                                {$L.l042}
                                                                            </button>
                                                                        ),
                                                                        disable: (repository) =>
                                                                            (annex.source?.entity as any)?.id ==
                                                                            repository.id,
                                                                        onclick: (repository, { isFoundation }) => {
                                                                            if (isFoundation) {
                                                                                annex.source = {
                                                                                    from: "repository",
                                                                                    entity: repository as VPTypeRepositories.RepositoryCompound,
                                                                                };
                                                                                annex.mode == "enterprise" &&
                                                                                    delete annex.mode;
                                                                                close();
                                                                                onAnnex?.();
                                                                            }
                                                                        },
                                                                    })}
                                                                </li>
                                                            )}
                                                        {/** BI Widget */}
                                                        {annex.omit?.includes("biwidget") ||
                                                            !$U.auth.can($A.permissions.biBoardsList, $A.scopes.bi) || (
                                                                <li>
                                                                    {m(EntityPick, {
                                                                        arrow: true,
                                                                        store: stores.biboards,
                                                                        placement: "right",
                                                                        path: $V.api.endpoints.bi.collection,
                                                                        from: "biboard",
                                                                        anchor: (
                                                                            <button class="vp:sh-menu-arrow">
                                                                                <i class={$A.icons.ui.chartHistogram} />
                                                                                {$L.l592}
                                                                            </button>
                                                                        ),
                                                                        item: (biboard) => {
                                                                            biboard._stateWidgets ||
                                                                                (biboard._stateWidgets =
                                                                                    $U.http.collection({
                                                                                        path: $V.api.endpoints.bi
                                                                                            .widgets,
                                                                                        params: {
                                                                                            from: "biboard",
                                                                                            entity: biboard.id,
                                                                                        },
                                                                                    }));
                                                                            return m(EntityPick, {
                                                                                store: biboard,
                                                                                placement: "right",
                                                                                path: $V.api.endpoints.bi.document,
                                                                                params: { id: biboard.id },
                                                                                from: "biwidget",
                                                                                attached: "widgets",
                                                                                anchor: m(BIBoardProfile, {
                                                                                    entity: biboard as VPTypeBI.BoardLight,
                                                                                    profile: {
                                                                                        tooltip: false,
                                                                                        link: false,
                                                                                        arrow: true,
                                                                                    },
                                                                                }),
                                                                                disable: (widget) =>
                                                                                    (annex.source?.entity as any)?.id ==
                                                                                    widget.id,
                                                                                profiles: {
                                                                                    floating: {
                                                                                        onclick: (widget) => {
                                                                                            annex.source = {
                                                                                                from: "biwidget",
                                                                                                entity: widget as VPTypeBI.WidgetCompound,
                                                                                            };
                                                                                            annex.mode ==
                                                                                                "enterprise" &&
                                                                                                delete annex.mode;
                                                                                            close();
                                                                                            onAnnex?.();
                                                                                        },
                                                                                    },
                                                                                },
                                                                            });
                                                                        },
                                                                    })}
                                                                </li>
                                                            )}
                                                    </ul>
                                                ),
                                            },
                                        ],
                                    })}
                                    {/** Mode - Enterprise */}
                                    {isEnterprise && (
                                        <div data-mode-source>
                                            <i class={$A.icons.ui.building} />
                                            <span>{$L.l424}</span>
                                            {m(CloseModeSource, { action: () => (annex.mode = undefined) })}
                                        </div>
                                    )}
                                    {/** Source*/}
                                    {annex.source && (
                                        <div data-mode-source>
                                            {m(CloseModeSource, { action: () => (annex.source = undefined) })}
                                            <span>
                                                {$A.safe.label("entities", annex.source?.from || annex.mode, $L.l268)}
                                                {annex.source ? ": " : ""}
                                            </span>
                                            {annex.source &&
                                                m(EntityProfile, { source: annex.source, profile: { mini: true } })}
                                        </div>
                                    )}
                                    {/** Deep research: a visible on/off switch in product chats */}
                                    {canResearch && (
                                        <button
                                            type="button"
                                            data-research-toggle
                                            aria-pressed={isResearch ? "true" : "false"}
                                            title={$L.l1793}
                                            onclick={() => (annex.research = !isResearch)}
                                        >
                                            <i class="vp:i-[hugeicons--search-visual]" />
                                            <span>{$L.l1792}</span>
                                        </button>
                                    )}
                                    {/** Monitor & Benchmark for the people who manage the data product */}
                                    {canResearch && $U.auth.can($A.permissions.productUpdate, $A.scopes.products) && (
                                        <button
                                            type="button"
                                            data-research-toggle
                                            title={$L.l1818}
                                            onclick={() =>
                                                $U.dialog.open(PulseIqTeam, {
                                                    productId: (annex.source as any)?.entity?.id,
                                                    productName: (annex.source as any)?.entity?.name,
                                                })
                                            }
                                        >
                                            <i class="vp:i-[hugeicons--view]" />
                                            <span>{$L.l1819}</span>
                                        </button>
                                    )}
                                    {/** Mode - Websearch */}
                                    {isWebsearch && (
                                        <div data-mode-source>
                                            <i class={$A.icons.ui.globe} />
                                            <span>{$L.l423}</span>
                                            {m(CloseModeSource, { action: () => (annex.mode = undefined) })}
                                        </div>
                                    )}
                                </>
                            )}
                            {/** Ask & Stop */}
                            {m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button
                                        disabled={!isAsking && !transient.html}
                                        class={`vp:btn vp:ml-auto vp:btn-circle vp:text-base ${isAsking ? "vp:btn-neutral" : "vp:btn-primary"}`}
                                        onclick={() => {
                                            /* Stop */
                                            if (isAsking) {
                                                //Do stopping here
                                            } else {
                                                /** Ask */
                                                ask();
                                            }
                                        }}
                                    >
                                        <i
                                            class={
                                                isAsking
                                                    ? `${$A.icons.ui.squareRounded} vp:text-sm`
                                                    : `${$A.icons.ui.arrowUp} vp:text-lg`
                                            }
                                        />
                                    </button>
                                ),
                                content: <p>{isAsking ? $L.l302 : $L.l299}</p>,
                            })}
                        </div>
                    )}
                </fieldset>
            );
        },
    };
};
