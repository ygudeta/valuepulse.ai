import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { $V } from "@core/values";
import { NoData } from "@elements/NoData";
import { ScheduleStatus } from "@elements/ScheduleStatus";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { UserProfile } from "@modules/users/UserProfile";
import { SourceCatalogSync } from "@modules/connections/SourceCatalogSync";
import { ProjectImport } from "@modules/connections/ProjectImport";

interface ConnectionDetails {
    entity: VPTypeConnections.ConnectionLight;
    state: VPTypeApp.ArchetypeState<VPTypeConnections.ConnectionFull>;
    dialog: VPTypeApp.DialogAttributes;
    extras: {
        platformsState: VPTypeApp.ArchetypeState<VPTypeEnums.SupportedPlatform, true>;
        authenticationsState: VPTypeApp.ArchetypeState<VPTypeEnums.Authentication, true>;
    };
}

export const ConnectionDetails: m.ClosureComponent<ConnectionDetails> = ({ attrs }) => {
    const {
        state,
        extras: { platformsState, authenticationsState },
    } = attrs;
    state.touched || state.get();
    platformsState.touched || platformsState.get();
    authenticationsState.touched || authenticationsState.get();
    return {
        view: () => {
            const connection = state.data,
                platform: any = platformsState.data?.find(({ key }) => key == connection?.platform?.key),
                authentication: any = authenticationsState.data?.find(
                    ({ method }) => method == connection?.auth?.method,
                );
            return !state.touched ? (
                m(SkeletonRecord)
            ) : !connection ? (
                m(NoData, { state })
            ) : (
                <div class="vp:sh-record-grid">
                    <p>{connection.note}</p>
                    <div class="vp:sh-row-info">
                        <small>{$L.l084}</small>
                        <div class="vp:mt-1.5 vp:sh-info-table">
                            <table class="vp:table vp:table-sm">
                                <tbody>
                                    <tr>
                                        <th class="vp:text-ash">{$L.l085}</th>
                                        <td>{$A.safe.label("repository", connection.platform.type)}</td>
                                    </tr>
                                    {(platform?.resource as [])?.map(({ key, label }) => (
                                        <tr>
                                            <th class="vp:text-ash">{label}</th>
                                            <td>{connection?.resource?.[key] || "..."}</td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        </div>
                    </div>
                    <div class="vp:sh-row-info">
                        <small>{$L.l039}</small>
                        <div class="vp:mt-1.5 vp:sh-info-table">
                            <table class="vp:table vp:table-sm">
                                <tbody>
                                    <tr>
                                        <th class="vp:text-ash">{$L.l086}</th>
                                        <td>{authentication?.label}</td>
                                    </tr>
                                    {(authentication?.credentials as [])?.map(({ key, label }) => (
                                        <tr>
                                            <th class="vp:text-ash">{label}</th>
                                            <td>{connection?.auth?.credentials?.[key] || "..."}</td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        </div>
                    </div>
                    {(connection.schedule || Array.isArray(connection.schedules)) && (
                        <div class="vp:sh-row-info">
                            <small>{$L.l333}</small>
                            <p>
                                {m(ScheduleStatus, {
                                    item: connection,
                                    // Pause / Resume the metadata refresh without opening the editor
                                    save: $U.auth.can($A.permissions.connectionUpdate, $A.scopes.connections, connection)
                                        ? (schedules) =>
                                              $U.http.query({
                                                  method: "PUT",
                                                  url: $V.api.endpoints.connections.schedules,
                                                  params: { id: connection.id },
                                                  body: { schedules },
                                                  background: true,
                                              } as any)
                                        : undefined,
                                })}
                            </p>
                        </div>
                    )}
                    {connection.id != null && m(SourceCatalogSync, { connectionId: connection.id })}
                    {connection.id != null && m(ProjectImport, { connectionId: connection.id })}
                    <div class="vp:sh-row-info">
                        <small>{$L.l089}</small>
                        <p>{$U.date.local(connection.created)}</p>
                    </div>
                    <div class="vp:sh-row-info">
                        <small>{$L.l088}</small>
                        {m(UserProfile, { entity: connection.owner, profile: { className: "vp:mt-1" } })}
                    </div>
                </div>
            );
        },
    };
};
