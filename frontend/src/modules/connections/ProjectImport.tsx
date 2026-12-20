import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";

interface ProjectImport {
    connectionId: number | string;
}

const BASE = "/catalog/imports/connections/:id";
const body = (r: any) => (r && r.data && typeof r.data === "object" && !Array.isArray(r.data) ? r.data : r);
const why = (e: any) => (typeof e?.response?.message === "string" && e.response.message) || $L.l14461;

/**
 * "Import project manifest" on a source page: pick a project manifest (and optionally run results), see a preview of the
 * tables that matched, what each would gain and what was kept or not matched, then apply. Imports can be removed.
 * Without the right to change the source there is no action. All text from the files is shown as plain text.
 */
export const ProjectImport: m.ClosureComponent<ProjectImport> = ({ attrs }) => {
    let state: any = null,
        manifest: File | null = null,
        results: File | null = null,
        plan: any = null,
        busy = false,
        error = "";

    const load = () =>
        $U.http
            .query({ url: BASE, method: "GET", params: { id: attrs.connectionId }, background: true } as any)
            .then((r: any) => (state = body(r)))
            .catch(() => (state = null))
            .finally(() => m.redraw());
    const form = () => {
        const f = new FormData();
        if (manifest) f.append("manifest", manifest, manifest.name);
        if (results) f.append("results", results, results.name);
        return f;
    };
    const send = (step: "preview" | "apply") => {
        busy = true;
        error = "";
        $U.http
            .query({ url: BASE + "/" + step, method: "POST", params: { id: attrs.connectionId }, body: form(), background: true } as any)
            .then((r: any) => {
                plan = { ...body(r), applied: step === "apply" };
                if (step === "apply") {
                    $U.toast.open({ type: "success", message: $L.l14448 });
                    return load();
                }
            })
            .catch((e: any) => {
                error = why(e);
                if (step === "preview") plan = null;
            })
            .finally(() => ((busy = false), m.redraw()));
    };
    const remove = (id: number) => {
        busy = true;
        $U.http
            .query({ url: "/catalog/imports/:id", method: "DELETE", params: { id }, background: true } as any)
            .then(() => {
                $U.toast.open({ type: "success", message: $L.l14449 });
                plan = null;
                return load();
            })
            .catch((e: any) => (error = why(e)))
            .finally(() => ((busy = false), m.redraw()));
    };
    const pick = (which: "manifest" | "results") => (e: Event) => {
        const file = (e.target as HTMLInputElement).files?.[0] ?? null;
        which === "manifest" ? (manifest = file) : (results = file);
        plan = null;
        error = "";
    };
    const statusText = (s: string) => ({ passed: $L.l14453, failed: $L.l14454, warning: $L.l14455 })[s] ?? $L.l14456;
    const actionText = (a: string) => ({ add: $L.l14457, update: $L.l14458, same: $L.l14459, kept: $L.l14439 })[a] ?? "";

    load();
    return {
        view: () => {
            if (!state?.canManage) return null;
            return (
                <div class="vp:sh-row-info" data-project-import>
                    <small>{$L.l14430}</small>
                    <p class="vp:text-sm vp:text-ash">{$L.l14431}</p>
                    <div class="vp:mt-2 vp:flex vp:flex-wrap vp:items-end vp:gap-3">
                        <label class="vp:text-sm">
                            {$L.l14432}
                            <input type="file" accept=".json,application/json" class="vp:file-input vp:file-input-sm vp:block" data-testid="import-manifest-file" onchange={pick("manifest")} />
                        </label>
                        <label class="vp:text-sm">
                            {$L.l14433}
                            <input type="file" accept=".json,application/json" class="vp:file-input vp:file-input-sm vp:block" data-testid="import-results-file" onchange={pick("results")} />
                        </label>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-testid="import-preview" disabled={busy || !manifest} onclick={() => send("preview")}>
                            {$L.l14434}
                        </button>
                        {plan && !plan.applied && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-success" data-testid="import-apply" disabled={busy} onclick={() => send("apply")}>
                                {$L.l14435}
                            </button>
                        )}
                    </div>
                    {error && (
                        <p class="vp:mt-2 vp:text-error" role="alert" data-import-error>
                            {error}
                        </p>
                    )}
                    {plan && (
                        <div class="vp:mt-3" data-import-preview aria-live="polite">
                            <p class="vp:text-sm vp:text-ash">{plan.applied ? $L.l14448 : $L.l14450}</p>
                            <b>{$L.l14436}: {plan.matched.length}</b>
                            <ul class="vp:mt-1 vp:text-sm" data-import-matched>
                                {plan.matched.map((t: any) => (
                                    <li class="vp:mb-2" data-import-table>
                                        <b>
                                            {t.schema}.{t.name}
                                        </b>
                                        {t.description && (
                                            <span class="vp:ml-2 vp:sh-status-badge" data-import-description-action={t.descriptionAction} style="--color: var(--color-info);">
                                                {$L.l14452}: {actionText(t.descriptionAction)}
                                            </span>
                                        )}
                                        <div class="vp:text-ash">
                                            {[
                                                t.tags.length ? `${$L.l14447}: ${t.tags.join(", ")}` : "",
                                                t.columns.length ? `${$L.l14446}: ${t.columns.map((c: any) => c.name + (c.action === "kept" ? " (" + $L.l14439 + ")" : "")).join(", ")}` : "",
                                                t.upstream.length ? `${$L.l14443}: ${t.upstream.map((u: any) => u.name).join(", ")}` : "",
                                                t.tests.length ? `${$L.l14445}: ${t.tests.map((x: any) => x.name + " " + statusText(x.status)).join(", ")}` : "",
                                            ]
                                                .filter(Boolean)
                                                .join(" · ")}
                                        </div>
                                    </li>
                                ))}
                            </ul>
                            {plan.unmatched.length > 0 && (
                                <div class="vp:mt-2" data-import-unmatched>
                                    <b>{$L.l14437}: {plan.unmatched.length}</b>
                                    <ul class="vp:mt-1 vp:list-disc vp:pl-5 vp:text-sm">
                                        {plan.unmatched.map((u: any) => (
                                            <li>
                                                <b>{u.name}</b>: {u.reason}
                                            </li>
                                        ))}
                                    </ul>
                                </div>
                            )}
                            {plan.stale.length > 0 && (
                                <div class="vp:mt-2" data-import-stale>
                                    <b>{$L.l14438}: {plan.stale.length}</b>
                                    <ul class="vp:mt-1 vp:list-disc vp:pl-5 vp:text-sm">
                                        {plan.stale.map((s: string) => (
                                            <li>{s}</li>
                                        ))}
                                    </ul>
                                </div>
                            )}
                        </div>
                    )}
                    {state.imports?.length > 0 && (
                        <div class="vp:mt-3" data-import-list>
                            <small>{$L.l14441}</small>
                            <ul class="vp:mt-1 vp:text-sm">
                                {state.imports.map((i: any) => (
                                    <li class="vp:mb-1 vp:flex vp:flex-wrap vp:items-center vp:gap-2" data-import-row>
                                        <b>{i.name}</b>
                                        <span class="vp:text-ash">
                                            {i.matched} · {$U.date.local(i.updatedAt)}
                                        </span>
                                        {i.stale.length > 0 && <span class="vp:sh-status-badge">{$L.l14438}: {i.stale.length}</span>}
                                        <button type="button" class="vp:btn vp:btn-xs vp:btn-outline vp:btn-error" data-testid="import-remove" disabled={busy} onclick={() => remove(i.id)}>
                                            {$L.l14440}
                                        </button>
                                    </li>
                                ))}
                            </ul>
                        </div>
                    )}
                </div>
            );
        },
    };
};
