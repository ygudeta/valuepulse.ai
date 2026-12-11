import m from "mithril";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";

interface DepartmentProfile {
    entity: VPTypeCompanies.Department;
    profile?: VPTypeEntities.Profile;
}

export const DepartmentProfile: m.Component<DepartmentProfile> = {
    view: ({
        attrs: {
            entity,
            profile: {
                sub,
                mini,
                className = "",
                avatar = true,
                text = true,
                small,
                border = true,
                host,
                bold,
                truncate,
                arrow,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { name, symbol, color, short } = entity;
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
                        color,
                        border,
                        symbol: symbol || $A.icons.ui.office,
                    })}
                {text && (
                    <div>
                        <p>
                            <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                        </p>
                        {mini || (sub ? <small>{sub}</small> : short && <small>{short}</small>)}
                    </div>
                )}
            </a>
        );
    },
};
