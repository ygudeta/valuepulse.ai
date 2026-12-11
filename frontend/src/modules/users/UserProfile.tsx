import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FloatingPopper } from "@elements/FloatingPopper";
import { UserRecords } from "@modules/users/UserRecords";

interface UserProfile {
    entity: VPTypeUsers.UserLight;
    profile?: VPTypeEntities.Profile;
}

export const UserProfile: m.Component<UserProfile> = {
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
                alternate,
                host,
                bold,
                border = true,
                truncate,
                callbacks,
                arrow,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        if (!entity) return; //Prevent undetermined owner missing from server
        const { name, email, image, role, department } = entity,
            noToolip = tooltip === false,
            canLink = link && $U.auth.can($A.permissions.userDetailsRead, $A.scopes.users, entity);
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
                                $U.dialog.open(UserRecords, {
                                    entity,
                                    tab: "details",
                                    callbacks,
                                });
                        })
                    }
                >
                    {avatar &&
                        m(EntityAvatar, {
                            src: image,
                            symbol: $A.icons.ui.userDT,
                            border,
                        })}
                    {text && (
                        <div>
                            <p>
                                <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                                {noToolip || <i class={$A.icons.ui.info} />}
                            </p>
                            {mini || <small>{sub || (alternate ? email : department?.name)}</small>}
                        </div>
                    )}
                </a>
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <b>
                        {name}
                        <small>{$L.l196}</small>
                    </b>
                    {(department || role) && (
                        <small>
                            {department && <b>{department?.name}</b>}
                            {role && <small>{role?.name}</small>}
                        </small>
                    )}
                </div>
            ),
        });
    },
};
