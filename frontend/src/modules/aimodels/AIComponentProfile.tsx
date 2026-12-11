import m from "mithril";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

interface AIComponentProfile {
    entity: VPTypeAIModels.Component;
    profile?: VPTypeEntities.Profile;
}

export const AIComponentProfile: m.Component<AIComponentProfile> = {
    view: ({
        attrs: {
            entity,
            profile: {
                sub,
                mini,
                tooltip = "right",
                className = "",
                small,
                host,
                bold,
                truncate,
                arrow,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { name, tier, description, type, section } = entity,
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
                    onclick={(event: PointerEvent) => {
                        onclick?.(entity, close, event);
                    }}
                >
                    <div>
                        <p>
                            <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                            {noToolip || <i class={$A.icons.ui.info} />}
                        </p>
                        {mini || <small>{sub || tier.label + " - " + type}</small>}
                    </div>
                </div>
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <b>
                        {name} - {type}
                    </b>
                    {description && <small class="vp:-mt-3">{$U.text.ellipsis(description, 220)}</small>}
                    <b>
                        {tier.label} - {tier.info}
                    </b>
                    <small class="vp:-mt-3">{tier.description}</small>
                    <small class="vp:uppercase">{section.label}</small>
                </div>
            ),
        });
    },
};
