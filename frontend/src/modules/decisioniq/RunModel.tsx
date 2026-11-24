import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";

export type ModelGroup = { file: string; line: number; function: string; count: number; code: string; sense: string; example: string };
export type ModelInfo = {
    sense?: string;
    objective?: { terms: number; text: string };
    constraintGroups?: Array<ModelGroup>;
    otherConstraints?: number;
    variableGroups?: Array<{ name: string; count: number; category: string; example: string; lower?: number | null; upper?: number | null }>;
    lpAvailable?: boolean;
    mpsAvailable?: boolean;
    lpBytes?: number;
    mpsBytes?: number;
    error?: string;
};

const size = (b?: number) => (!b ? "" : b < 1024 * 1024 ? `${Math.round(b / 1024)} KB` : `${(b / 1024 / 1024).toFixed(1)} MB`);

/** The model file of a run (lp / mps) saved to the computer. */
const download = async (productId: string | number, runKey: string, format: "lp" | "mps") => {
    const res = await fetch(`${$V.api.endpoints.root}/products/${productId}/decisioniq/runs/${encodeURIComponent(runKey)}/model?format=${format}`, {
        credentials: "include",
    });
    if (!res.ok) {
        const body = await res.json().catch(() => null);
        return $U.toast.open({ type: "error", message: body?.message ?? res.statusText });
    }
    const name = /filename\*?=(?:UTF-8'')?"?([^";]+)/i.exec(res.headers.get("content-disposition") ?? "")?.[1] ?? `model.${format}`;
    const url = URL.createObjectURL(await res.blob());
    const a = Object.assign(document.createElement("a"), { href: url, download: decodeURIComponent(name) });
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 2000);
};

/** The template's Python, with the lines that add constraints marked and the chosen one in view. */
export const TemplateCode: m.ClosureComponent<VPTypeApp.DialogAttributes & { template: string; name: string; groups: Array<ModelGroup>; line?: number }> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.mode = "drawer";
    dialog._screen.size = "large";
    dialog._screen.controls = true;
    let source: { file: string; code: string } | null = null,
        error = "",
        copied = false,
        scrolled = false;
    const marks = new Map(attrs.groups.filter((g) => g.file.startsWith("templates/")).map((g) => [g.line, g]));
    $U.http
        .query({ url: `/decisioniq/templates/${encodeURIComponent(attrs.template)}/source`, background: true } as any)
        .then((r: any) => (source = r?.data ?? r))
        .catch((e: any) => (error = e?.response?.message || $L.l104))
        .finally(m.redraw);
    return {
        view: () => (
            <article class="TemplateCode">
                <header>
                    <div>
                        <h3>{$L.l4200}</h3>
                        <small>
                            {source?.file ?? attrs.template} · {attrs.name}
                        </small>
                    </div>
                    {source && (
                        <button
                            type="button"
                            class="vp:btn vp:btn-sm"
                            onclick={async () => {
                                await navigator.clipboard.writeText(source!.code);
                                copied = true;
                                setTimeout(() => ((copied = false), m.redraw()), 1500);
                            }}
                        >
                            <i class={copied ? "vp:i-[solar--check-circle-linear]" : "vp:i-[hugeicons--copy-01]"} />
                            {copied ? $L.l2001 : $L.l4113}
                        </button>
                    )}
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div data-code-body>
                    <p data-code-note>{$L.l4201}</p>
                    {error && <div class="vp:alert vp:alert-error vp:text-sm">{error}</div>}
                    {!source && !error && <p class="vp:h-96 vp:skeleton vp:rounded-box" />}
                    {source && (
                        <pre data-code>
                            {source.code.split("\n").map((text, i) => {
                                const n = i + 1,
                                    g = marks.get(n);
                                return (
                                    <span
                                        data-line={n}
                                        data-mark={g ? (n == attrs.line ? "focus" : "constraint") : undefined}
                                        oncreate={
                                            n == attrs.line
                                                ? ({ dom }) => !scrolled && ((scrolled = true), setTimeout(() => (dom as HTMLElement).scrollIntoView({ block: "center" }), 50))
                                                : undefined
                                        }
                                    >
                                        <em>{n}</em>
                                        <code>{text || " "}</code>
                                        {g && <b title={g.example}>× {g.count.toLocaleString()}</b>}
                                    </span>
                                );
                            })}
                        </pre>
                    )}
                </div>
            </article>
        ),
    };
};

/** Under a run: the formulation the solver got (objective, variables, constraint groups by code line), its files and code. */
export const RunModel: m.Component<{ productId: string | number; runKey: string; template: string; templateName: string; model?: ModelInfo }> = {
    view: ({ attrs: { productId, runKey, template, templateName, model } }) => {
        if (!model || model.error) return null;
        const groups = model.constraintGroups ?? [],
            total = groups.reduce((a, g) => a + g.count, 0) + (model.otherConstraints ?? 0),
            vars = model.variableGroups ?? [];
        const code = (line?: number) => $U.dialog.open(TemplateCode, { template, name: templateName, groups, line });
        return (
            <section data-run-model>
                <header>
                    <div>
                        <h4>{$L.l4194}</h4>
                        <small>{$L.l4195}</small>
                    </div>
                    <div data-model-actions>
                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => code()}>
                            <i class="vp:i-[hugeicons--source-code]" />
                            {$L.l4196}
                        </button>
                        {model.lpAvailable && (
                            <button type="button" class="vp:btn vp:btn-sm" title={$L.l4197} onclick={() => download(productId, runKey, "lp")}>
                                <i class="vp:i-[hugeicons--download-04]" />
                                .lp <small>{size(model.lpBytes)}</small>
                            </button>
                        )}
                        {model.mpsAvailable && (
                            <button type="button" class="vp:btn vp:btn-sm" title={$L.l4198} onclick={() => download(productId, runKey, "mps")}>
                                <i class="vp:i-[hugeicons--download-04]" />
                                .mps <small>{size(model.mpsBytes)}</small>
                            </button>
                        )}
                    </div>
                </header>
                <div data-model-objective>
                    <b>{model.sense == "maximize" ? "Maximize" : "Minimize"}</b>
                    <small>{$L.l4199.replace("%n%", (model.objective?.terms ?? 0).toLocaleString())}</small>
                    <code>{model.objective?.text}</code>
                </div>
                <div data-model-vars>
                    {vars.map((v) => (
                        <span data-var={v.category}>
                            <code>{v.name}</code> × {v.count.toLocaleString()} <small>{v.category.toLowerCase()}</small>
                        </span>
                    ))}
                </div>
                <table data-model-groups>
                    <thead>
                        <tr>
                            <th>{$L.l4202}</th>
                            <th>{$L.l4203}</th>
                            <th>{$L.l4204}</th>
                        </tr>
                    </thead>
                    <tbody>
                        {groups.map((g) => (
                            <tr>
                                <td data-count>{g.count.toLocaleString()}</td>
                                <td>
                                    <button type="button" data-code-link title={$L.l4205} onclick={() => code(g.file.startsWith("templates/") ? g.line : undefined)}>
                                        <code>{g.code}</code>
                                        <small>
                                            {g.file}:{g.line} · {g.function}()
                                        </small>
                                    </button>
                                </td>
                                <td data-example>
                                    <code title={g.example}>{g.example}</code>
                                </td>
                            </tr>
                        ))}
                    </tbody>
                    <tfoot>
                        <tr>
                            <td data-count>{total.toLocaleString()}</td>
                            <td colspan={2}>{$L.l4206}</td>
                        </tr>
                    </tfoot>
                </table>
            </section>
        );
    },
};
