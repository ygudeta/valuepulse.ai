import m from "mithril";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { $L } from "@core/locales";

interface CreatedProfile {
    created: VPTypeApp.DateTime;
    owner?: VPTypeBO.Admin;
    profile?: VPTypeEntities.Profile;
}

export const CreatedProfile: m.Component<CreatedProfile> = {
    view: ({
        attrs: {
            owner,
            created,
            profile: {
                mini,
                tooltip = "right",
                className = "",
                text = true,
                small,
                host,
                bold,
                truncate,
                arrow,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const createdDate = $U.date.local(created);
        if (!owner) return <span>{$U.date.local(created)}</span>;
        const { name, note, phone, email } = owner,
            noToolip = tooltip === false;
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
                    {text && (
                        <div>
                            <p>
                                <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                                {noToolip || <i class={$A.icons.ui.info} />}
                            </p>
                            {mini || <small>{createdDate}</small>}
                        </div>
                    )}
                </div>
            ),
            content: noToolip ? undefined : (
                <div>
                    <b>
                        {name}
                        <small>{$L.l088}</small>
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
