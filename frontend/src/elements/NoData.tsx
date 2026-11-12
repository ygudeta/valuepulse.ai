import { $A } from "@core/associatives";
import { $L } from "@core/locales";
import m from "mithril";

interface NoData {
    symbol?: string;
    state?: VPTypeApp.ArchetypeStateAny;
    action?: (data: any) => void;
    title?: string;
    description?: string;
    className?: string;
    mini?: boolean;
}

export const NoData: m.Component<NoData> = {
    view: ({
        attrs: {
            state,
            mini,
            action,
            symbol = $A.icons.ui.handsFolded,
            title = $L.l493,
            description = $L.l112,
            className = "",
        },
    }) => (
        <div class={`NoData ${className}`.trim()} data-nodata-mini={mini}>
            {mini || (
                <>
                    <i class={`${symbol} ${state?.loading ? "vp:animate-bounce" : ""}`.trim()} />
                    <b>{title}</b>
                </>
            )}
            <small>{description}</small>
            {state && (
                <button
                    class={`vp:btn vp:btn-sm`}
                    disabled={state.loading}
                    onclick={() => state.get({ drop: true }).then((response) => action?.(response))}
                >
                    {$L.l074}
                </button>
            )}
        </div>
    ),
};
