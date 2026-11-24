import m from "mithril";
import { $U } from "@core/utilities";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FloatingPopper } from "@elements/FloatingPopper";

interface BIWidgetProfile {
    entity: VPTypeBI.WidgetCompound;
    profile?: VPTypeEntities.Profile;
}

export const BIWidgetProfile: m.Component<BIWidgetProfile> = {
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
        const { name, note, created, owner, type } = entity,
            widgetType = $A.safe.label("dashboards", type),
            noToolip = tooltip === false;
        return m(FloatingPopper, {
            options: { mode: "tooltip", placement: noToolip ? undefined : tooltip },
            anchor: (
                <a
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
                            symbol: $A.icons.ui.widget,
                            color: "var(--color-ash)",
                            border,
                        })}
                    <div>
                        <p>
                            <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                            {noToolip || <i class={$A.icons.ui.info} />}
                        </p>
                        {mini || <small>{sub || widgetType}</small>}
                    </div>
                </a>
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <b>
                        {name}
                        <small>
                            {$L.l592} - {widgetType}
                        </small>
                    </b>
                    {note && <small>{$U.text.ellipsis(note, 220)}</small>}
                    <small>
                        {owner?.name && (
                            <b>
                                {owner?.name} <br />
                            </b>
                        )}
                        {created && $U.date.local(created)}
                    </small>
                </div>
            ),
        });
    },
};
