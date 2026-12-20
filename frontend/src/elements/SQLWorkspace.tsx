import m from "mithril";
import * as monaco from "monaco-editor";
import "@core/monacoEditor";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { ScrollThumb } from "@elements/ScrollThumb";
import { EntityExport } from "@elements/EntityExport";
import { ResizePanels } from "@elements/ResizePanels";
import { ExpanderPanel } from "@elements/ExpanderPanel";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ResultView } from "@elements/DataGrid/ResultView";

export interface SQLWorkspace {
    editor: {
        model: monaco.editor.ITextModel;
        placeholder: Element;
    };
    limits?: {
        current?: number;
        list?: Array<number>;
    };
    result?: {
        key?: string; //For performance
        table?: VPTypeExplorer.ResultTable;
        /** Large results: the canvas grid over DuckDB-WASM (replaces the HTML table) */
        grid?: import("@elements/DataGrid/DataGrid").DataGrid;
        /** Run all: each statement's state; the strip above the result switches between them */
        runs?: Array<{ sql: string; state: string; rows?: number; ms?: number; error?: string }>;
        active?: number;
        /** the last run's failure: shown in place of the grid */
        failure?:
            | (import("@core/sqlErrors").SqlError & {
                  sql: string;
                  statement?: number;
                  editorLine?: number;
                  editorColumn?: number;
              })
            | null;
    };
    actions?: {
        executeQuery?: () => void;
        /** every statement in the editor (or the selection), one after another */
        executeAll?: () => void;
        showRun?: (index: number) => void;
        saveQuery?: () => void;
        formatQuery?: () => void;
        shareQuery?: () => void;
        revealFailure?: () => void;
        fixFailure?: () => void;
        setHistory?: (item: VPTypeExplorer.SQLHistory[0]) => void;
        onPlaceholder?: () => void;
    };
    elements?: {
        /** open queries, above the editor */
        tabs?: m.Children;
        /** what the statement would read, before it runs */
        estimate?: m.Children;
        profile?: m.Children;
        controls?: m.Children;
        fix?: m.Children | boolean;
    };
    status?: {
        disabled?: boolean;
        querying?: boolean;
        empty?: boolean | string;
    };
    history?: VPTypeExplorer.SQLHistory;
    className?: string;
}

/**
 * A failed statement, where the result would be: what went wrong in words, the database's message and code, where it is
 * (statement, line, column), the hint the database gave, and what to do next. Vendor ids sit behind Details.
 */
const SqlErrorPanel: m.ClosureComponent<{
    failure: NonNullable<NonNullable<SQLWorkspace["result"]>["failure"]>;
    actions?: SQLWorkspace["actions"];
}> = () => {
    let open = false,
        copied = false;
    return {
        view: ({ attrs: { failure: f, actions } }) => (
            <section data-sql-error data-kind={f.kind}>
                <header>
                    <span data-error-icon>
                        <i class="vp:i-[solar--danger-triangle-bold]" />
                    </span>
                    <div>
                        <h3>
                            {f.title}
                            {f.subject && <code>{f.subject}</code>}
                        </h3>
                        <p>
                            {f.statement ? `${$L.l3149} ${f.statement} · ` : ""}
                            {f.editorLine
                                ? `${$L.l3150} ${f.editorLine}${f.editorColumn ? `, ${$L.l2757} ${f.editorColumn}` : ""}`
                                : ""}
                        </p>
                    </div>
                    {f.code && <span data-error-code>{f.code}</span>}
                </header>
                <p data-error-message>{f.message}</p>
                {f.hint && (
                    <p data-error-hint>
                        <i class="vp:i-[solar--lightbulb-minimalistic-linear]" />
                        {f.hint}
                    </p>
                )}
                <pre data-error-sql>{f.sql}</pre>
                <div data-error-actions>
                    {f.kind == "reload" && (
                        <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" onclick={() => location.reload()}>
                            <i class="vp:i-[solar--restart-linear]" />
                            {$L.l3187}
                        </button>
                    )}
                    {f.kind != "reload" && f.editorLine && (
                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => actions?.revealFailure?.()}>
                            <i class="vp:i-[solar--arrow-to-down-left-linear]" />
                            {$L.l3151} {f.editorLine}
                        </button>
                    )}
                    {f.kind != "reload" && (
                        <button
                            type="button"
                            class="vp:btn vp:btn-soft vp:btn-primary vp:btn-sm"
                            onclick={() => actions?.fixFailure?.()}
                        >
                            <i class="vp:i-[solar--magic-stick-3-linear]" />
                            {$L.l3152}
                        </button>
                    )}
                    <button
                        type="button"
                        class="vp:btn vp:btn-ghost vp:btn-sm"
                        onclick={async () => {
                            await navigator.clipboard.writeText(f.raw).catch(() => undefined);
                            copied = true;
                            setTimeout(() => ((copied = false), m.redraw()), 1500);
                        }}
                    >
                        <i class={copied ? "vp:i-[solar--check-read-linear]" : "vp:i-[solar--copy-linear]"} />
                        {copied ? $L.l2495 : $L.l3153}
                    </button>
                    {f.details.length > 0 && (
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={() => (open = !open)}>
                            <i
                                class={
                                    open
                                        ? "vp:i-[solar--alt-arrow-down-linear]"
                                        : "vp:i-[solar--alt-arrow-right-linear]"
                                }
                            />
                            {$L.l2703}
                        </button>
                    )}
                </div>
                {open && (
                    <dl data-error-details>
                        {f.details.map(([k, v]) => (
                            <>
                                <dt>{k}</dt>
                                <dd>
                                    {/^https?:/.test(v) ? (
                                        <a href={v} target="_blank" rel="noopener">
                                            {v}
                                        </a>
                                    ) : (
                                        v
                                    )}
                                </dd>
                            </>
                        ))}
                    </dl>
                )}
            </section>
        ),
    };
};

/** the editor's height once the person drags the divider (kept for every tab) */
const EDITOR_KEY = "vp.explorer.editorHeight";
const LINE = 18;

export const SQLWorkspace: m.ClosureComponent<SQLWorkspace> = ({ attrs: first }) => {
    let editorBox: HTMLElement | null = null,
        contentWatch: { dispose: () => void } | undefined;
    /**
     * The editor's height: what the person dragged it to, else the query's lines (8 at least, about half the room at
     * most), so a short query leaves the space to its results (Snowflake and Databricks size it by hand only).
     */
    const fitEditor = () => {
        if (!editorBox) return;
        let kept = NaN;
        try {
            kept = Number(localStorage.getItem(EDITOR_KEY));
        } catch {
            /* no kept size */
        }
        const room = editorBox.parentElement?.getBoundingClientRect().height ?? 0;
        if (room < 200) return; // a tab not on screen: fitted when it is shown
        const lines = first.editor.model.getLineCount();
        const height =
            kept > 0 ? Math.min(kept, room - 120) : Math.min(Math.max(8, lines + 2) * LINE + 12, room * 0.55);
        editorBox.style.flex = "0 0 auto";
        editorBox.style.height = `${Math.round(height)}px`;
    };
    return {
        onremove: () => contentWatch?.dispose(),
        view: ({
            attrs: {
                editor,
                result,
                elements,
                actions,
                status,
                limits = {
                    current: $V.sizes.query.fallback,
                    list: $V.sizes.query.limits,
                },
                history = [],
                className = "",
            },
        }) => (
            <div class={`SQLWorkspace ${className}`.trim()}>
                {elements?.tabs}
                {/** Top Bar */}
                <fieldset data-sql-top disabled={status?.disabled}>
                    {elements?.profile}
                    <div class="vp:flex vp:flex-wrap vp:gap-4">
                        {/** AI BI */}
                        {elements?.controls}
                        {/** History & Export */}
                        <div class="vp:join vp:*:text-sm vp:*:btn-sm">
                            {/** History */}
                            {m(FloatingPopper, {
                                anchor: (
                                    <button class="vp:join-item vp:btn" onclick={() => {}}>
                                        <i class={$A.icons.ui.history} />
                                        <span data-tool-label>{$L.l258}</span>
                                    </button>
                                ),
                                items: [
                                    { id: "tooltip", mode: "tooltip", content: $L.l258 },
                                    {
                                        id: "dropdown",
                                        arrow: true,
                                        content: (close) =>
                                            !history.length ? (
                                                <div class="vp:p-4 vp:text-xs vp:text-base-content/74">{$L.l622}</div>
                                            ) : (
                                                <div data-query-history>
                                                    <table class="vp:table vp:table-sm">
                                                        <tbody>
                                                            {history.map((historyItem) => {
                                                                const { start, end, error, input, output } =
                                                                    historyItem;
                                                                return (
                                                                    <tr
                                                                        onclick={() => {
                                                                            actions?.setHistory?.(historyItem);
                                                                            close();
                                                                        }}
                                                                    >
                                                                        <td>
                                                                            <ul>
                                                                                <li>
                                                                                    <i
                                                                                        class={
                                                                                            error
                                                                                                ? `vp:text-error! ${$A.icons.ui.banCircle}`
                                                                                                : `${output?.rows.length ? "vp:text-success!" : "vp:text-warning!"} ${$A.icons.ui.checkCircle}`
                                                                                        }
                                                                                    />
                                                                                    {$U.date.humanized(start)}
                                                                                </li>
                                                                                <li>
                                                                                    <i
                                                                                        class={$A.icons.ui.clockCircle}
                                                                                    />
                                                                                    <span>
                                                                                        {$U.date.safe(end).getTime() -
                                                                                            $U.date
                                                                                                .safe(start)
                                                                                                .getTime()}{" "}
                                                                                        {$L.l608}
                                                                                    </span>
                                                                                </li>
                                                                                <li>
                                                                                    <i
                                                                                        class={
                                                                                            $A.icons.repository.table
                                                                                        }
                                                                                    />
                                                                                    <span>
                                                                                        {(historyItem.rows ?? output?.rows.length ?? 0).toLocaleString()}{" "}
                                                                                        {$L.l146}
                                                                                    </span>
                                                                                </li>
                                                                            </ul>
                                                                        </td>
                                                                        <td>
                                                                            <div>
                                                                                {$U.text.ellipsis(
                                                                                    input.replace(/\s+/g, " "),
                                                                                    120,
                                                                                )}
                                                                            </div>
                                                                        </td>
                                                                    </tr>
                                                                );
                                                            })}
                                                        </tbody>
                                                    </table>
                                                </div>
                                            ),
                                    },
                                ],
                            })}
                            {/** Export */}
                            {m(EntityExport, {
                                // labelled, not a bare download icon
                                anchor: (
                                    <button class="vp:join-item vp:btn">
                                        <i class={$A.icons.ui.download} />
                                        <span data-tool-label>{$L.l3166}</span>
                                    </button>
                                ),
                                title: "query",
                                input: editor.model.getValue().trim(),
                                output: result?.table,
                                print: () =>
                                    editor.placeholder
                                        .closest(".SQLWorkspace")
                                        ?.querySelector("[data-sql-result] table"),
                            })}
                        </div>
                        {/** Save, Format, Share */}
                        {actions?.saveQuery && (
                            <div class="vp:join" data-edit-tools>
                                <button
                                    type="button"
                                    class="vp:join-item vp:btn vp:btn-sm"
                                    title={$L.l3183}
                                    onclick={actions.saveQuery}
                                >
                                    <i class={$A.icons.ui.save} />
                                    <span data-tool-label>{$L.l2841}</span>
                                </button>
                                <button
                                    type="button"
                                    class="vp:join-item vp:btn vp:btn-sm"
                                    title={$L.l3184}
                                    onclick={actions.formatQuery}
                                >
                                    <i class="vp:i-[solar--text-field-linear]" />
                                    <span data-tool-label>{$L.l2686}</span>
                                </button>
                                <button
                                    type="button"
                                    class="vp:join-item vp:btn vp:btn-sm"
                                    title={$L.l3185}
                                    onclick={actions.shareQuery}
                                >
                                    <i class="vp:i-[solar--share-linear]" />
                                    <span data-tool-label>{$L.l1976}</span>
                                </button>
                            </div>
                        )}
                        {elements?.estimate}
                        {/** Limits, Run & FIx */}
                        <div class="vp:join">
                            {/** Limits */}
                            {m(FloatingPopper, {
                                options: { trigger: "hover", placement: "bottom-start" },
                                anchor: (
                                    <button
                                        class="vp:join-item vp:btn vp:text-smx vp:font-normal vp:btn-sm"
                                        title={$L.l3167}
                                    >
                                        <span class="vp:opacity-60" data-narrow-label>
                                            {$L.l3168}
                                        </span>
                                        {$U.number.humanized(limits.current ?? 0)}
                                        <i class={$A.icons.ui.chevronDown} />
                                    </button>
                                ),
                                content: (close) => (
                                    <ul class="vp:sh-menu vp:text-smx">
                                        <li data-menu-title>{$L.l340}</li>
                                        {limits.list?.map((size) => (
                                            <li>
                                                <button
                                                    class={limits.current == size ? "vp:bg-base-300" : undefined}
                                                    onclick={() => {
                                                        limits.current = size;
                                                        close();
                                                    }}
                                                >
                                                    {size}
                                                </button>
                                            </li>
                                        ))}
                                        <li data-menu-title>{$L.l341}</li>
                                        <li>
                                            <input
                                                class="vp:input vp:text-sm vp:input-sm"
                                                type="number"
                                                value={limits.current}
                                                min={limits.list?.[0]}
                                                max={limits.list?.at(-1)}
                                                oninput={(event: Event) =>
                                                    (limits.current = Number((event.target as HTMLInputElement).value))
                                                }
                                            />
                                        </li>
                                    </ul>
                                ),
                            })}
                            {/** Run (execute) */}
                            <button
                                class="vp:join-item vp:btn vp:text-sm vp:btn-primary vp:btn-sm vp:[&_i]:text-smd"
                                title={$L.l3129}
                                onclick={actions?.executeQuery}
                            >
                                <i class={status?.querying ? $A.icons.ui.spinnerRing : $A.icons.ui.play} />
                                {$L.l250}
                            </button>
                            {actions?.executeAll && (
                                <button
                                    class="vp:join-item vp:btn vp:btn-soft vp:text-sm vp:btn-primary vp:btn-sm"
                                    data-run-all
                                    title={$L.l3130}
                                    onclick={actions.executeAll}
                                >
                                    <i class="vp:i-[solar--playlist-minimalistic-2-linear]" />
                                    <span data-narrow-label>{$L.l3131}</span>
                                </button>
                            )}
                            {/** Fix Query */}
                            {elements?.fix}
                        </div>
                    </div>
                </fieldset>
                {/** Editor Placeholder */}
                <div
                    data-sql-editor
                    oncreate={({ dom }) => {
                        editor.placeholder = dom;
                        actions?.onPlaceholder?.();
                        editorBox = dom as HTMLElement;
                        fitEditor();
                        // the editor grows with the query (a one-liner leaves the room to the results)
                        contentWatch = editor.model.onDidChangeContent(() => fitEditor());
                    }}
                    onupdate={() => fitEditor()}
                    onremove={() => contentWatch?.dispose()}
                ></div>
                {m(ResizePanels, { orientation: "vertical", persist: EDITOR_KEY, onReset: () => fitEditor() })}
                {/** Query Result */}
                <div
                    data-sql-result
                    data-result-empty={status?.empty}
                    data-quering-empty={status?.querying && !result?.table?.rows.length}
                    data-quering-follow={status?.querying && !!result?.table?.rows.length}
                >
                    {/** keyed like the result beside it (Mithril: siblings are all keyed or none) */}
                    {!result?.runs?.length ? (
                        m.fragment({ key: "no-runs" }, [])
                    ) : (
                        <nav data-run-strip key="runs">
                            {result.runs.map((r, i) => (
                                <button
                                    type="button"
                                    data-run-state={r.state}
                                    data-active={i == result.active}
                                    disabled={r.state != "done" && r.state != "error"}
                                    oncreate={({ dom }) =>
                                        i == result.active &&
                                        dom.scrollIntoView({ block: "nearest", inline: "nearest" })
                                    }
                                    onupdate={({ dom }) =>
                                        i == result.active &&
                                        dom.scrollIntoView({ block: "nearest", inline: "nearest" })
                                    }
                                    title={r.error ? `${r.sql}\n\n${r.error}` : r.sql}
                                    onclick={() => actions?.showRun?.(i)}
                                >
                                    <i
                                        class={
                                            r.state == "running"
                                                ? $A.icons.ui.spinnerRing
                                                : r.state == "done"
                                                  ? "vp:i-[solar--check-circle-bold]"
                                                  : r.state == "error"
                                                    ? "vp:i-[solar--danger-circle-bold]"
                                                    : "vp:i-[solar--record-circle-linear]"
                                        }
                                    />
                                    <b>{i + 1}</b>
                                    <span>
                                        {/* the SQL, not the comments above it */}
                                        {r.sql
                                            .replace(/--[^\n]*/g, "")
                                            .replace(/\/\*[\s\S]*?\*\//g, "")
                                            .replace(/\s+/g, " ")
                                            .trim()
                                            .slice(0, 48)}
                                    </span>
                                    <small>
                                        {r.state == "done"
                                            ? `${(r.rows ?? 0).toLocaleString()} ${$L.l2719} · ${((r.ms ?? 0) / 1000).toFixed(1)}s`
                                            : r.state == "error"
                                              ? $L.l3132
                                              : r.state == "skipped"
                                                ? $L.l3133
                                                : r.state == "running"
                                                  ? $L.l3134
                                                  : $L.l3135}
                                    </small>
                                </button>
                            ))}
                        </nav>
                    )}
                    {result?.failure && !result.grid
                        ? m(SqlErrorPanel, { key: "sql-error", failure: result.failure, actions })
                        : result?.grid
                          ? m(ResultView, { key: result.key, ...result.grid })
                          : m(
                                ExpanderPanel,
                                { key: result?.key },
                                <div onbeforeupdate={() => false}>
                                    <table
                                        data-scroll-content
                                        class="vp:table-pin-cols vp:table-pin-rows vp:table vp:table-sm"
                                        onbeforeupdate={() => false}
                                    >
                                        <thead>
                                            <tr>
                                                <th class="vp:z-1">
                                                    <i class={$A.icons.ui.number} />
                                                </th>
                                                {result?.table?.columns.map(({ name, type }) => (
                                                    <td>
                                                        {m(FloatingPopper, {
                                                            options: { mode: "tooltip" },
                                                            anchor: (
                                                                <span>
                                                                    <i class={$A.safe.icon("columns", type)} />
                                                                    <small>{name}</small>
                                                                </span>
                                                            ),
                                                            content: type,
                                                        })}
                                                    </td>
                                                ))}
                                            </tr>
                                        </thead>
                                        <tbody>
                                            {result?.table?.rows.map((row, index) => (
                                                <tr>
                                                    <th>{index + 1}</th>
                                                    {row.map((cell) => (
                                                        <td>{typeof cell == "object" ? JSON.stringify(cell) : cell}</td>
                                                    ))}
                                                </tr>
                                            ))}
                                        </tbody>
                                    </table>
                                    {m(ScrollThumb, { top: 40, bottom: 7 })}
                                    {m(ScrollThumb, { orientation: "horizontal", left: 4, right: 7 })}
                                </div>,
                            )}
                </div>
            </div>
        ),
    };
};
