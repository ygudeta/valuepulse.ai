import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import { FloatingPopper } from "@elements/FloatingPopper";
import { branchScope } from "@modules/products/OntologyBranch";

/**
 * Ontology actions: governed changes to the data from the ontology (ground an aircraft, close a store...).
 * A person requests a change on one row, an owner/custodian of the product approves or declines it, the change is
 * written to the source with the replaced values kept for Undo, and everything is audited. Definitions live in the
 * ontology (Action types), runs in "Requests".
 */
type Field = { column: string; label?: string | null; allowed?: Array<string> | null; required: boolean };
export type ActionType = {
    id: string;
    name: string;
    description?: string | null;
    entityId: string;
    keyColumn?: string | null;
    fields: Array<Field>;
    requiresApproval: boolean;
    enabled: boolean;
    updatedBy?: string | null;
};
type Run = {
    _key: string;
    actionName: string;
    entityName: string;
    keyColumn: string;
    keyValue: string;
    changes: Record<string, string | null>;
    previous: Record<string, string | null>;
    reason?: string | null;
    status: "pending" | "applied" | "rejected" | "failed" | "reverted";
    requestedBy?: string;
    requestedAt: string;
    decidedBy?: string | null;
    decidedAt?: string | null;
    note?: string | null;
    sql?: string | null;
    via?: string | null;
    error?: string | null;
    revertedBy?: string | null;
};
type Store = { version: number; actions: Array<ActionType>; runs: Array<Run>; loading: boolean };
type Entity = VPTypeProducts.OntologyEntityNode;

const stores = new Map<string, Store>();
// on a branch the action types are read from and saved to the branch (the live ones stay as they are)
const url = (productId: string | number, path = "") =>
    !path && branchScope.id ? `/products/${productId}/ontology/branches/${branchScope.id}/actions` : `/products/${productId}/ontology/${path || "actions"}`;

/** The product's action types and requests (shared by the header button, the panel and the row menus). */
export const actionsOf = (productId: string | number, refresh = false): Store => {
    const id = String(productId) + (branchScope.id ? `:${branchScope.id}` : "");
    let s = stores.get(id);
    if (!s || refresh) {
        s = s ?? { version: 1, actions: [], runs: [], loading: true };
        stores.set(id, s);
        s.loading = true;
        $U.http
            .query<any>({ url: url(id), background: true } as any)
            .then((r: any) => {
                const d = r?.data ?? r;
                Object.assign(s!, { version: d.version ?? 1, actions: d.actions ?? [], runs: d.runs ?? [] });
            })
            .catch(() => undefined)
            .finally(() => ((s!.loading = false), m.redraw()));
    }
    return s;
};

const when = (iso?: string | null) => (iso ? new Date(iso).toLocaleString() : "");
const statusLabel: Record<Run["status"], string> = {
    pending: $L.l5246,
    applied: $L.l5247,
    rejected: $L.l5248,
    failed: $L.l5249,
    reverted: $L.l5250,
};

/** Header button: "Actions" with the number of requests waiting for a decision. */
export const OntologyActionsButton: m.Component<{ productId: string | number; entities: Array<Entity> }> = {
    view: ({ attrs: { productId, entities } }) => {
        const s = actionsOf(productId);
        const pending = s.runs.filter((r) => r.status == "pending").length;
        return (
            <button
                type="button"
                class="vp:btn vp:btn-sm"
                data-actions-button
                onclick={() => $U.dialog.open(OntologyActionsPanel, { productId, entities })}
            >
                <i class="vp:i-[hugeicons--flash]" />
                {$L.l5244}
                {pending > 0 && <span class="vp:badge vp:badge-sm vp:badge-warning">{pending}</span>}
            </button>
        );
    },
};

/** The panel: requests to decide on (and the history), and the action types defined on this ontology. */
export const OntologyActionsPanel: m.ClosureComponent<
    VPTypeApp.DialogAttributes & { productId: string | number; entities: Array<Entity> }
> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "big";
    let tab: "requests" | "types" = "requests",
        busy = "",
        note = "",
        draft: ActionType | null = null,
        allowedText = "",
        error = "";
    const store = () => actionsOf(attrs.productId, false);
    actionsOf(attrs.productId, true);
    const decide = (run: Run, what: "approve" | "reject" | "undo") => {
        busy = run._key + what;
        error = "";
        $U.http
            .query({
                url: url(attrs.productId, `action-runs/${run._key}/${what}`),
                method: "POST",
                body: { note: note || undefined },
            } as any)
            .then((r: any) => {
                const d = r?.data ?? r;
                $U.toast.open({
                    type: d.status == "failed" ? "error" : "success",
                    message: `${run.actionName} · ${run.keyValue}: ${statusLabel[d.status as Run["status"]] ?? d.status}`,
                });
                note = "";
            })
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(() => ((busy = ""), actionsOf(attrs.productId, true), m.redraw()));
    };
    const saveTypes = (actions: Array<ActionType>) => {
        busy = "save";
        error = "";
        return $U.http
            .query({ url: url(attrs.productId), method: "PUT", body: { version: store().version, actions } } as any)
            .then(() => ((draft = null), $U.toast.open({ type: "success", message: $L.l5262 })))
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(() => ((busy = ""), actionsOf(attrs.productId, true), m.redraw()));
    };
    const entityName = (id: string) => attrs.entities.find((e) => e.key == id)?.name ?? id;
    const columnsOf = (id: string) => attrs.entities.find((e) => e.key == id)?.columns ?? [];

    return {
        view: () => {
            const s = store();
            const pending = s.runs.filter((r) => r.status == "pending");
            const rest = s.runs.filter((r) => r.status != "pending");
            const row = (r: Run) => (
                <li data-run data-status={r.status}>
                    <div data-run-head>
                        <b>{r.actionName}</b>
                        <span>
                            {r.entityName} <code>{r.keyValue}</code>
                        </span>
                        <em data-pill={r.status}>{statusLabel[r.status]}</em>
                    </div>
                    <ul data-diff>
                        {Object.entries(r.changes).map(([col, v]) => (
                            <li>
                                <small>{col}</small>
                                <s>{r.previous?.[col] ?? "—"}</s>
                                <i class={$A.icons.ui.arrowRight} />
                                <b>{v ?? "—"}</b>
                            </li>
                        ))}
                    </ul>
                    {r.reason && <q>{r.reason}</q>}
                    <small data-meta>
                        {$L.l5251.replace("%who%", r.requestedBy ?? "").replace("%when%", when(r.requestedAt))}
                        {r.decidedBy &&
                            ` · ${$L.l5252.replace("%who%", r.decidedBy).replace("%when%", when(r.decidedAt))}`}
                        {r.revertedBy && ` · ${$L.l5253.replace("%who%", r.revertedBy)}`}
                    </small>
                    {r.note && <small data-note>{r.note}</small>}
                    {r.error && <small data-error>{r.error}</small>}
                    {r.sql && (
                        <details>
                            <summary>
                                {$L.l5254} {r.via ? `· ${r.via}` : ""}
                            </summary>
                            <pre>
                                <code>{r.sql}</code>
                            </pre>
                        </details>
                    )}
                    <div data-run-actions>
                        {r.status == "pending" && [
                            <button
                                type="button"
                                class="vp:btn vp:btn-primary vp:btn-sm"
                                disabled={!!busy}
                                onclick={() => decide(r, "approve")}
                            >
                                <i
                                    class={
                                        busy == r._key + "approve"
                                            ? $A.icons.ui.spinnerRing
                                            : "vp:i-[hugeicons--checkmark-circle-02]"
                                    }
                                />
                                {$L.l5255}
                            </button>,
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm"
                                disabled={!!busy}
                                onclick={() => decide(r, "reject")}
                            >
                                {$L.l5256}
                            </button>,
                        ]}
                        {r.status == "applied" && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm"
                                disabled={!!busy}
                                onclick={() => decide(r, "undo")}
                            >
                                <i
                                    class={
                                        busy == r._key + "undo" ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--undo-02]"
                                    }
                                />
                                {$L.l5257}
                            </button>
                        )}
                    </div>
                </li>
            );
            return (
                <article class="OntologyActions">
                    <header>
                        <span data-icon>
                            <i class="vp:i-[hugeicons--flash]" />
                        </span>
                        <div>
                            <h3>{$L.l5244}</h3>
                            <small>{$L.l5245}</small>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <nav role="tablist" class="vp:tabs-border vp:tabs">
                        <button
                            type="button"
                            role="tab"
                            class={`vp:tab ${tab == "requests" ? "vp:tab-active" : ""}`}
                            onclick={() => (tab = "requests")}
                        >
                            {$L.l5258}{" "}
                            {pending.length > 0 && (
                                <span class="vp:ml-1 vp:badge vp:badge-sm vp:badge-warning">{pending.length}</span>
                            )}
                        </button>
                        <button
                            type="button"
                            role="tab"
                            class={`vp:tab ${tab == "types" ? "vp:tab-active" : ""}`}
                            onclick={() => (tab = "types")}
                        >
                            {$L.l5259} <span class="vp:ml-1 vp:opacity-60">{s.actions.length}</span>
                        </button>
                    </nav>
                    <div data-body>
                        {error && <div class="vp:alert vp:text-sm vp:alert-error">{error}</div>}
                        {tab == "requests" ? (
                            s.loading && !s.runs.length ? (
                                <p class="vp:h-40 vp:skeleton vp:rounded-box" />
                            ) : !s.runs.length ? (
                                <p data-empty>{$L.l5260}</p>
                            ) : (
                                [
                                    pending.length > 0 && (
                                        <label class="vp:grid vp:gap-1 vp:text-xs">
                                            <span class="vp:text-ash">{$L.l5261}</span>
                                            <input
                                                class="vp:input vp:w-full vp:input-sm"
                                                value={note}
                                                oninput={(e: InputEvent) =>
                                                    (note = (e.target as HTMLInputElement).value)
                                                }
                                            />
                                        </label>
                                    ),
                                    <ol data-runs>{[...pending, ...rest].map(row)}</ol>,
                                ]
                            )
                        ) : (
                            <section data-types>
                                <ol>
                                    {s.actions.map((a) => (
                                        <li>
                                            <div>
                                                <b>{a.name}</b>
                                                <small>
                                                    {entityName(a.entityId)} ·{" "}
                                                    {a.fields.map((f) => f.label || f.column).join(", ")} ·{" "}
                                                    {a.requiresApproval ? $L.l5263 : $L.l5264}
                                                </small>
                                                {a.description && <small>{a.description}</small>}
                                            </div>
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                                disabled={!!busy}
                                                onclick={() => saveTypes(s.actions.filter((x) => x.id != a.id))}
                                            >
                                                <i class={$A.icons.ui.delete} />
                                            </button>
                                        </li>
                                    ))}
                                </ol>
                                {draft ? (
                                    <form
                                        data-new-type
                                        onsubmit={(e: Event) => {
                                            e.preventDefault();
                                            const f = draft!.fields[0];
                                            f.allowed = allowedText
                                                .split(",")
                                                .map((x) => x.trim())
                                                .filter(Boolean);
                                            saveTypes([...s.actions, draft!]);
                                        }}
                                    >
                                        <label>
                                            <span>{$L.l5265}</span>
                                            <select
                                                class="vp:select vp:select-sm"
                                                value={draft.entityId}
                                                onchange={(e: Event) => (
                                                    (draft!.entityId = (e.target as HTMLSelectElement).value),
                                                    (draft!.fields[0].column = "")
                                                )}
                                            >
                                                <option value="" disabled>
                                                    —
                                                </option>
                                                {attrs.entities.map((e) => (
                                                    <option value={e.key}>{e.name}</option>
                                                ))}
                                            </select>
                                        </label>
                                        <label>
                                            <span>{$L.l5266}</span>
                                            <input
                                                class="vp:input vp:input-sm"
                                                required
                                                value={draft.name}
                                                oninput={(e: InputEvent) =>
                                                    (draft!.name = (e.target as HTMLInputElement).value)
                                                }
                                            />
                                        </label>
                                        <label data-wide>
                                            <span>{$L.l5267}</span>
                                            <input
                                                class="vp:input vp:input-sm"
                                                value={draft.description ?? ""}
                                                oninput={(e: InputEvent) =>
                                                    (draft!.description = (e.target as HTMLInputElement).value)
                                                }
                                            />
                                        </label>
                                        <label>
                                            <span>{$L.l5268}</span>
                                            <select
                                                class="vp:select vp:select-sm"
                                                required
                                                value={draft.fields[0].column}
                                                onchange={(e: Event) =>
                                                    (draft!.fields[0].column = (e.target as HTMLSelectElement).value)
                                                }
                                            >
                                                <option value="" disabled>
                                                    —
                                                </option>
                                                {columnsOf(draft.entityId).map((c) => (
                                                    <option value={c.name}>
                                                        {c.name}
                                                        {c.label ? ` · ${c.label}` : ""}
                                                    </option>
                                                ))}
                                            </select>
                                        </label>
                                        <label>
                                            <span>{$L.l5269}</span>
                                            <input
                                                class="vp:input vp:input-sm"
                                                placeholder="Active, Maintenance, Stored"
                                                value={allowedText}
                                                oninput={(e: InputEvent) =>
                                                    (allowedText = (e.target as HTMLInputElement).value)
                                                }
                                            />
                                        </label>
                                        <label data-check>
                                            <input
                                                type="checkbox"
                                                class="vp:checkbox vp:checkbox-sm"
                                                checked={draft.requiresApproval}
                                                onchange={(e: Event) =>
                                                    (draft!.requiresApproval = (e.target as HTMLInputElement).checked)
                                                }
                                            />
                                            <span>{$L.l5270}</span>
                                        </label>
                                        <div data-wide class="vp:flex vp:gap-2">
                                            <button
                                                type="submit"
                                                class="vp:btn vp:btn-primary vp:btn-sm"
                                                disabled={!!busy || !draft.entityId || !draft.fields[0].column}
                                            >
                                                {$L.l814}
                                            </button>
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-sm"
                                                onclick={() => (draft = null)}
                                            >
                                                {$L.l815}
                                            </button>
                                        </div>
                                    </form>
                                ) : (
                                    <button
                                        type="button"
                                        class="vp:btn vp:w-fit vp:btn-sm"
                                        onclick={() => {
                                            draft = {
                                                id: "",
                                                name: "",
                                                description: "",
                                                entityId: attrs.entities[0]?.key ?? "",
                                                fields: [{ column: "", required: true }],
                                                requiresApproval: true,
                                                enabled: true,
                                            };
                                            allowedText = "";
                                        }}
                                    >
                                        <i class={$A.icons.ui.plus} />
                                        {$L.l5271}
                                    </button>
                                )}
                            </section>
                        )}
                    </div>
                </article>
            );
        },
    };
};

/** The ⚡ on a Data-tab row: the entity's actions; picking one opens the request form for this row. */
export const RowActions: m.Component<{
    productId: string | number;
    entityKey: string;
    entityName: string;
    fields?: Record<string, unknown> | null;
}> = {
    view: ({ attrs: { productId, entityKey, entityName, fields } }) => {
        const s = actionsOf(productId);
        const list = s.actions.filter((a) => a.entityId == entityKey && a.enabled);
        if (!list.length || !fields) return null;
        return m(FloatingPopper, {
            options: { placement: "right-start", trigger: "click", arrow: true },
            anchor: (
                <button
                    type="button"
                    class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                    data-row-actions
                    title={$L.l5244}
                >
                    <i class="vp:i-[hugeicons--flash]" />
                </button>
            ),
            content: (close?: () => void) => (
                <ul class="vp:sh-menu">
                    {list.map((a) => (
                        <li>
                            <button
                                type="button"
                                onclick={() => {
                                    close?.();
                                    $U.dialog.open(ActionRequestForm, { productId, action: a, entityName, fields });
                                }}
                            >
                                <i class="vp:i-[hugeicons--flash]" />
                                {a.name}
                            </button>
                        </li>
                    ))}
                </ul>
            ),
        });
    },
};

const valueOf = (fields: Record<string, unknown> | null | undefined, column: string) => {
    if (!fields) return undefined;
    const k = Object.keys(fields).find((x) => x.toLowerCase() == column.toLowerCase());
    return k == undefined ? undefined : fields[k];
};

/** Request one action on one row: the new values (pick lists when the action limits them) and why. */
export const ActionRequestForm: m.ClosureComponent<
    VPTypeApp.DialogAttributes & {
        productId: string | number;
        action: ActionType;
        entityName: string;
        fields: Record<string, unknown>;
    }
> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "small";
    const a = attrs.action;
    const values: Record<string, string> = Object.fromEntries(
        a.fields.map((f) => [f.column, String(valueOf(attrs.fields, f.column) ?? "")]),
    );
    /** shown in the header only: the server finds the row by the action's key column in the row sent */
    const key = String(
        (a.keyColumn && valueOf(attrs.fields, a.keyColumn)) ??
            Object.entries(attrs.fields).find(([k]) => /(^|_)(id|number|code)$/i.test(k))?.[1] ??
            "",
    );
    let reason = "",
        busy = false,
        error = "";
    const submit = () => {
        busy = true;
        error = "";
        $U.http
            .query({
                url: `/products/${attrs.productId}/ontology/actions/${a.id}/run`,
                method: "POST",
                body: { row: attrs.fields, values, reason },
            } as any)
            .then((r: any) => {
                const d = r?.data ?? r;
                $U.toast.open({
                    type: d.status == "failed" ? "error" : "success",
                    message: d.status == "pending" ? $L.l5272 : `${a.name}: ${statusLabel[d.status as Run["status"]]}`,
                });
                actionsOf(attrs.productId, true);
                $U.dialog.close(attrs);
            })
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(() => ((busy = false), m.redraw()));
    };
    return {
        view: () => (
            <article class="OntologyActions" data-request>
                <header>
                    <span data-icon>
                        <i class="vp:i-[hugeicons--flash]" />
                    </span>
                    <div>
                        <h3>{a.name}</h3>
                        <small>
                            {attrs.entityName} <code>{key}</code>
                        </small>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <form
                    data-body
                    onsubmit={(e: Event) => {
                        e.preventDefault();
                        submit();
                    }}
                >
                    {a.description && <p class="vp:text-sm vp:text-ash">{a.description}</p>}
                    {error && <div class="vp:alert vp:text-sm vp:alert-error">{error}</div>}
                    {a.fields.map((f) => (
                        <label class="vp:grid vp:gap-1 vp:text-sm">
                            <span class="vp:text-xs vp:font-medium vp:text-ash">
                                {f.label || f.column}{" "}
                                <small class="vp:opacity-60">
                                    · {$L.l5273.replace("%v%", String(valueOf(attrs.fields, f.column) ?? "—"))}
                                </small>
                            </span>
                            {f.allowed?.length ? (
                                <select
                                    class="vp:select vp:w-full vp:select-sm"
                                    value={values[f.column]}
                                    onchange={(e: Event) => (values[f.column] = (e.target as HTMLSelectElement).value)}
                                >
                                    {f.allowed.map((v) => (
                                        <option value={v}>{v}</option>
                                    ))}
                                </select>
                            ) : (
                                <input
                                    class="vp:input vp:w-full vp:input-sm"
                                    value={values[f.column]}
                                    oninput={(e: InputEvent) =>
                                        (values[f.column] = (e.target as HTMLInputElement).value)
                                    }
                                />
                            )}
                        </label>
                    ))}
                    <label class="vp:grid vp:gap-1 vp:text-sm">
                        <span class="vp:text-xs vp:font-medium vp:text-ash">{$L.l5274}</span>
                        <textarea
                            class="vp:textarea vp:w-full vp:textarea-sm"
                            rows={2}
                            value={reason}
                            oninput={(e: InputEvent) => (reason = (e.target as HTMLTextAreaElement).value)}
                        />
                    </label>
                    <small class="vp:text-xs vp:text-ash">{a.requiresApproval ? $L.l5275 : $L.l5276}</small>
                    <div class="vp:flex vp:gap-2">
                        <button type="submit" class="vp:btn vp:btn-primary vp:btn-sm" disabled={busy}>
                            <i class={busy ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--flash]"} />
                            {a.requiresApproval ? $L.l5277 : $L.l5278}
                        </button>
                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => $U.dialog.close(attrs)}>
                            {$L.l815}
                        </button>
                    </div>
                </form>
            </article>
        ),
    };
};
