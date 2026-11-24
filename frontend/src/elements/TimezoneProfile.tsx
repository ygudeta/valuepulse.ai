import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

interface TimezoneProfile {
    entity: VPTypeEnums.Timezone;
    profile?: VPTypeEntities.Profile;
}

export const TimezoneProfile: m.Component<TimezoneProfile> = {
    view: ({
        attrs: {
            entity,
            profile: {
                tooltip = "right",
                className = "",
                small,
                bold,
                truncate,
                arrow,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { label, isdst, utc, value } = entity,
            noToolip = tooltip === false;
        return m(FloatingPopper, {
            options: { mode: "tooltip", placement: noToolip ? undefined : tooltip },
            anchor: (
                <button
                    class={`vp:sh-row-profile ${arrow ? "vp:sh-menu-arrow" : ""} ${className}`.trim()}
                    data-entity-truncate={truncate}
                    data-entity-small={small}
                    onclick={(event: PointerEvent) => {
                        onclick?.(entity, close, event);
                    }}
                >
                    <div>
                        <p>
                            <span class={bold ? "vp:font-semibold" : undefined}>{label}</span>
                            {noToolip || <i class={$A.icons.ui.info} />}
                        </p>
                    </div>
                </button>
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <span>
                        {value}
                        {isdst && (
                            <small>
                                <b>{$L.l414}</b>
                            </small>
                        )}
                    </span>
                    <small>
                        {utc.map((utc) => (
                            <>
                                <span>{utc}</span>
                                <br />
                            </>
                        ))}
                    </small>
                </div>
            ),
        });
    },
};
