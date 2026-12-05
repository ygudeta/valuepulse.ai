import m from "mithril";
import { utc } from "@modules/jobs/serverTime";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { WorkflowRecords } from "@modules/workflows/WorkflowRecords";

interface WorkflowProfile {
    entity: VPTypeWorkflows.WorkflowLight;
    profile?: VPTypeEntities.Profile;
}

export const WorkflowProfile: m.Component<WorkflowProfile> = {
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
                arrow,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { initiative, status, created, owner, justification } = entity,
            noToolip = tooltip === false,
            requestedDate = $U.date.local(utc(created)),
            canLink = link && $U.auth.can($A.permissions.workflowDetailsRead, $A.scopes.workflows, entity);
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
                                $U.dialog.open(WorkflowRecords, {
                                    entity,
                                    tab: "details",
                                    callbacks,
                                });
                        })
                    }
                >
                    <div>
                        <p>
                            <span class={bold ? "vp:font-semibold" : undefined}>{initiative}</span>
                            {noToolip || <i class={$A.icons.ui.info} />}
                        </p>
                        {mini || <small>{sub || requestedDate}</small>}
                    </div>
                </a>
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <b>
                        {initiative}
                        <small class="vp:opacity-100!" style={`color: var(${$A.safe.color("flag", status)});`}>
                            {$A.safe.label("status", status)}
                        </small>
                    </b>
                    <small>
                        <b>{$L.l162}</b>
                        {justification && <small>{$U.text.ellipsis(justification, 220)}</small>}
                    </small>
                    <small>
                        {owner?.name && (
                            <b>
                                {owner?.name} <br />
                            </b>
                        )}
                        {requestedDate}
                    </small>
                </div>
            ),
        });
    },
};
