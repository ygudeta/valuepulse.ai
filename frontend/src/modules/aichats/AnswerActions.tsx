import m from "mithril";

import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import { formatFigure, answerTitleText } from "@modules/aichats/AnswerContext";
import { ResearchSlides } from "@modules/aichats/ResearchSlides";
import { AddToDashboard, answerVisuals } from "@modules/aichats/AddToDashboard";
import { ScheduledTasks } from "@modules/aichats/ScheduledTasks";

/* ---------------------------------------------------------------- helpers */

const text = (html?: string) => {
    const div = document.createElement("div");
    div.innerHTML = html ?? "";
    return (div.textContent ?? "").replace(/\s+\n/g, "\n").trim();
};

/** Everything a reader rates or copies: the answer's text, its SQL and its first table. */
const answerParts = (conversation: any) => {
    const chunks: Array<any> = conversation?.chunks ?? [],
        all = chunks.flatMap((c) => (c?.type == "tabs" || c?.type == "evidence" ? [c, ...(c.data ?? [])] : [c])),
        prose = chunks.filter((c) => c?.type == "html" || c?.type == "markdown").map((c) => text(c.data)),
        sql = all.find((c) => c?.type == "sql")?.data as string | undefined,
        table = all.find((c) => c?.type == "table")?.data as { columns: Array<string>; rows: Array<Array<string>> } | undefined;
    return {
        answer: prose.join("\n\n"),
        sql,
        table,
        research: chunks.some((c) => c?.type == "evidence"),
    };
};

const csv = (table: { columns: Array<string>; rows: Array<Array<string>> }) =>
    [table.columns, ...table.rows]
        .map((row) => row.map((v) => (/[",\n]/.test(String(v ?? "")) ? `"${String(v).replace(/"/g, '""')}"` : String(v ?? ""))).join(","))
        .join("\n");

const download = (name: string, content: string, type: string) => {
    const url = URL.createObjectURL(new Blob([content], { type })),
        a = document.createElement("a");
    a.href = url;
    a.download = name;
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
};

/** "## Title" at the top of a research report */
const reportTitle = (conversation: any) => {
    const first = (conversation?.chunks ?? []).find((c: any) => c?.type == "markdown" || c?.type == "html");
    return /^##\s+(.+)$/m.exec(String(first?.data ?? ""))?.[1]?.trim() ?? "";
};

const canManage = () => $U.auth.can($A.permissions.productUpdate, $A.scopes.products);

/* ---------------------------------------------------------------- the action bar under an answer */

interface AnswerActions {
    question: string;
    conversation: any;
    context: VPTypeAIChats.AnswerContext;
}

/**
 * Under every PulseIQ answer: rate it (👍 / 👎, with an optional comment), copy it, download its data, and, for the
 * people who manage the data product, add a good answer to the benchmark.
 */
export const AnswerActions: m.ClosureComponent<AnswerActions> = () => {
    let rating: "" | "up" | "down" = "",
        commenting = false,
        comment = "",
        saving = false,
        feedbackKey = "",
        benchmarked = false;
    const send = (attrs: AnswerActions, r: "up" | "down", withComment = "") => {
            const parts = answerParts(attrs.conversation),
                b = attrs.context.basis;
            saving = true;
            return $U.http
                .query({
                    method: "POST",
                    url: $V.api.endpoints.pulseiq.feedback,
                    background: true,
                    body: {
                        productId: attrs.context.productId,
                        question: attrs.question,
                        answer: parts.answer,
                        sql: parts.sql,
                        metric: b?.metric,
                        figures: b?.figures,
                        mode: parts.research ? "research" : "answer",
                        rating: r,
                        comment: withComment || undefined,
                        // where the owners' Insights view links to
                        threadId: attrs.conversation?.thread || undefined,
                        answerId: attrs.conversation?.id || undefined,
                    },
                } as any)
                .then((res: any) => {
                    feedbackKey = (res?.data ?? res)?._key ?? feedbackKey;
                    rating = r;
                    $U.toast.open({ type: "success", message: $L.l1805 });
                })
                .catch(() => $U.toast.open({ type: "warning", message: $L.l1806 }))
                .finally(() => ((saving = false), m.redraw()));
        },
        addToBenchmark = (attrs: AnswerActions) => {
            const parts = answerParts(attrs.conversation),
                b = attrs.context.basis;
            $U.http
                .query({
                    method: "POST",
                    url: $V.api.endpoints.pulseiq.benchmark,
                    background: true,
                    body: {
                        feedbackKey: feedbackKey || undefined,
                        item: {
                            productId: attrs.context.productId,
                            question: attrs.question,
                            metric: b?.metric,
                            expectedAnswer: parts.answer,
                            expectedSql: parts.sql,
                            expected: b?.figures,
                        },
                    },
                } as any)
                .then(() => {
                    benchmarked = true;
                    $U.toast.open({ type: "success", message: $L.l1807 });
                })
                .catch((e: any) => $U.toast.open({ type: "warning", message: e?.response?.message ?? $L.l1806 }))
                .finally(() => m.redraw());
        };
    return {
        view: ({ attrs }) => {
            if (!attrs.context?.productId) return null;
            const parts = answerParts(attrs.conversation),
                visuals = answerVisuals(attrs.conversation?.chunks ?? []);
            return (
                <div data-answer-actions>
                    <div>
                        <button
                            type="button"
                            title={$L.l1808}
                            aria-pressed={rating == "up" ? "true" : "false"}
                            disabled={saving}
                            onclick={() => send(attrs, "up")}
                        >
                            <i class="vp:i-[hugeicons--thumbs-up]" />
                        </button>
                        <button
                            type="button"
                            title={$L.l1809}
                            aria-pressed={rating == "down" ? "true" : "false"}
                            disabled={saving}
                            onclick={() => ((commenting = true), rating != "down" && send(attrs, "down"))}
                        >
                            <i class="vp:i-[hugeicons--thumbs-down]" />
                        </button>
                        <button type="button" title={$L.l1810} onclick={() => (commenting = !commenting)}>
                            <i class="vp:i-[hugeicons--comment-01]" />
                        </button>
                        <span data-sep />
                        <button
                            type="button"
                            title={$L.l1811}
                            onclick={() =>
                                navigator.clipboard
                                    ?.writeText(`${attrs.question}\n\n${parts.answer}${parts.sql ? `\n\nSQL:\n${parts.sql}` : ""}`)
                                    .then(() => $U.toast.open({ type: "success", message: $L.l1812 }))
                            }
                        >
                            <i class="vp:i-[hugeicons--copy-01]" />
                        </button>
                        {parts.table && (
                            <button
                                type="button"
                                title={$L.l1813}
                                onclick={() => download("pulseiq-answer.csv", csv(parts.table!), "text/csv")}
                            >
                                <i class="vp:i-[hugeicons--download-04]" />
                            </button>
                        )}
                        {/* research as a deck (with PDF download), and any answer's visuals onto a PulseBI dashboard */}
                        {(parts.research || visuals.length > 0) && (
                            <button
                                type="button"
                                data-labelled
                                title={$L.l1902}
                                onclick={() =>
                                    $U.dialog.open(ResearchSlides, {
                                        chunks: attrs.conversation?.chunks ?? [],
                                        question: attrs.question,
                                        product: attrs.context.productName,
                                        title: reportTitle(attrs.conversation) || answerTitleText(attrs.context) || attrs.question,
                                        research: parts.research,
                                    })
                                }
                            >
                                <i class="vp:i-[hugeicons--presentation-bar-chart-01]" />
                                <span>{$L.l1902}</span>
                            </button>
                        )}
                        {/* the answer as a PowerPoint or PDF in the person's WorkIQ drive */}
                        <button
                            type="button"
                            data-labelled
                            title={$L.l2852}
                            onclick={() =>
                                $U.dialog.open(ResearchSlides, {
                                    chunks: attrs.conversation?.chunks ?? [],
                                    question: attrs.question,
                                    product: attrs.context.productName,
                                    title: reportTitle(attrs.conversation) || answerTitleText(attrs.context) || attrs.question,
                                    research: parts.research,
                                    save: true,
                                })
                            }
                        >
                            <i class="vp:i-[hugeicons--cloud-upload]" />
                            <span>{$L.l2523}</span>
                        </button>
                        {visuals.length > 0 && (
                            <button
                                type="button"
                                data-labelled
                                title={$L.l1904}
                                onclick={() =>
                                    $U.dialog.open(AddToDashboard, {
                                        productId: attrs.context.productId!,
                                        title: reportTitle(attrs.conversation) || answerTitleText(attrs.context) || attrs.question,
                                        visuals,
                                    })
                                }
                            >
                                <i class="vp:i-[hugeicons--dashboard-square-add]" />
                                <span>{$L.l1904}</span>
                            </button>
                        )}
                        {/* the question again on its own (daily, weekly, monthly or when a number crosses a line), sent to CollabIQ */}
                        <button
                            type="button"
                            data-labelled
                            data-schedule
                            title={$L.l14088}
                            onclick={() =>
                                $U.dialog.open(ScheduledTasks, {
                                    draft: { question: attrs.question, productId: Number(attrs.context.productId), productName: attrs.context.productName },
                                })
                            }
                        >
                            <i class="vp:i-[hugeicons--calendar-02]" />
                            <span>{$L.l14086}</span>
                        </button>
                        <button type="button" data-labelled data-scheduled-tasks title={$L.l14087} onclick={() => $U.dialog.open(ScheduledTasks, {})}>
                            <i class="vp:i-[hugeicons--task-01]" />
                            <span>{$L.l14087}</span>
                        </button>
                        {canManage() && rating == "up" && (
                            <button type="button" data-benchmark disabled={benchmarked} onclick={() => addToBenchmark(attrs)}>
                                <i class="vp:i-[hugeicons--target-02]" />
                                <span>{benchmarked ? $L.l1814 : $L.l1815}</span>
                            </button>
                        )}
                    </div>
                    {commenting && (
                        <form
                            onsubmit={(e: Event) => {
                                e.preventDefault();
                                send(attrs, rating || "down", comment).then(() => ((commenting = false), (comment = "")));
                            }}
                        >
                            <textarea
                                rows={2}
                                placeholder={$L.l1816}
                                value={comment}
                                oninput={(e: any) => (comment = e.target.value)}
                            />
                            <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" disabled={saving || !comment.trim()}>
                                {$L.l1817}
                            </button>
                        </form>
                    )}
                </div>
            );
        },
    };
};

/* ---------------------------------------------------------------- Monitor and Benchmark (the data team) */

interface PulseIqTeam extends VPTypeApp.DialogAttributes {
    productId: number | string;
    productName?: string;
}

type Feedback = {
    _key: string;
    question: string;
    answer?: string;
    sql?: string;
    metric?: string;
    figures?: any;
    mode?: string;
    rating: "up" | "down";
    comment?: string;
    status: string;
    inBenchmark?: boolean;
    createdAt: string;
};
type BenchmarkItem = {
    _key: string;
    question: string;
    metric?: string;
    expected?: any;
    lastStatus?: string;
    lastNote?: string;
    lastRunAt?: string;
    lastFigures?: any;
};

const figuresLine = (f: any) =>
    !f
        ? ""
        : [
              `${Number(f.rows).toLocaleString()} rows`,
              f.total != null ? `total ${formatFigure(f.total, f.format)}` : f.average != null ? `average ${formatFigure(f.average, f.format)}` : "",
              f.max != null ? `highest ${formatFigure(f.max, f.format)}${f.maxLabel ? ` (${f.maxLabel})` : ""}` : "",
          ]
              .filter(Boolean)
              .join(" · ");

/**
 * The data team's view of a product's PulseIQ answers. Monitor: what readers rated, newest first, the 👎 ones to
 * review. Benchmark: questions with the answer the team accepted, re-asked through the agent to check they still hold.
 */
export const PulseIqTeam: m.ClosureComponent<PulseIqTeam> = ({ attrs }) => {
    let tab: "monitor" | "benchmark" = "monitor",
        filter: "" | "down" | "up" = "",
        feedback: Array<Feedback> | undefined,
        bench: Array<BenchmarkItem> | undefined,
        open = "",
        poll = 0;
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        productId = attrs.productId,
        loadFeedback = () =>
            $U.http
                .query({ url: $V.api.endpoints.pulseiq.feedback, params: { productId, rating: filter || undefined }, background: true } as any)
                .then((r: any) => (feedback = (r?.data ?? r) as any))
                .catch(() => (feedback = []))
                .finally(() => m.redraw()),
        loadBench = () =>
            $U.http
                .query({ url: $V.api.endpoints.pulseiq.benchmark, params: { productId }, background: true } as any)
                .then((r: any) => {
                    bench = (r?.data ?? r) as any;
                    // a run is in progress: check again shortly
                    clearTimeout(poll);
                    if (bench?.some((b) => b.lastStatus == "running")) poll = window.setTimeout(loadBench, 5000);
                })
                .catch(() => (bench = []))
                .finally(() => m.redraw()),
        review = (f: Feedback) =>
            $U.http
                .query({ method: "POST", url: $V.api.endpoints.pulseiq.feedbackReview, params: { key: f._key, productId, reviewed: f.status != "reviewed" }, background: true } as any)
                .then(loadFeedback),
        toBenchmark = (f: Feedback) =>
            $U.http
                .query({
                    method: "POST",
                    url: $V.api.endpoints.pulseiq.benchmark,
                    background: true,
                    body: { feedbackKey: f._key, item: { productId, question: f.question, metric: f.metric, expectedAnswer: f.answer, expectedSql: f.sql, expected: f.figures } },
                } as any)
                .then(() => ($U.toast.open({ type: "success", message: $L.l1807 }), loadFeedback(), loadBench())),
        run = () =>
            $U.http
                .query({ method: "POST", url: $V.api.endpoints.pulseiq.benchmarkRun, params: { productId }, background: true } as any)
                .then(loadBench)
                .catch((e: any) => $U.toast.open({ type: "warning", message: e?.response?.message ?? $L.l1806 })),
        remove = (b: BenchmarkItem) =>
            $U.http.query({ method: "DELETE", url: $V.api.endpoints.pulseiq.benchmarkItem, params: { key: b._key, productId }, background: true } as any).then(loadBench);
    dialog._screen.size = "large";
    loadFeedback();
    loadBench();
    return {
        onremove: () => clearTimeout(poll),
        view: () => {
            const passed = bench?.filter((b) => b.lastStatus == "pass").length ?? 0,
                ran = bench?.filter((b) => b.lastStatus && b.lastStatus != "running").length ?? 0,
                running = bench?.some((b) => b.lastStatus == "running");
            return (
                <article class="PulseIqTeam">
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l1818}</h3>
                            {attrs.productName && <p class="vp:text-xs vp:opacity-80">{attrs.productName}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <section>
                        <div class="vp:join" data-team-tabs>
                            {(["monitor", "benchmark"] as const).map((t) => (
                                <button type="button" class="vp:join-item vp:btn vp:btn-sm" aria-pressed={tab == t ? "true" : "false"} onclick={() => (tab = t)}>
                                    <i class={t == "monitor" ? "vp:i-[hugeicons--view]" : "vp:i-[hugeicons--target-02]"} />
                                    {t == "monitor" ? $L.l1819 : $L.l1820}
                                    <small>{t == "monitor" ? (feedback?.length ?? "…") : (bench?.length ?? "…")}</small>
                                </button>
                            ))}
                        </div>

                        {tab == "monitor" ? (
                            <div data-team-panel>
                                <p data-team-intro>{$L.l1821}</p>
                                <div data-team-filters>
                                    {(["", "down", "up"] as const).map((f) => (
                                        <button type="button" aria-pressed={filter == f ? "true" : "false"} onclick={() => ((filter = f), loadFeedback())}>
                                            {f == "" ? $L.l1822 : f == "down" ? "👎" : "👍"}
                                        </button>
                                    ))}
                                </div>
                                {!feedback ? (
                                    <div class="vp:skeleton vp:h-32" />
                                ) : !feedback.length ? (
                                    <p data-team-empty>{$L.l1823}</p>
                                ) : (
                                    <ul data-team-list>
                                        {feedback.map((f) => (
                                            <li data-rating={f.rating} data-reviewed={f.status == "reviewed" ? "true" : "false"}>
                                                <button type="button" data-row onclick={() => (open = open == f._key ? "" : f._key)}>
                                                    <span data-rating-icon>{f.rating == "down" ? "👎" : "👍"}</span>
                                                    <span>
                                                        <b>{f.question}</b>
                                                        {f.comment && <q>{f.comment}</q>}
                                                        <small>
                                                            {new Date(f.createdAt).toLocaleString()}
                                                            {f.mode == "research" ? ` · ${$L.l1792}` : ""}
                                                            {f.metric ? ` · ${f.metric}` : ""}
                                                            {f.status == "reviewed" ? ` · ${$L.l1824}` : ""}
                                                            {f.inBenchmark ? ` · ${$L.l1814}` : ""}
                                                        </small>
                                                    </span>
                                                </button>
                                                {open == f._key && (
                                                    <div data-detail>
                                                        {f.figures && <p data-figures>{figuresLine(f.figures)}</p>}
                                                        {f.answer && <p data-answer>{f.answer}</p>}
                                                        {f.sql && <pre>{f.sql}</pre>}
                                                        <div>
                                                            <button type="button" class="vp:btn vp:btn-xs" onclick={() => review(f)}>
                                                                {f.status == "reviewed" ? $L.l1825 : $L.l1826}
                                                            </button>
                                                            {!f.inBenchmark && (
                                                                <button type="button" class="vp:btn vp:btn-xs vp:btn-primary" onclick={() => toBenchmark(f)}>
                                                                    {$L.l1815}
                                                                </button>
                                                            )}
                                                        </div>
                                                    </div>
                                                )}
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </div>
                        ) : (
                            <div data-team-panel>
                                <div data-bench-head>
                                    <p data-team-intro>{$L.l1827}</p>
                                    <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={running || !bench?.length} onclick={run}>
                                        <i class={running ? "vp:loading vp:loading-spinner vp:loading-xs" : "vp:i-[hugeicons--play]"} />
                                        {running ? $L.l1828 : $L.l1829}
                                    </button>
                                </div>
                                {!!ran && <p data-bench-score>{$L.l1830.replace("%p%", String(passed)).replace("%n%", String(ran))}</p>}
                                {!bench ? (
                                    <div class="vp:skeleton vp:h-32" />
                                ) : !bench.length ? (
                                    <p data-team-empty>{$L.l1831}</p>
                                ) : (
                                    <ul data-team-list>
                                        {bench.map((b) => (
                                            <li data-status={b.lastStatus ?? "new"}>
                                                <div data-row>
                                                    <span data-status-chip>
                                                        {b.lastStatus == "pass" ? "✓" : b.lastStatus == "fail" ? "✗" : b.lastStatus == "running" ? "…" : b.lastStatus == "error" ? "!" : "–"}
                                                    </span>
                                                    <span>
                                                        <b>{b.question}</b>
                                                        <small>
                                                            {$L.l1832}: {b.metric ?? ""} {b.expected ? `· ${figuresLine(b.expected)}` : ""}
                                                        </small>
                                                        {b.lastNote && <small data-note>{b.lastNote}</small>}
                                                        {b.lastRunAt && <small>{new Date(b.lastRunAt).toLocaleString()}</small>}
                                                    </span>
                                                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" title={$L.l1833} onclick={() => remove(b)}>
                                                        <i class="vp:i-[hugeicons--delete-02]" />
                                                    </button>
                                                </div>
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </div>
                        )}
                    </section>
                </article>
            );
        },
    };
};
