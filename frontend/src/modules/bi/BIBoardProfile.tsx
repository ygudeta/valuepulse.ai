import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FloatingPopper } from "@elements/FloatingPopper";

interface BIBoardProfile {
    entity: VPTypeBI.BoardLight;
    profile?: VPTypeEntities.Profile;
}

export const BIBoardProfile: m.Component<BIBoardProfile> = {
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
                host,
                bold,
                truncate,
                arrow,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { name, note, created, owner, refreshed } = entity,
            date = $U.date.local(refreshed || created),
            noToolip = tooltip === false,
            canLink = link && $U.auth.can($A.permissions.biBoardDetailsRead, $A.scopes.bi, entity);
        return m(FloatingPopper, {
            options: { mode: "tooltip", placement: noToolip ? undefined : tooltip },
            anchor: m(
                m.route.Link,
                {
                    href: canLink ? $V.routes.list.biboard : "",
                    params: canLink ? { id: entity.id } : undefined,
                    className: `vp:sh-row-profile ${arrow ? "vp:sh-menu-arrow" : ""} ${className}`.trim(),
                    "data-entity-host": host,
                    "data-entity-truncate": truncate,
                    "data-entity-mini": mini,
                    "data-entity-link": canLink,
                    onclick: (event: PointerEvent) => {
                        canLink || event.preventDefault();
                        onclick?.(entity, close, event);
                    },
                },
                <>
                    {avatar &&
                        m(EntityAvatar, {
                            symbol: $A.icons.ui.chartDT,
                            color: "var(--color-ash)",
                            border,
                        })}
                    <div>
                        <p>
                            <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                            {noToolip || <i class={$A.icons.ui.info} />}
                        </p>
                        {mini || <small>{sub || date}</small>}
                    </div>
                </>,
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <b>
                        {name}
                        <small>{$L.l593}</small>
                    </b>
                    {note && <small>{$U.text.ellipsis(note, 220)}</small>}
                    <small>
                        {owner?.name && (
                            <>
                                <b>{owner?.name}</b>
                                <br />
                            </>
                        )}
                        {date}
                    </small>
                </div>
            ),
        });
    },
};
