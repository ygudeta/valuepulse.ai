import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { RoleRecords } from "@modules/roles/RoleRecords";
import { FloatingPopper } from "@elements/FloatingPopper";

interface RoleProfile {
    entity: VPTypeRoles.RoleLight;
    profile?: VPTypeEntities.Profile;
}

export const RoleProfile: m.Component<RoleProfile> = {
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
                border = true,
                small,
                host,
                bold,
                truncate,
                callbacks,
                arrow,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { name, note, counts } = entity,
            noToolip = tooltip === false,
            stats = counts && (
                <small>
                    <b>{counts?.scopes}</b> {$L.l091}, <b>{counts?.permissions}</b> {$L.l092}
                </small>
            ),
            canLink = link && $U.auth.can($A.permissions.roleDetailsRead, $A.scopes.roles, entity);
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
                                $U.dialog.open(RoleRecords, {
                                    entity,
                                    tab: "details",
                                    callbacks,
                                });
                        })
                    }
                >
                    <>
                        {avatar &&
                            m(EntityAvatar, {
                                symbol: $A.icons.ui.validation,
                                color: "var(--color-ash)",
                                border,
                            })}
                        <div>
                            <p>
                                <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                                {noToolip || <i class={$A.icons.ui.info} />}
                            </p>
                            {mini || sub || stats}
                        </div>
                    </>
                </a>
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <b>
                        {name}
                        <small>{$L.l093}</small>
                    </b>
                    {note && <small>{$U.text.ellipsis(note, 220)}</small>}
                    {stats}
                </div>
            ),
        });
    },
};
