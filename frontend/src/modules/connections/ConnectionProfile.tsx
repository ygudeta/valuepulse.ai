import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ConnectionRecords } from "@modules/connections/ConnectionRecords";

interface ConnectionProfile {
    entity: VPTypeConnections.ConnectionLight;
    profile?: VPTypeEntities.Profile;
}

export const ConnectionProfile: m.Component<ConnectionProfile> = {
    view: ({
        attrs: {
            entity,
            profile: {
                sub,
                mini,
                tooltip = "right",
                className = "",
                link = true,
                avatar = true,
                text = true,
                small,
                host,
                bold,
                border,
                truncate,
                callbacks,
                arrow,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { name, platform, note } = entity,
            noToolip = tooltip === false,
            canLink = link && $U.auth.can($A.permissions.connectionDetailsRead, $A.scopes.connections, entity);
        return m(FloatingPopper, {
            options: { mode: "tooltip", placement: noToolip ? undefined : tooltip },
            anchor: (
                <a
                    class={`vp:sh-row-profile ${arrow ? "vp:sh-menu-arrow" : ""} ${className}`.trim()}
                    data-entity-host={host}
                    data-entity-truncate={truncate}
                    data-entity-small={small}
                    data-entity-mini={mini}
                    data-entity-link={canLink}
                    onclick={
                        (canLink || onclick) &&
                        ((event: PointerEvent) => {
                            onclick?.(entity, close, event);
                            canLink &&
                                $U.dialog.open(ConnectionRecords, {
                                    entity,
                                    tab: "details",
                                    callbacks,
                                });
                        })
                    }
                >
                    {avatar &&
                        m(EntityAvatar, {
                            src: platform.image,
                            symbol: $A.icons.ui.serverDT,
                            border,
                        })}
                    {text && (
                        <div>
                            <p>
                                <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                                {noToolip || <i class={$A.icons.ui.info} />}
                            </p>
                            {mini || <small>{sub || platform.label}</small>}
                        </div>
                    )}
                </a>
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <b>
                        {name}
                        <small>{$L.l038}</small>
                    </b>
                    {note && <small>{$U.text.ellipsis(note, 220)}</small>}
                    <small>
                        <b>{platform.label}</b>
                        <small>{$A.safe.label("repository", platform.type)}</small>
                    </small>
                </div>
            ),
        });
    },
};
