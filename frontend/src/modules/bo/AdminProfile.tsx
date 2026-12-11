import m from "mithril";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FloatingPopper } from "@elements/FloatingPopper";

interface AdminProfile {
    entity: VPTypeBO.Admin;
    profile?: VPTypeEntities.Profile;
}

export const AdminProfile: m.Component<AdminProfile> = {
    view: ({
        attrs: {
            entity,
            profile: {
                mini,
                tooltip = "right",
                className = "",
                avatar = true,
                text = true,
                small,
                host,
                bold,
                truncate,
                arrow,
                border = true,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { name, note, phone, email, status } = entity,
            noToolip = tooltip === false,
            isActive = status == "active";
        return m(FloatingPopper, {
            options: { mode: "tooltip", placement: noToolip ? undefined : tooltip },
            anchor: (
                <div
                    class={`vp:sh-row-profile ${arrow ? "vp:sh-menu-arrow" : ""} ${className}`.trim()}
                    data-entity-host={host}
                    data-entity-truncate={truncate}
                    data-entity-small={small}
                    data-entity-mini={mini}
                >
                    {avatar &&
                        m(
                            EntityAvatar,
                            isActive
                                ? {
                                      border,
                                      color: "var(--color-success)",
                                      symbol: $A.icons.ui.checkCircle,
                                  }
                                : { border, symbol: $A.icons.ui.banCircle },
                        )}
                    {text && (
                        <div>
                            <p>
                                <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                                {noToolip || <i class={$A.icons.ui.info} />}
                            </p>
                            {mini || <small>{email}</small>}
                        </div>
                    )}
                </div>
            ),
            content: noToolip ? undefined : (
                <div>
                    <b>
                        {name}
                        <small class={`vp:uppercase ${isActive ? "vp:font-bold vp:text-success" : ""}`.trim()}>
                            {$A.safe.label("status", status)}
                        </small>
                    </b>
                    {note && <small>{note}</small>}
                    <small>
                        <b>{email}</b>
                        <small>{phone}</small>
                    </small>
                </div>
            ),
        });
    },
};
