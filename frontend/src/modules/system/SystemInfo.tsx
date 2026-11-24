import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { AppLogo } from "@elements/AppLogo";
import { DialogControls } from "@elements/DialogControls";

const statLabels = {
    users: $L.l037,
    products: $L.l006,
    connections: $L.l033,
    roles: $L.l036,
    jobs: $L.l016,
    threads: $L.l018,
    biboards: $L.l614,
    workflows: $L.l014,
};

export const SystemInfo: m.ClosureComponent<VPTypeApp.DialogAttributes> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        infoState = $U.http.document<VPTypeSystem.SystemInfo>({
            path: $V.api.endpoints.system.info,
            status: attrs._status,
        });
    dialog._screen.size = "tiny";
    infoState.get();
    return {
        view: () => {
            const info = infoState.data;
            return (
                <article
                    class={`SystemInfo vp:max-h-[min(70vh,50rem)] ${infoState.loading ? "vp:skeleton" : ""}`.trim()}
                >
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l030}</h3>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {infoState.touched && !info ? (
                        m(NoData, { state: infoState, className: "vp:pt-8" })
                    ) : (
                        <div class="vp:sh-record-grid vp:[&_th]:w-2/5 vp:[&_th]:text-ash">
                            <div class="vp:grid vp:place-items-center vp:gap-2 vp:py-2">
                                {m(AppLogo, { size: 4 })}
                                <b class="vp:text-2xl">
                                    <strong>{$L.l000[0]}</strong>
                                    <span>{$L.l000[1]}</span>
                                    <small>{$L.l000[2]}</small>
                                </b>
                                {info?.about && <p class="vp:text-center vp:text-sm vp:opacity-80">{info.about}</p>}
                            </div>
                            {info && (
                                <div class="vp:sh-row-info">
                                    <small>System</small>
                                    <div class="vp:mt-1.5 vp:sh-info-table">
                                        <table class="vp:table vp:table-sm">
                                            <tbody>
                                                <tr>
                                                    <th>{$L.l734}</th>
                                                    <td>{info?.version}</td>
                                                </tr>
                                                {info?.build && (
                                                    <tr>
                                                        <th>{$L.l735}</th>
                                                        <td>{info.build}</td>
                                                    </tr>
                                                )}
                                                {info?.released && (
                                                    <tr>
                                                        <th>{$L.l736}</th>
                                                        <td>{$U.date.local(info.released)}</td>
                                                    </tr>
                                                )}
                                                {info?.environment && (
                                                    <tr>
                                                        <th>{$L.l737}</th>
                                                        <td>{info.environment}</td>
                                                    </tr>
                                                )}
                                                {info?.license && (
                                                    <tr>
                                                        <th>{$L.l738}</th>
                                                        <td>{info.license}</td>
                                                    </tr>
                                                )}
                                                {info?.runtime?.uptime && (
                                                    <tr>
                                                        <th>{$L.l739}</th>
                                                        <td>{info.runtime.uptime}</td>
                                                    </tr>
                                                )}
                                                {info?.runtime?.server && (
                                                    <tr>
                                                        <th>{$L.l740}</th>
                                                        <td>{info.runtime.server}</td>
                                                    </tr>
                                                )}
                                                {info?.runtime?.timezone && (
                                                    <tr>
                                                        <th>{$L.l376}</th>
                                                        <td>{info.runtime.timezone}</td>
                                                    </tr>
                                                )}
                                            </tbody>
                                        </table>
                                    </div>
                                </div>
                            )}
                            {info?.company && (
                                <div class="vp:sh-row-info">
                                    <small>{$L.l035}</small>
                                    <div class="vp:mt-1.5 vp:sh-info-table">
                                        <table class="vp:table vp:table-sm">
                                            <tbody>
                                                <tr>
                                                    <th>Name</th>
                                                    <td>{info.company.name}</td>
                                                </tr>
                                                <tr>
                                                    <th>Status</th>
                                                    <td>{info.company.status}</td>
                                                </tr>
                                            </tbody>
                                        </table>
                                    </div>
                                </div>
                            )}
                            {info?.stats && (
                                <div class="vp:sh-row-info">
                                    <small>{$L.l139}</small>
                                    <div class="vp:mt-1.5 vp:sh-info-table">
                                        <table class="vp:table vp:table-sm">
                                            <tbody>
                                                {Object.entries(info.stats).map(([key, value]) => (
                                                    <tr>
                                                        <th>{statLabels[key as keyof typeof statLabels] || key}</th>
                                                        <td>
                                                            <small
                                                                class="vp:sh-status-badge"
                                                                style="--color:var(--color-base-content)"
                                                            >
                                                                {value}
                                                            </small>
                                                        </td>
                                                    </tr>
                                                ))}
                                            </tbody>
                                        </table>
                                    </div>
                                </div>
                            )}
                            {info?.links && (
                                <div class="vp:sh-row-info">
                                    <small>{$L.l417}</small>
                                    <div class="vp:my-1.5 vp:flex vp:flex-col vp:gap-3 vp:text-sm vp:[&_a]:flex vp:[&_a]:items-center vp:[&_a]:gap-2 vp:[&_a]:link-primary">
                                        {info.links.website && (
                                            <a href={info.links.website} target="_blank">
                                                <i class={$A.icons.ui.globe} /> {$L.l733}
                                            </a>
                                        )}
                                        {info.links.docs && (
                                            <a href={info.links.docs} target="_blank">
                                                <i class={$A.icons.ui.bookOpen} /> {$L.l129}
                                            </a>
                                        )}
                                        {info.links.support && (
                                            <a href={`mailto:${info.links.support}`}>
                                                <i class={$A.icons.ui.info} /> {info.links.support}
                                            </a>
                                        )}
                                    </div>
                                </div>
                            )}
                        </div>
                    )}
                </article>
            );
        },
    };
};
