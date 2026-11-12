import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

interface ThreadsFilter {
    state: VPTypeApp.ArchetypeState<VPTypeAIChats.ThreadLight, true>;
    className?: string;
}

export const ThreadsFilter: m.Component<ThreadsFilter> = {
    view: ({ attrs: { state, className = "" } }) => {
        state;
        return m(FloatingPopper, {
            anchor: (
                <button class={`vp:btn vp:join-item vp:btn-square ${className}`.trim()}>
                    <i class={$A.icons.ui.filter} />
                </button>
            ),
            items: [
                { id: "1", mode: "tooltip", content: $L.l113 },
                {
                    id: "2",
                    placement: "bottom-end",
                    content: <div class="vp:p-3">Filter Threads</div>,
                },
            ],
        });
    },
};
