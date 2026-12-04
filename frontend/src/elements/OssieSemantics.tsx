import m from "mithril";
import * as monaco from "monaco-editor";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { ossieFileName, ossiePathLine, sortIssues, type OssieIssue } from "@core/ossie";

/** GET …/semantics/ossie */
type OssieDoc = {
    yaml: string;
    version: "live" | "draft";
    specVersion?: string;
    hasDraft?: boolean;
    drafts?: Array<{
        scope: string;
        updatedBy?: number;
        updatedByName?: string;
        updatedAt: string;
        liveChangedSinceDraft?: boolean;
    }>;
    certifiedAt?: string | null;
    certifiedBy?: string | null;
    tablesWithoutSemantics?: Array<string>;
    issues?: Array<OssieIssue>;
};
type Validation = { valid: boolean; errors: number; warnings: number; issues: Array<OssieIssue> };
type Proposal = Validation & { yaml: string; summary: string };

interface OssieSemantics {
    /** "/products/:id/semantics/ossie" or "/repository/:id/semantics/ossie" */
    base: string;
    id: string | number;
    /** for the downloaded file's name */
    name?: string;
    canEdit: boolean;
    canCertify: boolean;
    /** the live semantics changed (certified): refresh the table view */
    onCertified?: () => void;
    /** the existing read-only table view (measures, dimensions, relationships) */
    table: () => m.Children;
}

/** what PulseIQ is asked for by each starter (the label is localized; the request is for the model) */
const STARTERS: Array<[string, () => string, string]> = [
    [
        "vp:i-[solar--document-text-linear]",
        () => $L.l5753,
        "Write a clear one-sentence business description for every field and metric that has none or only repeats its name, using the column profiles and meanings. Keep descriptions that are already specific.",
    ],
    [
        "vp:i-[solar--chart-2-linear]",
        () => $L.l5754,
        "Add an on-time rate metric: the share of rows that are on time (for flights, arrival delay of 15 minutes or less, ignoring cancelled or diverted rows when such columns exist). Use the real column names; pick the dataset that has the delay column. Give it a description and synonyms.",
    ],
    [
        "vp:i-[solar--chat-round-line-linear]",
        () => $L.l5755,
        "Add ai_context synonyms that business users would actually say for the important fields and metrics (2-4 each, no duplicates of the name). Keep existing synonyms.",
    ],
    [
        "vp:i-[solar--link-round-angle-linear]",
        () => $L.l5756,
        "Check every relationship: from/to datasets exist, from_columns/to_columns are declared fields of those datasets with matching meaning and count, and the cardinality is right (a foreign key to a primary key is ManyToOne). Fix what is wrong and add clearly missing relationships between these datasets. Say what you changed.",
    ],
    [
        "vp:i-[solar--calendar-linear]",
        () => $L.l5757,
        "Set dimension.is_time: true on every field that holds a date, timestamp, month or year (and false on the others that have a dimension block), and set datatype to Date, DateTime or DateTimeTz where it is missing.",
    ],
];

const themeName = () => (document.documentElement.dataset.theme == "dark" ? "vp-dark" : "vp-light");

const EDITOR_OPTIONS: monaco.editor.IStandaloneEditorConstructionOptions = {
    automaticLayout: true,
    minimap: { enabled: false },
    fontSize: 13,
    tabSize: 2,
    insertSpaces: true,
    wordWrap: "on",
    stickyScroll: { enabled: false },
    scrollBeyondLastLine: false,
    renderLineHighlight: "line",
    scrollbar: {
        verticalScrollbarSize: 8,
        horizontalScrollbarSize: 8,
        useShadows: false,
        alwaysConsumeMouseWheel: false,
    },
};

/**
 * The semantics tab's View · YAML switch: the familiar table view stays the default; YAML shows the Apache Ossie
 * document, and Edit opens the draft for editing with live validation, PulseIQ as co-author (reviewed as a diff),
 * save/discard draft and certify.
 */
export const OssieSemantics: m.ClosureComponent<OssieSemantics> = ({ attrs: first }) => {
    let attrs = first;
    const state = {
        mode: "view" as "view" | "yaml",
        doc: null as OssieDoc | null,
        loading: false,
        editing: false,
        baseline: "",
        dirty: false,
        validation: null as Validation | null,
        validating: false,
        busy: "" as "" | "save" | "discard" | "certify",
        panel: false,
        pulse: "",
        pulsing: false,
        aiLog: [] as Array<{ ask: string; done: boolean; summary?: string }>,
        proposal: null as Proposal | null,
    };
    let editor: monaco.editor.IStandaloneCodeEditor | null = null,
        model: monaco.editor.ITextModel | null = null,
        diff: monaco.editor.IStandaloneDiffEditor | null = null,
        diffModels: { original: monaco.editor.ITextModel; modified: monaco.editor.ITextModel } | null = null,
        settingValue = false,
        validateTimer: ReturnType<typeof setTimeout> | undefined,
        validateSeq = 0,
        fileInput: HTMLInputElement | null = null;

    const url = (suffix = "") => attrs.base + suffix;
    const request = <T,>(method: string, suffix: string, body?: object | null, params: Record<string, unknown> = {}) =>
        $U.http.query<T>({
            method: method as any,
            url: url(suffix),
            params: { id: attrs.id, ...params },
            body: body ?? undefined,
            background: true,
        });
    const reasonOf = (e: any) => e?.response?.message ?? e?.response?.error ?? $L.l104;
    const fail = (e: any) => $U.toast.open({ type: "error", message: reasonOf(e) });

    const getModel = () => (model ??= monaco.editor.createModel("", "yaml"));
    /** replaces the editor text without counting it as the person's edit */
    const setText = (text: string) => {
        settingValue = true;
        getModel().setValue(text ?? "");
        settingValue = false;
        state.baseline = text ?? "";
        state.dirty = false;
    };
    /** replaces the editor text as an undoable edit (upload, paste, accepted proposal) */
    const pushText = (text: string) => {
        $U.editor.pushModelValue(getModel(), text);
        editor?.focus();
    };

    const load = async (version: "live" | "draft") => {
        state.loading = true;
        m.redraw();
        try {
            state.doc = await request<OssieDoc>("GET", "", null, { version });
            setText(state.doc.yaml);
            if (!state.editing) state.validation = null;
        } catch (e) {
            fail(e);
        } finally {
            state.loading = false;
            m.redraw();
        }
    };

    // ---------- validation ----------
    const lineOf = (issue: OssieIssue) => ossiePathLine(getModel().getValue(), issue.path);
    const applyMarkers = () => {
        const mdl = getModel();
        const markers = (state.editing ? (state.validation?.issues ?? []) : []).map((issue) => {
            const line = Math.min(lineOf(issue), mdl.getLineCount());
            return {
                severity: issue.severity == "error" ? monaco.MarkerSeverity.Error : monaco.MarkerSeverity.Warning,
                message: issue.message,
                source: issue.path,
                startLineNumber: line,
                startColumn: mdl.getLineFirstNonWhitespaceColumn(line) || 1,
                endLineNumber: line,
                endColumn: mdl.getLineMaxColumn(line),
            };
        });
        monaco.editor.setModelMarkers(mdl, "ossie", markers);
    };
    const validate = async () => {
        const seq = ++validateSeq;
        state.validating = true;
        m.redraw();
        try {
            const result = await request<Validation>("POST", "/validate", { yaml: getModel().getValue() });
            if (seq != validateSeq) return;
            state.validation = result;
            applyMarkers();
        } catch {
            /* the next edit checks again */
        } finally {
            if (seq == validateSeq) state.validating = false;
            m.redraw();
        }
    };
    const scheduleValidate = () => {
        clearTimeout(validateTimer);
        validateTimer = setTimeout(validate, 600);
    };
    getModel().onDidChangeContent(() => {
        if (settingValue) return;
        state.dirty = getModel().getValue() != state.baseline;
        if (state.editing) scheduleValidate();
        m.redraw();
    });

    // ---------- modes ----------
    const showYaml = async () => {
        state.mode = "yaml";
        if (!state.doc && !state.loading) await load("live");
    };
    const startEdit = async () => {
        state.mode = "yaml";
        if (!state.doc) await load("live");
        if (!state.doc) return;
        state.editing = true;
        editor?.updateOptions({ readOnly: false });
        await load(state.doc.hasDraft ? "draft" : "live");
        validate();
        editor?.focus();
    };
    const stopEdit = async () => {
        if (state.dirty && !confirm($L.l5747)) return;
        state.editing = false;
        state.panel = false;
        closeProposal();
        state.validation = null;
        editor?.updateOptions({ readOnly: true });
        await load("live");
        applyMarkers();
    };

    // ---------- draft / certify ----------
    const saveDraft = async (): Promise<boolean> => {
        state.busy = "save";
        m.redraw();
        try {
            const text = getModel().getValue();
            state.doc = await request<OssieDoc>("PUT", "/draft", { yaml: text });
            state.baseline = text;
            state.dirty = getModel().getValue() != text;
            $U.toast.open({ type: "success", message: $L.l5741 });
            return true;
        } catch (e: any) {
            const details = e?.response?.details as Validation | undefined;
            if (details?.issues) {
                state.validation = details;
                applyMarkers();
            }
            fail(e);
            return false;
        } finally {
            state.busy = "";
            m.redraw();
        }
    };
    const discardDraft = async () => {
        if (!confirm($L.l5746)) return;
        state.busy = "discard";
        m.redraw();
        try {
            state.doc = await request<OssieDoc>("DELETE", "/draft");
            setText(state.doc.yaml);
            validate();
            $U.toast.open({ type: "success", message: $L.l5742 });
        } catch (e) {
            fail(e);
        } finally {
            state.busy = "";
            m.redraw();
        }
    };
    const certify = async () => {
        if (state.validation && state.validation.errors > 0) {
            $U.toast.open({ type: "error", message: $L.l5767 });
            return;
        }
        if (!confirm($L.l5744)) return;
        if ((state.dirty || !state.doc?.hasDraft) && !(await saveDraft())) return;
        state.busy = "certify";
        m.redraw();
        const run = (force: boolean) => request<OssieDoc>("POST", "/certify", null, { force });
        try {
            let doc: OssieDoc;
            try {
                doc = await run(false);
            } catch (e: any) {
                // the live semantics changed since the draft was saved: say so and offer to certify anyway
                if (e?.code == 409 && e?.response?.details?.tables && confirm(`${reasonOf(e)}\n\n${$L.l5745}`))
                    doc = await run(true);
                else throw e;
            }
            state.doc = doc;
            state.editing = false;
            state.panel = false;
            closeProposal();
            state.validation = null;
            editor?.updateOptions({ readOnly: true });
            setText(doc.yaml);
            applyMarkers();
            $U.toast.open({ type: "success", message: $L.l5743 });
            attrs.onCertified?.();
        } catch (e) {
            fail(e);
        } finally {
            state.busy = "";
            m.redraw();
        }
    };

    // ---------- files ----------
    const download = async () => {
        if (!state.doc) await load("live");
        const text = getModel().getValue();
        if (!text) return;
        const link = document.createElement("a");
        link.href = URL.createObjectURL(new Blob([text], { type: "application/yaml;charset=utf-8" }));
        link.download = ossieFileName(attrs.name);
        document.body.appendChild(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(link.href), 1000);
    };
    const upload = (file?: File | null) => {
        if (!file) return;
        file.text().then((text) => {
            pushText(text);
            m.redraw();
        });
    };
    const paste = async () => {
        try {
            const text = await navigator.clipboard.readText();
            if (text.trim()) pushText(text);
        } catch (e) {
            fail(e);
        }
    };

    // ---------- PulseIQ ----------
    const closeProposal = () => {
        state.proposal = null;
        diff?.dispose();
        diff = null;
        diffModels?.original.dispose();
        diffModels?.modified.dispose();
        diffModels = null;
    };
    const askPulse = async (ask?: string) => {
        const prompt = (ask ?? state.pulse).trim();
        if (!prompt || state.pulsing) return;
        if (!state.editing) await startEdit();
        if (!state.editing) return;
        const sel = editor?.getSelection();
        const selection = sel && !sel.isEmpty() ? getModel().getValueInRange(sel) : "";
        state.pulsing = true;
        state.aiLog.unshift({ ask: ask ? (STARTERS.find((s) => s[2] == ask)?.[1]() ?? prompt) : prompt, done: false });
        m.redraw();
        try {
            const r = await request<Proposal>("POST", "/assist", { yaml: getModel().getValue(), prompt, selection });
            // a new proposal gets a new diff editor (the old one is removed first)
            closeProposal();
            m.redraw.sync();
            state.proposal = r;
            state.aiLog[0]!.done = true;
            state.aiLog[0]!.summary = r.summary;
            if (!ask) state.pulse = "";
        } catch (e) {
            state.aiLog.shift();
            fail(e);
        } finally {
            state.pulsing = false;
            m.redraw();
        }
    };
    const accept = () => {
        const text = diffModels?.modified.getValue() ?? state.proposal?.yaml;
        closeProposal();
        if (text != null) pushText(text);
    };

    // ---------- view parts ----------
    const date = (s?: string | null) => (s ? new Date(s).toLocaleDateString() : "");
    const statusLine = () => {
        const doc = state.doc;
        if (!doc) return null;
        const drafts = doc.drafts ?? [];
        const latest = [...drafts].sort((a, b) => (a.updatedAt < b.updatedAt ? 1 : -1))[0];
        const stale = drafts.some((d) => d.liveChangedSinceDraft);
        return (
            <div
                class="vp:flex vp:flex-wrap vp:items-center vp:gap-x-4 vp:gap-y-1 vp:text-xs vp:text-base-content/70"
                data-ossie-status
            >
                <span class="vp:flex vp:items-center vp:gap-1.5">
                    <i
                        class={
                            doc.certifiedAt
                                ? "vp:i-[solar--verified-check-bold] vp:text-success"
                                : "vp:i-[solar--shield-minimalistic-linear]"
                        }
                    />
                    {doc.certifiedAt
                        ? $L.l5736.replace("%by%", doc.certifiedBy || $L.l5766).replace("%date%", date(doc.certifiedAt))
                        : $L.l5737}
                </span>
                {latest && (
                    <span class="vp:flex vp:items-center vp:gap-1.5">
                        <i class="vp:i-[solar--pen-new-square-linear] vp:text-warning" />
                        {$L.l5738
                            .replace("%by%", latest.updatedByName || $L.l5766)
                            .replace("%date%", new Date(latest.updatedAt).toLocaleString())}
                    </span>
                )}
                {state.editing && (
                    <span class="vp:badge vp:badge-soft vp:badge-sm vp:badge-primary">
                        {doc.hasDraft ? $L.l5764 : $L.l5765}
                    </span>
                )}
                {state.editing && state.dirty && (
                    <span class="vp:badge vp:badge-soft vp:badge-sm vp:badge-warning">{$L.l5740}</span>
                )}
                {doc.specVersion && <span class="vp:opacity-60">{$L.l5768.replace("%v%", doc.specVersion)}</span>}
                {stale && (
                    <span class="vp:flex vp:basis-full vp:items-center vp:gap-1.5 vp:text-warning">
                        <i class="vp:i-[solar--danger-triangle-linear]" />
                        {$L.l5739}
                    </span>
                )}
                {!!doc.tablesWithoutSemantics?.length && (
                    <span class="vp:basis-full vp:opacity-80">
                        {$L.l5769.replace("%t%", doc.tablesWithoutSemantics.join(", "))}
                    </span>
                )}
            </div>
        );
    };
    const issuesList = () => {
        if (!state.editing) return null;
        const v = state.validation;
        const issues = v ? sortIssues(v.issues, lineOf) : [];
        return (
            <div class="vp:mt-2 vp:text-xs" data-ossie-issues>
                <p class="vp:flex vp:items-center vp:gap-2 vp:py-1 vp:font-medium">
                    {state.validating ? (
                        <>
                            <i class="vp:i-[svg-spinners--ring-resize]" />
                            {$L.l5750}
                        </>
                    ) : v && !v.issues.length ? (
                        <>
                            <i class="vp:i-[solar--check-circle-linear] vp:text-success" />
                            {$L.l5748}
                        </>
                    ) : v ? (
                        <>
                            <i
                                class={
                                    v.errors
                                        ? "vp:i-[solar--close-circle-linear] vp:text-error"
                                        : "vp:i-[solar--danger-triangle-linear] vp:text-warning"
                                }
                            />
                            {$L.l5749.replace("%e%", String(v.errors)).replace("%w%", String(v.warnings))}
                        </>
                    ) : null}
                </p>
                {issues.length > 0 && (
                    <ul class="vp:max-h-40 vp:overflow-auto vp:rounded-lg vp:border vp:border-base-content/7">
                        {issues.map((issue) => (
                            <li
                                class="vp:flex vp:cursor-pointer vp:items-start vp:gap-2 vp:px-3 vp:py-1.5 vp:hover:bg-base-200"
                                onclick={() => {
                                    editor?.revealLineInCenter(issue.line);
                                    editor?.setPosition({ lineNumber: issue.line, column: 1 });
                                    editor?.focus();
                                }}
                            >
                                <i
                                    class={`vp:mt-0.5 vp:shrink-0 ${issue.severity == "error" ? "vp:i-[solar--close-circle-linear] vp:text-error" : "vp:i-[solar--danger-triangle-linear] vp:text-warning"}`}
                                />
                                <span class="vp:shrink-0 vp:font-mono vp:opacity-60">{issue.line}</span>
                                <span class="vp:grow">{issue.message}</span>
                                <span class="vp:max-w-[40%] vp:truncate vp:font-mono vp:opacity-50">{issue.path}</span>
                            </li>
                        ))}
                    </ul>
                )}
            </div>
        );
    };
    const proposalView = () => {
        const p = state.proposal;
        if (!p) return null;
        return (
            <div class="vp:flex vp:min-h-0 vp:grow vp:flex-col vp:gap-2" data-ossie-proposal>
                <div class="vp:flex vp:flex-wrap vp:items-center vp:gap-2">
                    <b class="vp:flex vp:items-center vp:gap-1.5 vp:text-sm">
                        <i class="vp:i-[octicon--sparkle-fill-24] vp:text-primary" />
                        {$L.l5760}
                    </b>
                    <span class="vp:grow vp:text-xs vp:text-base-content/75">{p.summary}</span>
                    <button type="button" class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm" onclick={accept}>
                        <i class="vp:i-[solar--check-circle-linear]" />
                        {$L.l5761}
                    </button>
                    <button type="button" class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm" onclick={closeProposal}>
                        <i class="vp:i-[solar--close-circle-linear]" />
                        {$L.l5762}
                    </button>
                </div>
                {p.errors > 0 && <p class="vp:text-xs vp:text-warning">{$L.l5763.replace("%n%", String(p.errors))}</p>}
                <div
                    class="vp:min-h-[420px] vp:grow vp:overflow-hidden vp:rounded-xl vp:border vp:border-base-content/7"
                    oncreate={({ dom }) => {
                        diffModels = {
                            original: monaco.editor.createModel(getModel().getValue(), "yaml"),
                            modified: monaco.editor.createModel(p.yaml, "yaml"),
                        };
                        diff = monaco.editor.createDiffEditor(
                            dom as HTMLElement,
                            {
                                ...EDITOR_OPTIONS,
                                theme: themeName(),
                                originalEditable: false,
                                readOnly: false,
                                renderSideBySide: true,
                                ignoreTrimWhitespace: false,
                            } as monaco.editor.IStandaloneDiffEditorConstructionOptions,
                        );
                        diff.setModel(diffModels);
                        // open the diff at PulseIQ's first change, not at the top of a long model
                        let shown = false;
                        diff.onDidUpdateDiff(() => {
                            const first = diff?.getLineChanges()?.[0];
                            if (shown || !first) return;
                            shown = true;
                            diff!.getModifiedEditor().revealLineInCenter(Math.max(1, first.modifiedStartLineNumber));
                        });
                    }}
                />
            </div>
        );
    };
    const aiPanel = () => {
        if (!state.panel) return null;
        return (
            <aside
                data-wiki-panel
                data-wiki-ai
                class="vp:w-80 vp:shrink-0 vp:rounded-xl vp:border vp:border-base-content/7"
            >
                <header>
                    <b class="vp:flex vp:items-center vp:gap-1.5 vp:text-sm">
                        <i class="vp:i-[octicon--sparkle-fill-24] vp:text-primary" /> {$L.l5751}
                    </b>
                    <button type="button" onclick={() => (state.panel = false)}>
                        <i class="vp:i-[solar--close-circle-linear]" />
                    </button>
                </header>
                <p data-muted class="vp:px-4 vp:text-xs vp:text-base-content/70">
                    {$L.l5752}
                </p>
                <div data-template-list>
                    {STARTERS.map(([icon, label, ask]) => (
                        <button type="button" disabled={state.pulsing} onclick={() => askPulse(ask)}>
                            <i class={icon} />
                            {label()}
                        </button>
                    ))}
                </div>
                <div class="vp:px-3">
                    <textarea
                        class="vp:textarea vp:w-full vp:textarea-sm"
                        rows={3}
                        placeholder={$L.l5758}
                        value={state.pulse}
                        oninput={(e: Event) => (state.pulse = (e.target as HTMLTextAreaElement).value)}
                        onkeydown={(e: KeyboardEvent) => {
                            if (e.key == "Enter" && !e.shiftKey) {
                                e.preventDefault();
                                askPulse();
                            }
                        }}
                    />
                    <button
                        type="button"
                        class="vp:btn vp:mt-2 vp:rounded-full vp:btn-primary vp:btn-sm"
                        disabled={state.pulsing || !state.pulse.trim()}
                        onclick={() => askPulse()}
                    >
                        <i
                            class={
                                state.pulsing ? "vp:i-[svg-spinners--ring-resize]" : "vp:i-[octicon--sparkle-fill-24]"
                            }
                        />
                        {$L.l5759}
                    </button>
                </div>
                {state.aiLog.length > 0 && (
                    <ol data-wiki-ai-log class="vp:pb-3 vp:text-sm">
                        {state.aiLog.slice(0, 6).map((x) => (
                            <li class="vp:items-start!">
                                <i
                                    class={`vp:mt-0.5 vp:shrink-0 ${x.done ? "vp:i-[solar--check-circle-linear] vp:text-success" : "vp:i-[svg-spinners--ring-resize]"}`}
                                />
                                <span class="vp:grid">
                                    {x.ask.length > 70 ? x.ask.slice(0, 70) + "…" : x.ask}
                                    {x.summary && <small>{x.summary}</small>}
                                </span>
                            </li>
                        ))}
                    </ol>
                )}
            </aside>
        );
    };

    const toolbar = () => {
        const busy = !!state.busy;
        return (
            <div class="vp:flex vp:flex-wrap vp:items-center vp:gap-2" data-ossie-toolbar>
                <div class="vp:join">
                    <button
                        type="button"
                        class={`vp:join-item vp:btn vp:btn-sm ${state.mode == "view" ? "vp:btn-primary" : "vp:btn-soft"}`}
                        disabled={state.editing}
                        onclick={() => (state.mode = "view")}
                    >
                        <i class="vp:i-[solar--widget-4-linear]" />
                        {$L.l5725}
                    </button>
                    <button
                        type="button"
                        class={`vp:join-item vp:btn vp:btn-sm ${state.mode == "yaml" ? "vp:btn-primary" : "vp:btn-soft"}`}
                        onclick={showYaml}
                    >
                        <i class="vp:i-[solar--code-file-linear]" />
                        {$L.l5726}
                    </button>
                </div>
                {state.loading && <i class="vp:i-[svg-spinners--ring-resize] vp:opacity-60" />}
                <span class="vp:grow" />
                {state.editing && (
                    <>
                        <button
                            type="button"
                            class="vp:btn vp:btn-ghost vp:btn-sm"
                            title={$L.l5729}
                            onclick={() => fileInput?.click()}
                        >
                            <i class="vp:i-[solar--upload-linear]" />
                            <span class={state.editing ? "vp:hidden" : ""}>{$L.l5729}</span>
                        </button>
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" title={$L.l5730} onclick={paste}>
                            <i class="vp:i-[solar--clipboard-text-linear]" />
                            <span class={state.editing ? "vp:hidden" : ""}>{$L.l5730}</span>
                        </button>
                        <input
                            type="file"
                            accept=".yaml,.yml,.json,application/yaml,text/yaml"
                            class="vp:hidden"
                            oncreate={({ dom }) => (fileInput = dom as HTMLInputElement)}
                            onchange={(e: Event) => {
                                const input = e.target as HTMLInputElement;
                                upload(input.files?.[0]);
                                input.value = "";
                            }}
                        />
                    </>
                )}
                <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" title={$L.l5728} onclick={download}>
                    <i class="vp:i-[solar--download-minimalistic-linear]" />
                    <span class={state.editing ? "vp:hidden" : ""}>{$L.l5728}</span>
                </button>
                {attrs.canEdit && (
                    <button
                        type="button"
                        class={`vp:btn vp:rounded-full vp:btn-sm ${state.panel ? "vp:btn-primary" : "vp:btn-soft vp:btn-primary"}`}
                        onclick={() => {
                            state.panel = !state.panel;
                            if (state.panel && state.mode != "yaml") showYaml();
                        }}
                    >
                        <i class="vp:i-[octicon--sparkle-fill-24]" />
                        {$L.l5735}
                    </button>
                )}
                {attrs.canEdit && !state.editing && (
                    <button
                        type="button"
                        class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                        onclick={startEdit}
                        disabled={state.loading}
                    >
                        <i class="vp:i-[solar--pen-linear]" />
                        {$L.l5727}
                    </button>
                )}
                {state.editing && (
                    <>
                        {state.doc?.hasDraft && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:text-error vp:btn-sm"
                                title={$L.l5732}
                                disabled={busy}
                                onclick={discardDraft}
                            >
                                <i
                                    class={
                                        state.busy == "discard"
                                            ? "vp:i-[svg-spinners--ring-resize]"
                                            : "vp:i-[solar--trash-bin-minimalistic-linear]"
                                    }
                                />
                            </button>
                        )}
                        <button
                            type="button"
                            class="vp:btn vp:rounded-full vp:btn-soft vp:btn-primary vp:btn-sm"
                            disabled={busy || (!state.dirty && !!state.doc?.hasDraft)}
                            onclick={() => saveDraft()}
                        >
                            <i
                                class={
                                    state.busy == "save"
                                        ? "vp:i-[svg-spinners--ring-resize]"
                                        : "vp:i-[solar--diskette-linear]"
                                }
                            />
                            {$L.l5731}
                        </button>
                        {attrs.canCertify && (
                            <button
                                type="button"
                                class="vp:btn vp:rounded-full vp:btn-sm vp:btn-success"
                                disabled={busy || !!state.validation?.errors}
                                onclick={certify}
                            >
                                <i
                                    class={
                                        state.busy == "certify"
                                            ? "vp:i-[svg-spinners--ring-resize]"
                                            : "vp:i-[solar--verified-check-linear]"
                                    }
                                />
                                {$L.l5733}
                            </button>
                        )}
                        <button
                            type="button"
                            class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm"
                            disabled={busy}
                            onclick={stopEdit}
                        >
                            {$L.l5734}
                        </button>
                    </>
                )}
            </div>
        );
    };

    return {
        onbeforeupdate: ({ attrs: next }) => {
            attrs = next;
        },
        onremove: () => {
            clearTimeout(validateTimer);
            closeProposal();
            editor?.dispose();
            model?.dispose();
            editor = null;
            model = null;
        },
        view: () => (
            <div class="vp:flex vp:w-full vp:min-w-0 vp:flex-col" data-ossie-root>
                <div class="vp:grid vp:gap-2 vp:px-5 vp:pt-4 vp:pb-1">
                    {toolbar()}
                    {state.mode == "yaml" && statusLine()}
                </div>
                {state.mode == "view" ? (
                    attrs.table()
                ) : (
                    <div class="vp:flex vp:min-w-0 vp:gap-3 vp:px-5 vp:pb-7" data-ossie-yaml>
                        <div class="vp:flex vp:min-w-0 vp:grow vp:flex-col">
                            {proposalView()}
                            <div
                                class={`vp:h-[calc(100vh-280px)] vp:min-h-[420px] vp:w-full vp:min-w-0 vp:overflow-hidden vp:rounded-xl vp:border vp:border-base-content/7 vp:pt-2 ${state.proposal ? "vp:hidden" : ""}`.trim()}
                                data-ossie-editor
                                oncreate={({ dom }) => {
                                    editor = monaco.editor.create(dom as HTMLElement, {
                                        ...EDITOR_OPTIONS,
                                        model: getModel(),
                                        theme: themeName(),
                                        readOnly: !state.editing,
                                    });
                                    applyMarkers();
                                }}
                                onremove={() => {
                                    editor?.dispose();
                                    editor = null;
                                }}
                            />
                            {!state.proposal && issuesList()}
                        </div>
                        {aiPanel()}
                    </div>
                )}
            </div>
        ),
    };
};
