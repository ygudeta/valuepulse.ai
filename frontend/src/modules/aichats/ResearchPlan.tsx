import m from "mithril";

import { $U } from "@core/utilities";
import { $V } from "@core/values";

/**
 * Deep research: the plan is shown first (nothing has run). Each step names its source (a data product, "My documents and
 * meetings" or "The web"); the person edits the wording, changes the source, removes a step or adds one (at most 8),
 * then presses Run. After Run the same card shows each step's progress. The server checks every source against what the
 * person may use; a refused plan says so here and nothing runs.
 */

type Plan = VPTypeAIChats.ResearchPlan;
type Step = VPTypeAIChats.ResearchStep;
type Source = VPTypeAIChats.ResearchSource;

const STATUS: Record<string, string> = { waiting: "Waiting", running: "Running", done: "Done", failed: "Failed", skipped: "Skipped" };

const unwrap = (r: any) => (r?.data ?? r) as any;

const sameSource = (a: Source, b: Source) => a.kind == b.kind && (a.productId ?? 0) == (b.productId ?? 0);

export const ChunkResearchPlan: m.ClosureComponent<{
    chunk: VPTypeAIChats.ChunkResearchPlan;
    action?: VPTypeAIChats.ResponseAction;
}> = ({ attrs }) => {
    const plan: Plan = JSON.parse(JSON.stringify(attrs.chunk.data)),
        saved = attrs.chunk.mode == "saved";
    let sources: Array<Source> = [],
        menu = -1,
        busy = false,
        error = "",
        // the plan on screen can still be edited and run only while the server still holds it as "planned"
        locked = plan.phase != "planned",
        timer = 0,
        savedUrl: string | null | undefined = plan.savedUrl,
        saving = false;

    const max = plan.max || 8,
        full = () => plan.steps.length >= max,
        redraw = () => m.redraw(),
        loadSources = () =>
            sources.length
                ? Promise.resolve()
                : $U.http
                      .query({ url: $V.api.endpoints.pulseiq.researchSources, background: true } as any)
                      .then((r: any) => (sources = unwrap(r) ?? []))
                      .catch(() => (sources = []))
                      .finally(redraw),
        read = () =>
            $U.http
                .query({ url: $V.api.endpoints.pulseiq.researchPlan, params: { id: plan.id }, background: true } as any)
                .then((r: any) => {
                    const fresh = unwrap(r) as Plan;
                    if (!fresh) return;
                    plan.phase = fresh.phase;
                    plan.savedUrl = fresh.savedUrl;
                    // progress per step; the edited wording stays what the person typed
                    fresh.steps.forEach((s, i) => {
                        if (plan.steps[i]) {
                            plan.steps[i].status = s.status;
                            plan.steps[i].note = s.note;
                            plan.steps[i].query = s.query;
                        }
                    });
                    if (fresh.phase != "planned") locked = true;
                    if (fresh.phase == "running" || fresh.phase == "approved") timer = window.setTimeout(read, 1500);
                })
                .catch((e: any) => {
                    // the server forgot this plan (restarted, or too old): it can only be read now, and the card says so
                    if (e?.response?.status == 404 || e?.status == 404) {
                        locked = true;
                        error = e?.response?.message ?? "This research plan has expired. Ask the question again to start a new plan.";
                    }
                })
                .finally(redraw),
        edit = (i: number, patch: Partial<Step>) => Object.assign(plan.steps[i], patch),
        setSource = (i: number, s: Source) => {
            plan.steps[i].source = { kind: s.kind, productId: s.productId ?? null, name: s.name };
            plan.steps[i].purpose = s.kind == "files" ? "documents" : s.kind == "web" ? "web" : plan.steps[i].purpose == "documents" || plan.steps[i].purpose == "web" ? "breakdown" : plan.steps[i].purpose;
            menu = -1;
        },
        remove = (i: number) => {
            plan.steps.splice(i, 1);
            menu = -1;
            error = "";
        },
        add = () => {
            if (full()) return;
            const data = plan.steps.find((s) => s.source.kind == "product") ?? plan.steps[0];
            plan.steps.push({
                title: "New step",
                purpose: "breakdown",
                question: "",
                source: data ? { ...data.source } : { kind: "files", name: "My documents and meetings" },
                status: "waiting",
            });
            error = "";
            setTimeout(() => (document.querySelector("[data-research-plan] [data-step-last]") as HTMLElement | null)?.focus(), 0);
        },
        run = () => {
            if (busy || locked) return;
            if (plan.steps.some((s) => !s.question.trim())) {
                error = "Every step needs a question before it can run.";
                return;
            }
            busy = true;
            error = "";
            $U.http
                .query({
                    method: "POST",
                    url: $V.api.endpoints.pulseiq.researchApprove,
                    params: { id: plan.id },
                    background: true,
                    body: { steps: plan.steps.map((s) => ({ title: s.title, purpose: s.purpose, question: s.question, source: s.source })) },
                } as any)
                .then((r: any) => {
                    const approved = unwrap(r) as Plan;
                    plan.steps = approved.steps;
                    plan.phase = "approved";
                    locked = true;
                    // the next Deep research turn of this chat runs exactly the approved plan
                    attrs.action?.({ type: "followup", prompt: plan.question } as any);
                    timer = window.setTimeout(read, 1000);
                })
                .catch((e: any) => (error = e?.response?.message ?? e?.message ?? "This plan could not be run."))
                .finally(() => ((busy = false), redraw()));
        },
        save = () => {
            if (saving) return;
            saving = true;
            error = "";
            $U.http
                .query({ method: "POST", url: $V.api.endpoints.pulseiq.researchSave, params: { id: plan.id }, background: true } as any)
                .then((r: any) => (savedUrl = unwrap(r)?.url))
                .catch((e: any) => (error = e?.response?.message ?? "The report could not be saved."))
                .finally(() => ((saving = false), redraw()));
        };

    return {
        oninit: () => {
            // a plan from an earlier visit: read where it stands
            if (!saved && plan.phase == "planned") {
                read();
                // the source menu is ready by the time someone opens it
                loadSources();
            }
        },
        onremove: () => clearTimeout(timer),
        view: () => {
            if (saved)
                return (
                    <li data-research-save>
                        <button type="button" class="vp:btn vp:btn-sm" disabled={saving} onclick={save}>
                            {saving ? "Saving…" : "Save report to WorkIQ"}
                        </button>
                        {savedUrl && (
                            <a data-research-saved href={savedUrl} target="_blank" rel="noopener">
                                Open the saved document in WorkIQ
                            </a>
                        )}
                        {error && <small role="alert">{error}</small>}
                    </li>
                );
            const started = plan.phase != "planned";
            return (
                <li data-research-plan data-phase={plan.phase} data-plan-id={plan.id}>
                    <header>
                        <b>Research plan</b>
                        <small>
                            {plan.steps.length} of {max} steps · {started ? "Running" : "Nothing has run yet"}
                        </small>
                    </header>
                    <ol>
                        {plan.steps.map((s, i) => (
                            <li data-research-step data-status={s.status} data-source={s.source.kind}>
                                <span data-step-number>{i + 1}</span>
                                <div data-step-body>
                                    <input
                                        data-step-title
                                        type="text"
                                        aria-label={`Step ${i + 1} title`}
                                        value={s.title}
                                        disabled={locked}
                                        oninput={(e: Event) => edit(i, { title: (e.target as HTMLInputElement).value })}
                                    />
                                    <textarea
                                        data-step-question
                                        data-step-last={i == plan.steps.length - 1 ? "" : undefined}
                                        aria-label={s.source.kind == "web" ? `Step ${i + 1} web search query` : `Step ${i + 1} question`}
                                        rows={2}
                                        value={s.question}
                                        disabled={locked}
                                        oninput={(e: Event) => edit(i, { question: (e.target as HTMLTextAreaElement).value })}
                                    />
                                    {s.source.kind == "web" && <small data-step-query>Web search query sent: “{s.question.trim()}”</small>}
                                    <div data-step-meta>
                                        <span data-step-source-wrap>
                                            <button
                                                type="button"
                                                data-step-source
                                                aria-haspopup="menu"
                                                aria-expanded={menu == i ? "true" : "false"}
                                                disabled={locked}
                                                onclick={() => {
                                                    menu = menu == i ? -1 : i;
                                                    menu == i && loadSources();
                                                }}
                                            >
                                                {s.source.name || "Choose a source"} <i aria-hidden="true">▾</i>
                                            </button>
                                            {menu == i && (
                                                <ul role="menu" data-step-source-menu>
                                                    {sources.length == 0 && <li><small>Loading sources…</small></li>}
                                                    {sources.map((o) => (
                                                        <li role="none">
                                                            <button type="button" role="menuitemradio" aria-checked={sameSource(o, s.source) ? "true" : "false"} onclick={() => setSource(i, o)}>
                                                                {o.name}
                                                            </button>
                                                        </li>
                                                    ))}
                                                </ul>
                                            )}
                                        </span>
                                        {started && (
                                            <span data-step-status role="status">
                                                {STATUS[s.status] ?? s.status}
                                            </span>
                                        )}
                                        {s.note && <small data-step-note>{s.note}</small>}
                                    </div>
                                </div>
                                {!locked && (
                                    <button type="button" data-step-remove aria-label={`Remove step ${i + 1}`} onclick={() => remove(i)}>
                                        ×
                                    </button>
                                )}
                            </li>
                        ))}
                    </ol>
                    {!started && !locked && (
                        <footer>
                            <button type="button" data-step-add class="vp:btn vp:btn-sm" disabled={full()} onclick={add}>
                                Add step
                            </button>
                            {full() && <small data-step-limit>A plan can have at most {max} steps.</small>}
                            <button type="button" data-research-run class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy || !plan.steps.length} onclick={run}>
                                {busy ? "Checking the plan…" : "Run"}
                            </button>
                        </footer>
                    )}
                    {error && (
                        <p data-research-error role="alert">
                            {error}
                        </p>
                    )}
                </li>
            );
        },
    };
};

/** A key figure's "Evidence: step N" link opens the step's table and SQL (the folded evidence, or the visual above it). */
let wired = false;
export const wireFigureEvidence = () => {
    if (wired || typeof document == "undefined") return;
    wired = true;
    document.addEventListener("click", (e) => {
        const link = (e.target as HTMLElement | null)?.closest?.("a[data-figure-step]") as HTMLElement | null;
        if (!link) return;
        e.preventDefault();
        e.stopPropagation();
        const n = link.getAttribute("data-figure-step"),
            scope = (link.closest("[data-conversation]") ?? link.closest(".ConversationList") ?? document.body) as HTMLElement,
            // the chart or table of step N is titled "[N] …"; the smallest element that starts with it is its title
            find = () =>
                // a chart / table card shows the step number as a badge in its header
                (Array.from(scope.querySelectorAll<HTMLElement>("[data-step-badge]")).find((b) => (b.textContent ?? "").trim() == n)
                    ?.closest("[data-chunk-tabs]") as HTMLElement | null | undefined) ??
                Array.from(scope.querySelectorAll<HTMLElement>("*"))
                    .filter((x) => !link.contains(x) && !x.closest("[data-key-figures]") && new RegExp(`^\\[${n}\\]`).test((x.textContent ?? "").trim()))
                    .sort((a, b) => (a.textContent ?? "").length - (b.textContent ?? "").length)[0];
        let target = find();
        if (!target) {
            // folded evidence: open it, then look again
            scope.querySelectorAll<HTMLElement>("[data-chunk-evidence][data-open=false] > button").forEach((b) => b.click());
            setTimeout(() => {
                target = find();
                target?.scrollIntoView({ behavior: "smooth", block: "center" });
                target?.setAttribute("data-evidence-flash", "");
                setTimeout(() => target?.removeAttribute("data-evidence-flash"), 2500);
            }, 150);
            return;
        }
        target.scrollIntoView({ behavior: "smooth", block: "center" });
        target.setAttribute("data-evidence-flash", "");
        setTimeout(() => target?.removeAttribute("data-evidence-flash"), 2500);
    }, true);
};
