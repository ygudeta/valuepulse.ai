import m from "mithril";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";

interface PlatformProfile {
    entity: VPTypeEnums.PlatformProfile;
    profile?: VPTypeEntities.Profile;
}

export const PlatformProfile: m.Component<PlatformProfile> = {
    view: ({
        attrs: {
            entity,
            profile: {
                sub,
                mini,
                className = "",
                avatar = true,
                small,
                host,
                bold,
                truncate,
                border,
                arrow,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { label, type, image } = entity;
        return (
            <a
                class={`vp:sh-row-profile ${arrow ? "vp:sh-menu-arrow" : ""} ${className}`.trim()}
                data-entity-host={host}
                data-entity-truncate={truncate}
                data-entity-small={small}
                data-entity-mini={mini}
                onclick={onclick && ((event: PointerEvent) => onclick?.(entity, close, event))}
            >
                {avatar &&
                    m(EntityAvatar, {
                        src: image,
                        symbol: $A.icons.ui.serverDT,
                        border,
                    })}
                <div>
                    <p>
                        <span class={bold ? "vp:font-semibold" : undefined}>{label}</span>
                    </p>
                    {mini || <small>{sub || $A.safe.label("repository", type)}</small>}
                </div>
            </a>
        );
    },
};
