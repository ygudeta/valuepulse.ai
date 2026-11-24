import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { ListSplice } from "@elements/ListSplice";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ThreadDrawer } from "@modules/aichats/ThreadDrawer";
import type { BIWidgetsGrid } from "@modules/bi/BIWidgetsGrid";

export interface BIWidgetOptions {
    entity: VPTypeBI.WidgetCompound;
    board: VPTypeBI.BoardFull;
    index: number;
    busy?: boolean;
    anchor?: m.Children;
    compact?: boolean;
    propagate?: boolean;
    actions?: BIWidgetsGrid["actions"];
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
    omit?: Array<"aichat" | "image" | "print" | "modify" | "remove">;
}

export const BIWidgetOptions: m.ClosureComponent<BIWidgetOptions> = () => {
    let contentDOM = null as null | HTMLElement;
    return {
        view: ({ attrs: { entity, board, index, anchor, omit, compact, propagate, actions, busy, callbacks } }) => {
            const outputTitle = `widget_${entity.name}`,
                operations = [
                    /** AI Chat */
                    omit?.includes("aichat") ||
                    !$U.auth.can($A.permissions.biWidgetAIChat, $A.scopes.bi, entity) ? undefined : (
                        <li>
                            <button
                                data-ai-chat
                                onclick={() =>
                                    $U.dialog.open(ThreadDrawer, {
                                        callbacks,
                                        annex: {
                                            source: { from: "biwidget", entity },
                                        },
                                        hub: { url: $V.api.hub.endpoints.dashboard },
                                        method: $V.api.hub.methods.widgetChat,
                                        payload: ({ transient, chunkAction, session }) => [
                                            {
                                                sessionId: session,
                                                userPrompt: chunkAction?.prompt || transient.html,
                                                widgetId: entity.id,
                                            },
                                        ],
                                        initial: {
                                            method: $V.api.hub.methods.widgetSuggestions,
                                            payload: ({ session }) => [entity.id, session],
                                        },
                                    })
                                }
                            >
                                <i class={$A.icons.ui.aiGenerate} />
                                <span>{$L.l467}</span>
                            </button>
                        </li>
                    ),
                ],
                output = [
                    /** Image */
                    omit?.includes("image") ? undefined : (
                        <li>
                            <button
                                onclick={() => {
                                    $U.export.image(contentDOM, outputTitle, 1);
                                    document.body.click();
                                }}
                            >
                                <i class={$A.icons.ui.downloadImage} />
                                {$L.l504}
                            </button>
                        </li>
                    ),
                    /** Print */
                    omit?.includes("print") ? undefined : (
                        <li>
                            <button
                                onclick={() => {
                                    $U.export.print(contentDOM, outputTitle);
                                    document.body.click();
                                }}
                            >
                                <i class={$A.icons.ui.printer} />
                                {$L.l503}
                            </button>
                        </li>
                    ),
                ],
                manage = [
                    /** Modify */
                    omit?.includes("modify") ? undefined : (
                        <li>
                            <button
                                data-target-modify
                                class="vp:text-primary"
                                onclick={() => {
                                    actions?.edit?.(entity);
                                    document.body.click();
                                }}
                            >
                                <i class={$A.icons.ui.edit} />
                                {$L.l431}
                            </button>
                        </li>
                    ),
                    /** Remove */
                    omit?.includes("remove") ? undefined : (
                        <li>
                            {m(ListSplice, {
                                index,
                                name: entity.name,
                                list: board.widgets,
                                anchor: (
                                    <button class="vp:text-error">
                                        <i class={$A.icons.ui.delete} />
                                        {$L.l079}
                                    </button>
                                ),
                                action: () => {
                                    board._temp?.batchRemove([entity.id]);
                                    actions?.delete?.(entity);
                                    document.body.click();
                                },
                            })}
                        </li>
                    ),
                ],
                options = $U.menuOptions([operations, output, manage]);
            return (
                !!options.length &&
                m(FloatingPopper, {
                    options: { trigger: "hover", placement: "bottom-end", propagate },
                    anchor: anchor || (
                        <button
                            disabled={!options.length}
                            onclick={(event: Event) => event.preventDefault()}
                            class="vp:join-item vp:btn vp:ml-auto vp:btn-square vp:cursor-default vp:btn-ghost vp:text-base vp:btn-sm"
                        >
                            <i class={busy ? $A.icons.ui.spinnerRing : $A.icons.ui.dotsThree} />
                        </button>
                    ),
                    content: (_, anchor) => (
                        <ul
                            class="vp:sh-menu vp:text-smx"
                            data-menu-compact={compact}
                            oncreate={() =>
                                (contentDOM = anchor
                                    .closest("[data-widget-wrapper]")
                                    ?.querySelector("[data-widget-content]") as HTMLDivElement)
                            }
                            /** Close Expanded when Modifying (if any) */
                            onclick={(event: Event) => {
                                if ("targetModify" in (event.target as HTMLElement).dataset) {
                                    anchor.closest("[data-expander-full]") &&
                                        (
                                            anchor
                                                .closest(".ExpanderPanel")
                                                ?.querySelector("& > button") as HTMLButtonElement
                                        )?.click();
                                }
                            }}
                        >
                            {options}
                        </ul>
                    ),
                })
            );
        },
    };
};
