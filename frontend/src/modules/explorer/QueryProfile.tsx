import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { EntityAvatar } from "@elements/EntityAvatar";

interface QueryProfile {
    entity: VPTypeExplorer.Query;
    profile?: VPTypeEntities.Profile;
}

export const QueryProfile: m.Component<QueryProfile> = {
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
        const { name, note, created, owner, source } = entity,
            queryType = $U.data.queryType(entity.source),
            noToolip = tooltip === false,
            queryTypeAndRepository = `${$A.safe.label("repository", queryType)} - ${$A.safe.label("entities", source.from)}`,
            canLink = link && $U.auth.can($A.permissions.queryExecute, $A.scopes.explorer, entity);
        return m(FloatingPopper, {
            options: { mode: "tooltip", placement: noToolip ? undefined : tooltip },
            anchor: m(
                m.route.Link,
                {
                    href: canLink ? $V.routes.list.explorer : "",
                    params: canLink
                        ? {
                              from: "query",
                              entity: entity.id,
                          }
                        : {},
                    className: `vp:sh-row-profile ${arrow ? "vp:sh-menu-arrow" : ""} ${className}`.trim(),
                    "data-entity-host": host,
                    "data-entity-truncate": truncate,
                    "data-entity-mini": mini,
                    "data-entity-link": canLink,
                    onclick: (event: PointerEvent) => {
                        canLink ? ($V.routes.resolved.explorer = true) : event.preventDefault();
                        onclick?.(entity, close, event);
                    },
                },
                <>
                    {avatar &&
                        m(EntityAvatar, {
                            symbol: $A.safe.icon("repository", queryType),
                            color: "var(--color-ash)",
                            border,
                        })}
                    <div>
                        <p>
                            <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                            {noToolip || <i class={$A.icons.ui.info} />}
                        </p>
                        {mini || <small>{sub || queryTypeAndRepository}</small>}
                    </div>
                </>,
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <b>
                        {name}
                        <small>{$L.l298}</small>
                    </b>
                    <small>
                        <b>{queryTypeAndRepository}</b>
                        {note && <small>{$U.text.ellipsis(note, 220)}</small>}
                    </small>
                    <small>
                        {owner?.name && (
                            <>
                                <b>{owner?.name}</b>
                                <br />
                            </>
                        )}
                        {$U.date.local(created)}
                    </small>
                </div>
            ),
        });
    },
};
