import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ThreadDrawer } from "@modules/aichats/ThreadDrawer";

interface ThreadProfile {
    entity: VPTypeAIChats.ThreadLight;
    profile?: VPTypeEntities.Profile;
}

export const ThreadProfile: m.Component<ThreadProfile> = {
    view: ({
        attrs: {
            entity,
            profile: {
                sub,
                mini,
                tooltip = "right",
                className = "",
                link = true,
                small,
                host,
                bold,
                truncate,
                arrow,
                callbacks,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { name, note, created, owner } = entity,
            noToolip = tooltip === false,
            requestedDate = $U.date.local(created),
            canLink = link && $U.auth.can($A.permissions.threadDetailsRead, $A.scopes.threads, entity);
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
                                $U.auth.can($A.permissions.threadDetailsRead, $A.scopes.threads, entity) &&
                                $U.dialog.open(ThreadDrawer, {
                                    entity,
                                    tab: "details",
                                    callbacks,
                                });
                        })
                    }
                >
                    <div>
                        <p>
                            <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                            {noToolip || <i class={$A.icons.ui.info} />}
                        </p>
                        {mini || <small>{sub || requestedDate}</small>}
                    </div>
                </a>
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <b>
                        {name}
                        <small>{$L.l266}</small>
                    </b>
                    {note && <small>{$U.text.ellipsis(note, 220)}</small>}
                    <small>
                        {owner?.name && (
                            <>
                                <b>{owner?.name}</b>
                                <br />
                            </>
                        )}
                        {requestedDate}
                    </small>
                </div>
            ),
        });
    },
};
