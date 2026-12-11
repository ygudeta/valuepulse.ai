import m from "mithril";
import { utc } from "@modules/jobs/serverTime";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { JobRecords } from "@modules/jobs/JobRecords";

interface JobProfile {
    entity: VPTypeJobs.JobLight;
    profile?: VPTypeEntities.Profile;
}

export const JobProfile: m.Component<JobProfile> = {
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
                callbacks,
                alternate,
                arrow,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { name, note, created, owner, source } = entity,
            noToolip = tooltip === false,
            createdDate = $U.date.local(utc(created)),
            canLink = link && $U.auth.can($A.permissions.jobDetailsRead, $A.scopes.jobs, entity);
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
                                $U.dialog.open(JobRecords, {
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
                        {mini || <small>{sub || (alternate ? createdDate : $U.text.ellipsis(note, 40))}</small>}
                    </div>
                </a>
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <b>
                        {name}
                        <small>{$L.l265}</small>
                    </b>
                    <small>
                        <b>{$A.safe.label("entities", source?.from, $L.l268)}</b>
                        {note && <small>{$U.text.ellipsis(note, 220)}</small>}
                    </small>
                    <small>
                        {owner?.name && (
                            <b>
                                {owner?.name} <br />
                            </b>
                        )}
                        {createdDate}
                    </small>
                </div>
            ),
        });
    },
};
