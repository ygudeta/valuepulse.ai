import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { FormInput } from "@elements/FormInput";
import { FormToggle } from "@elements/FormToggle";
import { EntityPick } from "@elements/EntityPick";
import { FormSelect } from "@elements/FormSelect";
import { PanelToggle } from "@elements/PanelToggle";
import { FormTextarea } from "@elements/FormTextarea";
import { FormSchedule } from "@elements/FormSchedule";
import { DialogControls } from "@elements/DialogControls";

interface ConnectionUpsert extends VPTypeApp.DialogAttributes {
    entity?: VPTypeConnections.ConnectionLight;
    callback?: () => void;
}

const testResults = {
    pass: "vp:text-success",
    fail: "vp:text-error",
    testing: "vp:animate-pulse vp:text-warning",
    dormant: "",
};

export const ConnectionUpsert: m.ClosureComponent<ConnectionUpsert> = ({ attrs }) => {
    let test = "dormant" as "fail" | "pass" | "testing" | "dormant";
    const { entity, callback } = attrs,
        status = {
            test: { busy: false },
            save: { busy: false },
        },
        platformsMap = new Map() as Map<
            string,
            { method?: string; credentials: { [key: string]: Record<string, any> } }
        >,
        panelsOpened = !entity,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        connectionState = $U.http.document<VPTypeConnections.ConnectionFull>({
            path: $V.api.endpoints.connections.document,
            params: { id: entity?.id },
            status: attrs._status,
        }),
        platformsState = $U.http.collection<VPTypeEnums.SupportedPlatform>({
            path: $V.api.endpoints.enums.platforms,
        }),
        authenticationsState = $U.http.collection<VPTypeEnums.Authentication>({
            path: $V.api.endpoints.enums.authentications,
        }),
        payload = {
            name: "",
            status: "active",
            note: "",
            schedule: null,
            /** every refresh schedule (the picker keeps `schedule` as the first, for older readers) */
            schedules: null,
            platform: null,
            resource: {},
            auth: {
                method: undefined as undefined | string,
                credentials: {},
            },
        },
        save = () =>
            $U.http
                .query({
                    method: entity
                        ? "PUT" //Edit
                        : "POST", //Add
                    body: $U.object.clone(payload, (cloned) => {
                        cloned.platform = (cloned.platform as any)?.key;
                    }),
                    url: entity
                        ? $V.api.endpoints.connections.document //Edit
                        : $V.api.endpoints.connections.collection, //Add
                    params: entity ? { id: entity.id } : {},
                    status: status.save,
                })
                .then(() => {
                    $U.toast.open({
                        type: "success",
                        message: payload.name + " : " + $L.l106,
                    });
                    $U.dialog.close(attrs);
                    callback?.();
                }),
        check = () => {
            test = "testing";
            $U.http
                .query({
                    body: $U.object.clone(payload, (cloned) => {
                        cloned.platform = (cloned.platform as any)?.key;
                    }),
                    method: "POST",
                    url: $V.api.endpoints.connections.test,
                    status: status.test,
                    // show why it failed (server "detail", e.g. "password authentication failed"), not only "failed"
                    error: (e: any) => {
                        const r = e?.response,
                            detail = typeof r?.detail == "string" ? r.detail.trim() : "",
                            message = typeof r?.message == "string" ? r.message.trim() : "";
                        return detail ? $L.l6051.replace("%detail%", detail) : message || $L.l168;
                    },
                })
                .then((r: any) => {
                    test = "pass";
                    // the server version when the source reports it (MariaDB, ClickHouse): "Testing succeeded … (MariaDB 11.4.2)"
                    const raw = r?.data?.version ?? r?.version,
                        version = typeof raw == "string" ? raw.trim() : "";
                    $U.toast.open({ message: version ? `${$L.l167} (${version})` : $L.l167, type: "success" });
                })
                .catch(() => (test = "fail"));
        };
    dialog._screen.size = "small";
    platformsState.get();
    authenticationsState.get();
    entity &&
        connectionState.get().then((response) => {
            const {
                platform,
                auth: { method, credentials },
            } = response;
            $U.object.populate(payload, response, ["id"]);
            platformsMap.set(platform.key, { method, credentials: { [method]: credentials } });
        });
    return {
        view: () => {
            const isBusy = attrs._status?.busy || status.test.busy || status.save.busy;
            const authentications = authenticationsState.data,
                platform = platformsState.data?.find(({ key }) => key == (payload.platform as any)?.key),
                authentication = authentications?.find(
                    ({ method }) => method == platformsMap.get(platform?.key || $V.separator)?.method,
                );
            return (
                <article class={connectionState.loading ? "vp:skeleton" : undefined}>
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">
                                {entity ? $L.l044 : $L.l046} {$L.l038}
                            </h3>
                            {entity?.name && <p class="vp:text-xs vp:opacity-80">{entity.name}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {entity && connectionState.touched && !connectionState.data ? (
                        /** No Data */
                        m(NoData, { state: connectionState, className: "vp:pt-8" })
                    ) : (
                        /** Upsert Form */
                        <>
                            <fieldset disabled={isBusy} class="vp:sh-record-grid">
                                {/** Status */}
                                {m(FormToggle, {
                                    target: payload,
                                    field: "status",
                                    positive: "active",
                                    negative: "disabled",
                                    title: $L.l485,
                                    description: $L.l486,
                                    required: true,
                                })}
                                {/** Name */}
                                {m(FormInput, { title: $L.l064, target: payload, field: "name", required: true })}
                                {/** Note */}
                                {m(FormTextarea, { title: $L.l069, target: payload, field: "note" })}
                                {/** Schedule */}
                                {m(FormSchedule, {
                                    title: $L.l333,
                                    target: payload,
                                    field: "schedule",
                                })}
                                {/** Platform */}
                                {m(EntityPick, {
                                    target: payload,
                                    field: "platform",
                                    path: $V.api.endpoints.enums.platforms,
                                    from: "platform",
                                    title: $L.l083,
                                    required: true,
                                    profiles: {
                                        floating: {
                                            onclick(platform: VPTypeEnums.SupportedPlatform, close) {
                                                payload.platform = platform as any;
                                                const platformStored = platformsMap.get(platform.key);
                                                if (platformStored) {
                                                    const { method, credentials } = platformStored;
                                                    payload.auth = {
                                                        method,
                                                        credentials: credentials[method || $V.separator] || {},
                                                    };
                                                } else {
                                                    platformsMap.set(
                                                        platform.key,
                                                        (payload.auth = { method: undefined, credentials: {} }),
                                                    );
                                                }
                                                close?.();
                                            },
                                        },
                                    },
                                })}
                                {/* Resources */}
                                <div class="vp:grid vp:gap-5">
                                    {m(PanelToggle, { title: $L.l084, required: true, opened: panelsOpened })}
                                    {platform?.resource?.map(({ key, label, required }) =>
                                        m(FormInput, { title: label, target: payload.resource, field: key, required }),
                                    )}
                                </div>
                                {/** Auth Related */}
                                <div class="vp:grid vp:gap-5">
                                    {m(PanelToggle, { title: $L.l487, required: true, opened: panelsOpened })}
                                    {/* Authentication */}
                                    {(payload.platform as any)?.key &&
                                        m(FormSelect, {
                                            title: $L.l039,
                                            target: payload.auth,
                                            field: "method",
                                            required: true,
                                            options: authentications?.filter(({ method }) =>
                                                platform?.auth?.includes(method),
                                            ),
                                            id: "method",
                                            name: "label",
                                            onChange: (method: string) => {
                                                const platformStored = platformsMap.get(platform?.key || $V.separator);
                                                platformStored && (platformStored.method = method);
                                                payload.auth = {
                                                    method,
                                                    credentials: platformStored?.credentials[method] || {},
                                                };
                                            },
                                            beforeChange: () => {
                                                const method = payload.auth.method,
                                                    platformStored = platformsMap.get(platform?.key || $V.separator);
                                                if (platformStored && method) {
                                                    platformStored.method = method;
                                                    platformStored.credentials[method] = payload.auth.credentials;
                                                }
                                            },
                                        })}
                                    {/* Credentials */}
                                    {authentication?.credentials?.map(({ key, label, required }) => {
                                        const keyLower = key.toLocaleLowerCase();
                                        return m(FormInput, {
                                            title: label,
                                            target: payload.auth.credentials,
                                            field: key,
                                            required,
                                            type:
                                                ["password", "token", "secret", "private"].some((field) =>
                                                    keyLower.includes(field),
                                                ) && !keyLower.includes("uri")
                                                    ? "password"
                                                    : "text",
                                        });
                                    })}
                                </div>
                            </fieldset>
                            <footer class={isBusy ? "vp:skeleton" : undefined}>
                                {/** Test */}
                                <button
                                    disabled={isBusy}
                                    class={`vp:btn vp:ml-auto ${testResults[test]}`.trim()}
                                    onclick={check}
                                >
                                    <i class={status.test.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.bulb} />
                                    {$L.l048}
                                </button>
                                {/** Save */}
                                <button disabled={isBusy} class="vp:btn vp:btn-primary" onclick={save}>
                                    <i class={status.save.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                    {$L.l047}
                                </button>
                            </footer>
                        </>
                    )}
                </article>
            );
        },
    };
};
