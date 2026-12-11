import m from "mithril";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FloatingPopper } from "@elements/FloatingPopper";

interface AIProviderProfile {
    entity: VPTypeAIModels.Provider;
    profile?: VPTypeEntities.Profile;
}

export const AIProviderProfile: m.Component<AIProviderProfile> = {
    view: ({
        attrs: {
            entity,
            profile: {
                sub,
                mini,
                tooltip = "right",
                className = "",
                avatar = true,
                border = true,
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
        const { name, image, description, status } = entity,
            ready = status == "platform" || status == "configured" || status == "connected" || status == "running",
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
                    {avatar &&
                        m(EntityAvatar, {
                            src: image,
                            symbol: $A.icons.ui.widget,
                            border,
                            opacity: "0%",
                        })}
                    <div>
                        <p>
                            <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                            {noToolip || <i class={$A.icons.ui.info} />}
                        </p>
                        {mini || (
                            <small>
                                {ready && <b data-provider-ready>{status == "running" ? "Running" : status == "platform" ? "Included" : "Connected"} · </b>}
                                {sub || $U.text.ellipsis(description, 45)}
                            </small>
                        )}
                    </div>
                </div>
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <b>{name}</b>
                    {description && <small class="vp:-mt-3">{$U.text.ellipsis(description, 220)}</small>}
                </div>
            ),
        });
    },
};
