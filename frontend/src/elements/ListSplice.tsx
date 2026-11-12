import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import type { Placement } from "@floating-ui/dom";

interface ListSplice {
    index: number;
    list?: Array<any>;
    name?: string;
    anchor?: m.Children;
    small?: boolean;
    action?: (entity: Record<string, any>) => void;
    placement?: Placement;
    placementTooltip?: Placement;
    className?: string;
}

export const ListSplice: m.Component<ListSplice> = {
    view: ({
        attrs: { list = [], name, index, anchor, small, action, placement, className = "", placementTooltip = "right" },
        children,
    }) =>
        m(FloatingPopper, {
            anchor: anchor || (
                <button class={`vp:btn vp:join-item vp:btn-square vp:text-xs ${small ? "vp:btn-sm" : ""}`.trim()}>
                    <i class={$A.icons.ui.delete} />
                </button>
            ),
            items: [
                {
                    id: "tooltip",
                    mode: "tooltip",
                    placement: placementTooltip,
                    content: $L.l079,
                },
                {
                    id: "remove",
                    arrow: true,
                    placement,
                    content: (close) => (
                        <ul class={`vp:sh-menu vp:max-w-48 ${className}`.trim()}>
                            <li data-menu-title>
                                {$L.l432}
                                {name && (
                                    <b class="vp:mt-1 vp:block vp:cursor-default vp:rounded-none vp:bg-transparent vp:p-0! vp:text-base-content">
                                        {name}
                                    </b>
                                )}
                            </li>
                            {children}
                            <li>
                                <button
                                    class="vp:btn vp:btn-sm vp:btn-error"
                                    onclick={() => {
                                        const entity = list?.splice(index, 1)[0];
                                        action?.(entity);
                                        close();
                                    }}
                                >
                                    <i class={$A.icons.ui.delete} />
                                    {$L.l433}
                                </button>
                            </li>
                        </ul>
                    ),
                },
            ],
        }),
};
