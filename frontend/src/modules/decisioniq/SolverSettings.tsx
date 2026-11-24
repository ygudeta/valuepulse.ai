import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";

type Item = { id: string; label: string; available: boolean; description: string };
type Settings = {
    solvers: Array<Item>;
    gurobi: { configured: boolean; summary?: string; fileName?: string; uploadedBy?: string; uploadedAt?: string };
    cuoptUrl?: string;
    canManage: boolean;
    cuoptDatabricksConnectionId?: number | null;
    cuoptAccelerator: string;
    databricksConnections: Array<{ id: number; name: string; host?: string }>;
};

const ICON: Record<string, string> = {
    highs: "vp:i-[hugeicons--chart-relationship]",
    scip: "vp:i-[hugeicons--google]",
    cpsat: "vp:i-[hugeicons--puzzle]",
    cbc: "vp:i-[hugeicons--git-branch]",
    gurobi: "vp:i-[hugeicons--license]",
    cuopt: "vp:i-[hugeicons--cpu]",
    cuopt_dbx: "vp:i-[hugeicons--cpu-charge]",
    compare: "vp:i-[hugeicons--ranking]",
};

/**
 * DecisionIQ solvers: which ones the DecisionIQ service can run, the company's Gurobi licence (uploaded here, stored
 * encrypted, never shown again) and the address of a cuOpt server (cuOpt needs an NVIDIA GPU).
 */
export const SolverSettings: m.ClosureComponent<VPTypeApp.DialogAttributes & { onChange?: () => void }> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "medium";
    let s: Settings | null = null,
        error = "",
        saving = "",
        cuopt = "";
    const load = () =>
        $U.http
            .query({ url: "/decisioniq/solvers", background: true } as any)
            .then((r: any) => ((s = r?.data ?? r), (cuopt = s?.cuoptUrl ?? "")))
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(m.redraw);
    const save = (body: object, what: string) => {
        saving = what;
        error = "";
        $U.http
            .query({ url: "/decisioniq/solvers", method: "PUT", body } as any)
            .then((r: any) => {
                s = r?.data ?? r;
                cuopt = s?.cuoptUrl ?? "";
                attrs.onChange?.();
                $U.toast.open({ type: "success", message: $L.l4219 });
            })
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(() => ((saving = ""), m.redraw()));
    };
    const upload = (input: HTMLInputElement) => {
        const f = input.files?.[0];
        if (!f) return;
        f.text().then((text) => save({ gurobiLicense: text, gurobiFileName: f.name }, "gurobi"));
        input.value = "";
    };
    load();
    return {
        view: () => (
            <article class="SolverSettings">
                <header>
                    <span data-icon>
                        <i class="vp:i-[hugeicons--calculator-01]" />
                    </span>
                    <div>
                        <h3>{$L.l4207}</h3>
                        <small>{$L.l4208}</small>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div data-body>
                    {error && <div class="vp:alert vp:alert-error vp:text-sm">{error}</div>}
                    {!s ? (
                        <p class="vp:h-60 vp:skeleton vp:rounded-box" />
                    ) : (
                        [
                            <ul data-solvers>
                                {s.solvers.map((x) => (
                                    <li data-ok={x.available ? "" : undefined}>
                                        <i class={ICON[x.id] ?? "vp:i-[hugeicons--calculator-01]"} />
                                        <span>
                                            <b>{x.label}</b>
                                            <small>{x.description}</small>
                                        </span>
                                        <em data-state={x.available ? "ok" : "off"}>{x.available ? $L.l4209 : $L.l4210}</em>
                                    </li>
                                ))}
                            </ul>,
                            <section data-config>
                                <h4>
                                    <i class={ICON.gurobi} /> {$L.l4211}
                                </h4>
                                {s.gurobi.configured ? (
                                    <p data-on-file>
                                        <b>{s.gurobi.fileName}</b> · {s.gurobi.summary}
                                        <small>
                                            {$L.l4212.replace("%by%", s.gurobi.uploadedBy ?? "").replace("%at%", s.gurobi.uploadedAt ? new Date(s.gurobi.uploadedAt).toLocaleString() : "")}
                                        </small>
                                    </p>
                                ) : (
                                    <small>{$L.l4213}</small>
                                )}
                                {s.canManage && (
                                    <div data-row>
                                        <label class={`vp:btn vp:btn-sm ${saving ? "vp:btn-disabled" : ""}`}>
                                            <i class={saving == "gurobi" ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--upload-04]"} />
                                            {s.gurobi.configured ? $L.l4214 : $L.l4215}
                                            <input type="file" hidden accept=".lic,.txt,text/plain" onchange={(e: Event) => upload(e.target as HTMLInputElement)} />
                                        </label>
                                        {s.gurobi.configured && (
                                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost vp:text-error" disabled={!!saving} onclick={() => confirm($L.l4216) && save({ removeGurobi: true }, "gurobi")}>
                                                {$L.l045}
                                            </button>
                                        )}
                                    </div>
                                )}
                            </section>,
                            <section data-config>
                                <h4>
                                    <i class={ICON.cuopt_dbx} /> {$L.l4247}
                                </h4>
                                <small>{$L.l4248}</small>
                                {s.canManage ? (
                                    <div data-row>
                                        <select
                                            class="vp:select vp:select-sm vp:flex-1"
                                            disabled={!!saving}
                                            onchange={(e: Event) => save({ cuoptDatabricksConnectionId: Number((e.target as HTMLSelectElement).value) }, "dbx")}
                                        >
                                            <option value="0" selected={!s.cuoptDatabricksConnectionId}>
                                                {$L.l4249}
                                            </option>
                                            {s.databricksConnections.map((c) => (
                                                <option value={c.id} selected={s!.cuoptDatabricksConnectionId == c.id}>
                                                    {c.name}
                                                </option>
                                            ))}
                                        </select>
                                        <select
                                            class="vp:select vp:select-sm vp:w-40"
                                            disabled={!!saving}
                                            onchange={(e: Event) => save({ cuoptAccelerator: (e.target as HTMLSelectElement).value }, "dbx")}
                                        >
                                            <option value="GPU_1xA10" selected={s.cuoptAccelerator == "GPU_1xA10"}>
                                                A10 · 24 GB
                                            </option>
                                            <option value="GPU_1xH100" selected={s.cuoptAccelerator == "GPU_1xH100"}>
                                                H100 · 80 GB
                                            </option>
                                        </select>
                                        {saving == "dbx" && <i class={$A.icons.ui.spinnerRing} />}
                                    </div>
                                ) : (
                                    <code>{s.databricksConnections.find((c) => c.id == s!.cuoptDatabricksConnectionId)?.name ?? "–"}</code>
                                )}
                            </section>,
                            <section data-config>
                                <h4>
                                    <i class={ICON.cuopt} /> {$L.l4217}
                                </h4>
                                <small>{$L.l4218}</small>
                                {s.canManage ? (
                                    <div data-row>
                                        <input class="vp:input vp:input-sm vp:flex-1 vp:font-mono" placeholder="http://gpu-server:5000" value={cuopt} oninput={(e: Event) => (cuopt = (e.target as HTMLInputElement).value)} />
                                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={!!saving || cuopt == (s.cuoptUrl ?? "")} onclick={() => save({ cuoptUrl: cuopt }, "cuopt")}>
                                            {saving == "cuopt" && <i class={$A.icons.ui.spinnerRing} />}
                                            {$L.l047}
                                        </button>
                                    </div>
                                ) : (
                                    s.cuoptUrl && <code>{s.cuoptUrl}</code>
                                )}
                            </section>,
                            !s.canManage && <p data-note>{$L.l4220}</p>,
                        ]
                    )}
                </div>
                <footer>
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-primary vp:ml-auto" onclick={() => $U.dialog.close(attrs)}>
                        {$L.l2049}
                    </button>
                </footer>
            </article>
        ),
    };
};
