import m from "mithril";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";

interface EntityAvatar {
    src?: string | null;
    symbol?: string;
    color?: string;
    border?: boolean;
    sketch?: boolean;
    className?: string;
    opacity?: string;
}

export const EntityAvatar: m.Component<EntityAvatar> = {
    view: ({
        attrs: {
            src,
            sketch,
            symbol = $A.icons.ui.pulseDT,
            color = "var(--color-base-content)",
            className = "",
            opacity = "10%",
            border,
        },
    }) => (
        <figure
            class={`EntityAvatar ${className}`.trim()}
            style={`--color:${color}; --opacity:${opacity}`}
            data-avatar-bordered={border}
            data-avatar-sketch={sketch}
        >
            <div>{src ? <img src={$U.imageSource(src)} /> : <i class={symbol} />}</div>
        </figure>
    ),
};
