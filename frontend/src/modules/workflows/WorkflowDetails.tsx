import m from "mithril";
import { utc } from "@modules/jobs/serverTime";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { UserProfile } from "@modules/users/UserProfile";
import { ProductProfile } from "@modules/products/ProductProfile";

interface WorkflowDetails {
    entity: VPTypeWorkflows.WorkflowLight;
    state: VPTypeApp.ArchetypeState<VPTypeWorkflows.WorkflowFull>;
    dialog: VPTypeApp.DialogAttributes;
}

export const WorkflowDetails: m.ClosureComponent<WorkflowDetails> = ({ attrs }) => {
    const { state } = attrs;
    state.touched || state.get();
    return {
        view: () => {
            const workflow = state.data;
            if (!state.touched) return m(SkeletonRecord);
            if (!workflow) return m(NoData, { state });
            const { product, created, justification, efficacy, approval, rejection, owner, status, roi, saving } =
                workflow;
            return (
                <div class="WorkflowDetails vp:sh-record-grid">
                    <p>{efficacy}</p>
                    <table class="vp:sh-stats-table">
                        <tbody>
                            {/** Status */}
                            <tr>
                                <th>{$L.l040}</th>
                                <td>
                                    <b class="vp:uppercase" style={`color: var(${$A.safe.color("flag", status)});`}>
                                        {$A.safe.label("status", status)}
                                    </b>
                                </td>
                            </tr>
                            {/** Expiry */}
                            <tr>
                                <th>{$L.l179}</th>
                                <td>
                                    {approval?.expiry ? (
                                        <span class={new Date(utc(approval.expiry) as any) < new Date() ? "vp:text-ash vp:line-through" : ""}>
                                            {$U.date.local(utc(approval.expiry))}
                                        </span>
                                    ) : (
                                        $L.l195
                                    )}
                                </td>
                            </tr>
                            {/** Applicant */}
                            <tr>
                                <th>{$L.l170}</th>
                                <td>{m(UserProfile, { entity: owner })}</td>
                            </tr>
                            {/** Product */}
                            <tr>
                                <th>{$L.l175}</th>
                                <td>{m(ProductProfile, { entity: product })}</td>
                            </tr>
                            {(workflow as any).type == "access" ? (
                                [
                                    <tr>
                                        <th>{$L.l870}</th>
                                        <td>
                                            {$L.l5065} ·{" "}
                                            {$L.l866.replace("%n%", String((workflow as any).requestedDays ?? ""))}
                                        </td>
                                    </tr>,
                                    <tr>
                                        <th>{$L.l920}</th>
                                        <td class="vp:whitespace-pre-wrap">{justification}</td>
                                    </tr>,
                                    (workflow as any).grantId && (
                                        <tr>
                                            <th />
                                            <td>
                                                <a
                                                    class="vp:link vp:link-primary"
                                                    onclick={() => m.route.set("/access/data")}
                                                >
                                                    {$L.l5118}
                                                </a>
                                            </td>
                                        </tr>
                                    ),
                                ]
                            ) : roi && saving ? (
                                <tr>
                                    <th>{$L.l567}</th>
                                    <td>
                                        <ul data-workflow-expected>
                                            {/* Monetary value */}
                                            <li>
                                                <i class={$A.icons.columns.money} />
                                                <div class="vp:sh-row-info">
                                                    <p>
                                                        <b>{roi.money.value}</b>{" "}
                                                        <span>
                                                            {
                                                                Object.fromEntries(
                                                                    $A.currencies.map(({ id, name }) => [id, name]),
                                                                )[roi.money.unit]
                                                            }
                                                        </span>
                                                    </p>
                                                    <small>{$L.l572}</small>
                                                </div>
                                            </li>
                                            {/** Time to realize */}
                                            <li>
                                                <i class={$A.icons.columns.date} />
                                                <div class="vp:sh-row-info">
                                                    <p>
                                                        <b>{roi.time.value}</b>{" "}
                                                        <span>
                                                            {
                                                                Object.fromEntries(
                                                                    $A.time.durations.map(({ id, name }) => [id, name]),
                                                                )[roi.time.unit]
                                                            }
                                                        </span>
                                                    </p>
                                                    <small>{$L.l573}</small>
                                                </div>
                                            </li>
                                            {/** Time savings */}
                                            <li>
                                                <i class={$A.icons.columns.timestamp} />
                                                <div class="vp:sh-row-info">
                                                    <p>
                                                        <b>{saving.time.value}</b>{" "}
                                                        <span>
                                                            {
                                                                Object.fromEntries(
                                                                    $A.time.durations.map(({ id, name }) => [id, name]),
                                                                )[saving.time.unit]
                                                            }
                                                            {" / "}
                                                            {
                                                                Object.fromEntries(
                                                                    $A.time.intervals.map(({ id, name }) => [id, name]),
                                                                )[saving.frequency]
                                                            }
                                                        </span>
                                                    </p>
                                                    <small>{$L.l575}</small>
                                                </div>
                                            </li>
                                            {/** People impacted */}
                                            <li>
                                                <i class={$A.icons.ui.users} />
                                                <div class="vp:sh-row-info">
                                                    <p>
                                                        <b>{saving.people}</b>
                                                    </p>
                                                    <small>{$L.l578}</small>
                                                </div>
                                            </li>
                                        </ul>
                                    </td>
                                </tr>
                            ) : null}
                            {/** Timeline */}
                            <tr>
                                <th>{$L.l194}</th>
                                <td>
                                    <ul class="vp:sh-timeline">
                                        {/** Requested */}
                                        <li>
                                            <div>
                                                <span>{$U.date.local(utc(created))}</span>
                                                <small
                                                    class="vp:sh-status-badge"
                                                    style={`--color: var(${$A.safe.color("flag", "requested")});`}
                                                >
                                                    {$A.safe.label("status", "requested")}
                                                </small>
                                            </div>
                                            <small>{justification}</small>
                                            {m(UserProfile, { entity: owner, profile: { mini: true } })}
                                        </li>
                                        {/** Approved */}
                                        {approval && (
                                            <li>
                                                <div>
                                                    <span>{$U.date.local(utc(approval.created))}</span>
                                                    <small
                                                        class="vp:sh-status-badge"
                                                        style={`--color: var(${$A.safe.color("flag", "approved")});`}
                                                    >
                                                        {$A.safe.label("status", "approved")}
                                                    </small>
                                                </div>
                                                <small>{approval.note}</small>
                                                {m(UserProfile, {
                                                    entity: approval?.owner,
                                                    profile: { mini: true },
                                                })}
                                            </li>
                                        )}
                                        {/** Rejected */}
                                        {rejection && (
                                            <li>
                                                <div>
                                                    <span>{$U.date.local(utc(rejection.created))}</span>
                                                    <small
                                                        class="vp:sh-status-badge"
                                                        style={`--color: var(${$A.safe.color("flag", "rejected")});`}
                                                    >
                                                        {$A.safe.label("status", "rejected")}
                                                    </small>
                                                </div>
                                                <small>{rejection.note}</small>
                                                {m(UserProfile, {
                                                    entity: rejection.owner,
                                                    profile: { mini: true },
                                                })}
                                            </li>
                                        )}
                                    </ul>
                                </td>
                            </tr>
                        </tbody>
                    </table>
                </div>
            );
        },
    };
};
