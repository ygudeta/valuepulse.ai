import m from "mithril";
import { ScheduleStatus } from "@elements/ScheduleStatus";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ChartBoard } from "@elements/ChartBoard";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { DialogControls } from "@elements/DialogControls";
import { FloatingPopper } from "@elements/FloatingPopper";
import { UserProfile } from "@modules/users/UserProfile";
import { RepositoryProfile } from "@modules/repositories/RepositoryProfile";

interface ProfileResult extends VPTypeApp.DialogAttributes {
    entity: VPTypeRepositories.QualityProfileLight;
    repository: VPTypeRepositories.RepositoryCompound;
}

export const ProfileResult: m.ClosureComponent<ProfileResult> = ({ attrs }) => {
    const { entity, repository } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        profileState = $U.http.document<VPTypeRepositories.QualityProfileFull>({
            path: $V.api.endpoints.repository.profile,
            params: { id: repository.id, profile: entity?.id },
        });
    dialog._screen.controls = true;
    dialog._screen.size = "large";
    profileState.get().then((profile) => (profile.checks[0]._expanded = true));
    return {
        view: () => {
            const profile = profileState.data,
                { icons, items } = $A.computed.repository(repository.type);
            return (
                <article class="ProfileResult">
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l331}</h3>
                            <p class="vp:text-xs vp:opacity-80">{entity.name}</p>
                        </div>
                        {m(DialogControls, { dialog: attrs, join: true })}
                    </header>
                    {!profileState.touched ? (
                        /** Loader */
                        m(SkeletonRecord)
                    ) : !profile ? (
                        /** No Data */
                        m(NoData, { state: profileState, className: "vp:pt-8" })
                    ) : (
                        /** Profile */
                        <section class="vp:sh-record-grid vp:pt-0">
                            {/** Note (Description) */}
                            <p class="vp:pt-2">{profile.note}</p>
                            {/** Meta Data */}
                            <table class="vp:sh-stats-table">
                                <tbody>
                                    {/** Repository */}
                                    <tr>
                                        <th>{$A.safe.label("repository", repository.type, $L.l042)}</th>
                                        <td>
                                            {m(RepositoryProfile, {
                                                entity: repository,
                                                profile: { alternate: true },
                                            })}
                                        </td>
                                    </tr>
                                    {/** Owner */}
                                    <tr>
                                        <th>{$L.l088}</th>
                                        <td>{profile.owner && m(UserProfile, { entity: profile.owner })}</td>
                                    </tr>
                                    {/** Created */}
                                    <tr>
                                        <th>{$L.l089}</th>
                                        <td>{$U.date.local(profile.created)}</td>
                                    </tr>
                                    {/** Schedule */}
                                    <tr>
                                        <th>{$L.l333}</th>
                                        <td>{(profile.schedule || (profile as any).schedules) && m(ScheduleStatus, { item: profile as any })}</td>
                                    </tr>
                                </tbody>
                            </table>
                            {/** Results & Print */}
                            <div class="vp:sh-stats-sticky vp:justify-start vp:[&_b]:sh-status-badge">
                                {/** Definitions */}
                                <span>
                                    <b style="--color: var(--color-ash);">{profile.checks.length || 0}</b>
                                    {items}
                                </span>
                                {/** Results */}
                                <span>
                                    <b style="--color: var(--color-ash);">
                                        {Object.values(profile.aggregated).reduce(
                                            (sum, value) => sum + (value || 0),
                                            0,
                                        )}
                                    </b>
                                    {$L.l353}
                                </span>
                                {/** Passed */}
                                <span>
                                    <b style="--color: var(--color-success);">{profile.aggregated.passed || 0}</b>
                                    {$L.l346}
                                </span>
                                {/** Failed */}
                                <span>
                                    <b style="--color: var(--color-error);">{profile.aggregated.failed || 0}</b>
                                    {$L.l347}
                                </span>
                                {/** Warning */}
                                <span>
                                    <b style="--color: var(--color-warning);">{profile.aggregated.warning || 0}</b>
                                    {$L.l348}
                                </span>
                                {/** Suspicious */}
                                <span>
                                    <b style="--color: var(--color-ash);">{profile.aggregated.suspicious || 0}</b>
                                    {$L.l349}
                                </span>
                                {/** Print */}
                                <button
                                    class="vp:btn vp:ml-auto vp:btn-sm"
                                    onclick={(event: Event) =>
                                        $U.export.print(
                                            (event.target as HTMLButtonElement).closest("section"),
                                            `${entity.name} - ${$L.l331} - ${Date.now()}`,
                                        )
                                    }
                                >
                                    <i class={$A.icons.ui.printer} />
                                    {$L.l503}
                                </button>
                            </div>
                            {/** Checks (Definitions) */}
                            <ul class="vp:sh-list-data">
                                {profile.checks.map((check) => {
                                    const { type, name, rules, findings } = check,
                                        isExpanded = !!check._expanded;
                                    return (
                                        <li>
                                            {/** Highlight */}
                                            <div data-list-header>
                                                {/* Definition Icon */}
                                                {m(FloatingPopper, {
                                                    options: { mode: "tooltip" },
                                                    anchor: (
                                                        <i
                                                            class={`${(icons as any)[type] || $A.icons.ui.pulseDT} vp:size-5 vp:text-ash`}
                                                        />
                                                    ),
                                                    content: type,
                                                })}
                                                {/** Name & Cumulative Stats */}
                                                <p class="vp:sh-row-info">
                                                    <b>{name}</b>
                                                    <small class="vp:flex vp:gap-2 vp:[&_b]:mr-1">
                                                        <span>
                                                            <b>{rules.length}</b>
                                                            {$L.l332},
                                                        </span>
                                                        <span>
                                                            <b>
                                                                {rules.reduce(
                                                                    (acc, rule) => acc + (rule.conditions?.length || 0),
                                                                    0,
                                                                )}
                                                            </b>
                                                            {$L.l354} &
                                                        </span>
                                                        <span>
                                                            <b>{Object.entries(findings || {}).length}</b>
                                                            {$L.l355}
                                                        </span>
                                                    </small>
                                                </p>
                                                {/** Expand / Collapse */}
                                                {m(FloatingPopper, {
                                                    options: { mode: "tooltip" },
                                                    anchor: (
                                                        <button
                                                            class="vp:btn vp:ml-auto vp:btn-square vp:btn-sm"
                                                            onclick={() => (check._expanded = !isExpanded)}
                                                        >
                                                            <i
                                                                class={
                                                                    isExpanded
                                                                        ? $A.icons.ui.chevronUp
                                                                        : $A.icons.ui.chevronDown
                                                                }
                                                            />
                                                        </button>
                                                    ),
                                                    content: isExpanded ? $L.l489 : $L.l488,
                                                })}
                                            </div>
                                            {/** Rules & Findings */}
                                            {isExpanded && (
                                                <div data-list-details>
                                                    {/** Findings */}
                                                    <table data-list-stats>
                                                        <tbody>
                                                            {findings?.map(({ label, value }) => (
                                                                <tr>
                                                                    <td>{label}</td>
                                                                    <td>{value}</td>
                                                                </tr>
                                                            ))}
                                                        </tbody>
                                                    </table>
                                                    {/** Rules & Conditions */}
                                                    <div data-list-table>
                                                        <table>
                                                            {/** Header */}
                                                            <thead>
                                                                <tr>
                                                                    <td>
                                                                        {$L.l350} & {$L.l354}
                                                                    </td>
                                                                    <td>{$L.l352}</td>
                                                                    <td>{$L.l353}</td>
                                                                    <td>
                                                                        {$L.l311} & {$L.l356}
                                                                    </td>
                                                                </tr>
                                                            </thead>
                                                            {/** Bodies */}
                                                            {rules.map((rule) => (
                                                                <tbody>
                                                                    {/** Rule */}
                                                                    <tr>
                                                                        <td colspan="4">
                                                                            <b
                                                                                style={`color:var(${$A.safe.color("named", rule.color)});`}
                                                                            >
                                                                                {rule.label}
                                                                            </b>
                                                                        </td>
                                                                    </tr>
                                                                    {/** Conditions */}
                                                                    {rule.conditions.map((condition, index) => (
                                                                        <tr
                                                                            class={
                                                                                index == 0
                                                                                    ? undefined
                                                                                    : "vp:[&_td:last-child]:border-r!"
                                                                            }
                                                                        >
                                                                            <td>{condition.label}</td>
                                                                            <td>
                                                                                <b>{condition.value}</b>
                                                                            </td>
                                                                            <td class="vp:w-0 vp:whitespace-nowrap">
                                                                                <div class="vp:inline-flex vp:gap-2 vp:text-center vp:[&_b]:min-w-6 vp:[&_b]:sh-status-badge">
                                                                                    {/** Passed */}
                                                                                    {m(FloatingPopper, {
                                                                                        options: { mode: "tooltip" },
                                                                                        anchor: (
                                                                                            <b style="--color: var(--color-success);">
                                                                                                {condition.passed || 0}
                                                                                            </b>
                                                                                        ),
                                                                                        content: $L.l346,
                                                                                    })}
                                                                                    {/** Failed */}
                                                                                    {m(FloatingPopper, {
                                                                                        options: { mode: "tooltip" },
                                                                                        anchor: (
                                                                                            <b style="--color: var(--color-error);">
                                                                                                {condition.failed || 0}
                                                                                            </b>
                                                                                        ),
                                                                                        content: $L.l347,
                                                                                    })}
                                                                                    {/** Warning */}
                                                                                    {m(FloatingPopper, {
                                                                                        options: { mode: "tooltip" },
                                                                                        anchor: (
                                                                                            <b style="--color: var(--color-warning);">
                                                                                                {condition.warning || 0}
                                                                                            </b>
                                                                                        ),
                                                                                        content: $L.l348,
                                                                                    })}
                                                                                    {/** Suspicious */}
                                                                                    {m(FloatingPopper, {
                                                                                        options: { mode: "tooltip" },
                                                                                        anchor: (
                                                                                            <b style="--color: var(--color-ash);">
                                                                                                {condition.suspicious ||
                                                                                                    0}
                                                                                            </b>
                                                                                        ),
                                                                                        content: $L.l349,
                                                                                    })}
                                                                                </div>
                                                                            </td>
                                                                            {/** Chart */}
                                                                            {index == 0 && (
                                                                                <td rowspan={rule.conditions.length}>
                                                                                    {!!rule.chart &&
                                                                                        m(ChartBoard, {
                                                                                            option: rule.chart.option,
                                                                                            className:
                                                                                                "vp:min-h-16! vp:min-w-48!",
                                                                                        })}
                                                                                </td>
                                                                            )}
                                                                        </tr>
                                                                    ))}
                                                                </tbody>
                                                            ))}
                                                        </table>
                                                    </div>
                                                </div>
                                            )}
                                        </li>
                                    );
                                })}
                            </ul>
                        </section>
                    )}
                </article>
            );
        },
    };
};
