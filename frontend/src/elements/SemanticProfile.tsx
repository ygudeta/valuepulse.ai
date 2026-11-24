import m from "mithril";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { EntityAvatar } from "@elements/EntityAvatar";

interface SemanticProfile {
    entity: VPTypeData.SemanticView;
    profile?: VPTypeEntities.Profile;
}

export const SemanticProfile: m.Component<SemanticProfile> = {
    view: ({
        attrs: {
            entity,
            profile: {
                mini,
                tooltip = "right",
                className = "",
                avatar = true,
                text = true,
                border = true,
                small,
                alternate,
                host,
                bold,
                truncate,
                arrow,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { name, type, display, label, flag, description } = entity,
            noToolip = tooltip === false;
        return m(FloatingPopper, {
            options: { mode: "tooltip", placement: noToolip ? undefined : tooltip },
            anchor: (
                <div
                    class={`vp:sh-row-profile ${arrow ? "vp:sh-menu-arrow" : ""} ${className}`.trim()}
                    data-entity-host={host}
                    data-entity-truncate={truncate}
                    data-entity-small={small}
                    data-entity-mini={mini}
                    onclick={
                        onclick &&
                        ((event: PointerEvent) => {
                            onclick?.(entity, close, event);
                        })
                    }
                >
                    {avatar &&
                        m(EntityAvatar, {
                            color: "var(--color-ash)",
                            symbol: $A.safe.icon("columns", type),
                            border,
                        })}
                    {text && (
                        <div>
                            <p>
                                <span class={bold ? "vp:font-semibold" : undefined}>{display || label}</span>
                                {noToolip || <i class={$A.icons.ui.info} />}
                            </p>
                            {mini || (
                                <small>
                                    {alternate ? $A.safe.label("semantics", flag) + " - " : ""}
                                    {name}
                                </small>
                            )}
                        </div>
                    )}
                </div>
            ),
            content: noToolip ? undefined : (
                <div class="vp:p-3!">
                    <b>
                        {name}
                        <small>{type}</small>
                    </b>
                    {description}
                </div>
            ),
        });
    },
};
