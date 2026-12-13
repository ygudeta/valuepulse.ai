import m from "mithril";

import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

/**
 * Answer accuracy evals for one data product (people who can update it): questions with the answer they expect (a number
 * with a tolerance, or SQL ground truth), run on demand or on a schedule, with the pass rate over time, what changed since
 * the previous run, and the generated SQL next to the expected result.
 */
type EvalQuestion = {
    _key: string;
    question: string;
    expectation?: "figures" | "value" | "sql";
    expectedValue?: number;
    tolerance?: number;
    toleranceMode?: "absolute" | "percent";
    groundTruthSql?: string;
    expected?: any;
};
type EvalResult = {
    questionKey: string;
    question: string;
    expectation: string;
    status: "running" | "pass" | "fail" | "error";
    actual?: string;
    expected?: string;
    generatedSql?: string;
    groundTruthSql?: string;
    reason?: string;
};
type EvalRun = {
    key: string;
    trigger: "manual" | "scheduled";
    startedAt: string;
    status: "running" | "done";
    passed: number;
    failed: number;
    errors: number;
    total: number;
    results?: Array<EvalResult> | null;
};
type EvalChange = { questionKey: string; question: string; from: string; to: string };
type Schedule = { frequency: "off" | "daily" | "weekly"; nextRunAt?: string; pausedReason?: string };

const statusText = (s?: string) =>
    s == "pass" ? $L.l9916 : s == "fail" ? $L.l9917 : s == "error" ? $L.l9918 : s == "running" ? $L.l9919 : $L.l9920;
const statusMark = (s?: string) => (s == "pass" ? "✓" : s == "fail" ? "✗" : s == "error" ? "!" : s == "running" ? "…" : "–");
const rate = (r: EvalRun) => (r.total ? Math.round((r.passed / r.total) * 100) : 0);

const typeLabel = (q: EvalQuestion) => (q.expectation == "sql" ? $L.l9948 : q.expectation == "value" ? $L.l9947 : $L.l9949);
const expectedLine = (q: EvalQuestion) =>
    q.expectation == "sql"
        ? q.groundTruthSql
        : q.expectation == "value"
          ? `${q.expectedValue} ± ${q.tolerance ?? 0}${q.toleranceMode == "percent" ? "%" : ""}`
          : q.expected
            ? `${Number(q.expected.rows).toLocaleString()} rows`
            : "";

/** Pass rate per run, oldest to newest, as a line with its points; the table beside it carries the same numbers. */
const RateChart: m.Component<{ runs: Array<EvalRun> }> = {
    view: ({ attrs }) => {
        const runs = attrs.runs,
            W = 400,
            H = 130,
            L = 34,
            B = 20,
            x = (i: number) => (runs.length == 1 ? (L + W) / 2 : L + (i * (W - L - 8)) / (runs.length - 1)),
            y = (p: number) => 8 + ((100 - p) * (H - B - 8)) / 100,
            summary = runs.map((r, i) => `${i + 1}: ${rate(r)}%`).join(", ");
        return (
            <div data-eval-chart>
                <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={`${$L.l9926}. ${summary}`}>
                    {[0, 50, 100].map((p) => (
                        <g>
                            <line x1={L} x2={W} y1={y(p)} y2={y(p)} stroke="currentColor" stroke-opacity="0.15" />
                            <text x={L - 4} y={y(p) + 3} text-anchor="end" font-size="9" fill="currentColor" opacity="0.7">
                                {p}%
                            </text>
                        </g>
                    ))}
                    <polyline fill="none" stroke="currentColor" stroke-width="2" points={runs.map((r, i) => `${x(i)},${y(rate(r))}`).join(" ")} />
                    {runs.map((r, i) => (
                        <g>
                            <circle cx={x(i)} cy={y(rate(r))} r="4" fill="currentColor" />
                            <text x={x(i)} y={H - 6} text-anchor="middle" font-size="9" fill="currentColor" opacity="0.7">
                                {i + 1}
                            </text>
                        </g>
                    ))}
                </svg>
            </div>
        );
    },
};

export const EvalsPanel: m.ClosureComponent<{ productId: number | string }> = ({ attrs }) => {
    const productId = attrs.productId;
    let questions: Array<EvalQuestion> | undefined,
        runs: Array<EvalRun> | undefined,
        changes: Array<EvalChange> = [],
        schedule: Schedule = { frequency: "off" },
        adding = false,
        error = "",
        open = "",
        busy = false,
        poll = 0,
        // form
        qText = "",
        qType: "value" | "sql" = "value",
        qValue = "",
        qTol = "0",
        qMode: "absolute" | "percent" = "absolute",
        qSql = "";

    const http = (o: any) => $U.http.query({ background: true, ...o } as any),
        unwrap = (r: any) => r?.data ?? r,
        message = (e: any) => e?.response?.message ?? e?.message ?? $L.l9952,
        loadQuestions = () =>
            http({ url: $V.api.endpoints.pulseiq.benchmark, params: { productId } })
                .then((r: any) => (questions = unwrap(r)))
                .catch(() => (questions = []))
                .finally(() => m.redraw()),
        loadRuns = () =>
            http({ url: $V.api.endpoints.pulseiq.evalRuns, params: { productId } })
                .then((r: any) => {
                    runs = (r?.data ?? []) as Array<EvalRun>;
                    changes = r?.changes ?? [];
                    clearTimeout(poll);
                    // a run is going: look again shortly, and refresh the questions when it ends
                    if (runs.some((x) => x.status == "running")) poll = window.setTimeout(loadRuns, 3000);
                    else loadQuestions();
                })
                .catch(() => (runs = []))
                .finally(() => m.redraw()),
        loadSchedule = () =>
            http({ url: $V.api.endpoints.pulseiq.evalSchedule, params: { productId } })
                .then((r: any) => (schedule = r as Schedule))
                .catch(() => {})
                .finally(() => m.redraw()),
        reset = () => {
            qText = qValue = qSql = "";
            qTol = "0";
            qType = "value";
            qMode = "absolute";
            error = "";
        },
        save = (e: Event) => {
            e.preventDefault();
            error = "";
            const item: any = { productId, question: qText.trim(), expectation: qType };
            if (qType == "value") Object.assign(item, { expectedValue: qValue.trim() === "" ? undefined : Number(qValue), tolerance: Number(qTol || 0), toleranceMode: qMode });
            else item.groundTruthSql = qSql;
            busy = true;
            http({ method: "POST", url: $V.api.endpoints.pulseiq.benchmark, body: { item } })
                .then(() => {
                    adding = false;
                    reset();
                    $U.toast.open({ type: "success", message: $L.l9950 });
                    return loadQuestions();
                })
                .catch((err: any) => (error = message(err)))
                .finally(() => ((busy = false), m.redraw()));
        },
        remove = (q: EvalQuestion) =>
            http({ method: "DELETE", url: $V.api.endpoints.pulseiq.benchmarkItem, params: { key: q._key, productId } }).then(loadQuestions),
        runNow = () => {
            busy = true;
            http({ method: "POST", url: $V.api.endpoints.pulseiq.benchmarkRun, params: { productId } })
                .then(() => (open = ""))
                .then(loadRuns)
                .catch((err: any) => $U.toast.open({ type: "warning", message: message(err) }))
                .finally(() => ((busy = false), m.redraw()));
        },
        setSchedule = (frequency: string) =>
            http({ method: "PUT", url: $V.api.endpoints.pulseiq.evalSchedule, params: { productId }, body: { frequency } })
                .then((r: any) => (schedule = r as Schedule))
                .catch((err: any) => $U.toast.open({ type: "warning", message: message(err) }))
                .finally(() => m.redraw());

    loadQuestions();
    loadRuns();
    loadSchedule();

    return {
        onremove: () => clearTimeout(poll),
        view: () => {
            const latest = runs?.[0],
                running = latest?.status == "running",
                done = (runs ?? []).filter((r) => r.status == "done").slice().reverse(),
                resultOf = (q: EvalQuestion) => latest?.results?.find((x) => x.questionKey == q._key);
            return (
                <div data-evals data-team-panel>
                    <p data-team-intro>{$L.l9902}</p>

                    <div data-eval-actions>
                        <button type="button" class="vp:btn vp:btn-sm" aria-expanded={adding ? "true" : "false"} onclick={() => ((adding = !adding), reset())}>
                            <i class="vp:i-[hugeicons--add-01]" />
                            {$L.l9903}
                        </button>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={running || busy || !questions?.length} onclick={runNow}>
                            <i class={running ? "vp:loading vp:loading-spinner vp:loading-xs" : "vp:i-[hugeicons--play]"} />
                            {running ? $L.l9919 + "…" : $L.l9904}
                        </button>
                        <label>
                            {$L.l9937}
                            <select class="vp:select vp:select-sm" value={schedule.frequency} onchange={(e: Event) => setSchedule((e.target as HTMLSelectElement).value)}>
                                <option value="off">{$L.l9938}</option>
                                <option value="daily">{$L.l9939}</option>
                                <option value="weekly">{$L.l9940}</option>
                            </select>
                        </label>
                        {schedule.frequency != "off" && schedule.nextRunAt && !schedule.pausedReason && (
                            <small>
                                {$L.l9941}: {new Date(schedule.nextRunAt).toLocaleString()}
                            </small>
                        )}
                    </div>
                    {!!schedule.pausedReason && (
                        <p role="status" data-error class="vp:text-sm vp:font-semibold vp:text-error">
                            {schedule.pausedReason}
                        </p>
                    )}

                    {adding && (
                        <form data-eval-form onsubmit={save}>
                            <label>
                                {$L.l9905}
                                <input
                                    class="vp:input vp:input-sm vp:w-full"
                                    name="question"
                                    required
                                    maxlength={1000}
                                    value={qText}
                                    oninput={(e: Event) => (qText = (e.target as HTMLInputElement).value)}
                                />
                            </label>
                            <label>
                                {$L.l9906}
                                <select class="vp:select vp:select-sm" name="expectation" value={qType} onchange={(e: Event) => (qType = (e.target as HTMLSelectElement).value as any)}>
                                    <option value="value">{$L.l9907}</option>
                                    <option value="sql">{$L.l9908}</option>
                                </select>
                            </label>
                            {qType == "value" ? (
                                <fieldset>
                                    <label>
                                        {$L.l9909}
                                        <input
                                            class="vp:input vp:input-sm"
                                            name="expectedValue"
                                            type="number"
                                            step="any"
                                            required
                                            value={qValue}
                                            oninput={(e: Event) => (qValue = (e.target as HTMLInputElement).value)}
                                        />
                                    </label>
                                    <label>
                                        {$L.l9910}
                                        <input
                                            class="vp:input vp:input-sm"
                                            name="tolerance"
                                            type="number"
                                            min="0"
                                            step="any"
                                            value={qTol}
                                            oninput={(e: Event) => (qTol = (e.target as HTMLInputElement).value)}
                                        />
                                    </label>
                                    <label>
                                        {$L.l9910} (±)
                                        <select class="vp:select vp:select-sm" name="toleranceMode" value={qMode} onchange={(e: Event) => (qMode = (e.target as HTMLSelectElement).value as any)}>
                                            <option value="absolute">{$L.l9911}</option>
                                            <option value="percent">{$L.l9912}</option>
                                        </select>
                                    </label>
                                </fieldset>
                            ) : (
                                <label>
                                    {$L.l9913}
                                    <textarea
                                        class="vp:textarea vp:w-full vp:font-mono vp:text-xs"
                                        name="groundTruthSql"
                                        rows={4}
                                        required
                                        value={qSql}
                                        oninput={(e: Event) => (qSql = (e.target as HTMLTextAreaElement).value)}
                                    />
                                </label>
                            )}
                            {!!error && (
                                <p role="alert" data-error>
                                    {error}
                                </p>
                            )}
                            <div class="vp:flex vp:gap-2">
                                <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy}>
                                    {$L.l9914}
                                </button>
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => ((adding = false), reset())}>
                                    {$L.l9915}
                                </button>
                            </div>
                        </form>
                    )}

                    {!questions ? (
                        <div class="vp:skeleton vp:h-24" />
                    ) : !questions.length ? (
                        <p data-team-empty>{$L.l9942}</p>
                    ) : (
                        <ul data-team-list aria-label={$L.l9901}>
                            {questions.map((q) => {
                                const r = resultOf(q),
                                    status = r?.status ?? (q as any).lastStatus,
                                    isOpen = open == q._key;
                                return (
                                    <li data-status={status ?? "new"}>
                                        <div data-row style="cursor:default">
                                            <span data-eval-status data-status={status ?? "new"}>
                                                <span aria-hidden="true">{statusMark(status)}</span>
                                                {statusText(status)}
                                            </span>
                                            <span>
                                                <b>{q.question}</b>
                                                <small>
                                                    {typeLabel(q)} · {$L.l9921}: {expectedLine(q)}
                                                </small>
                                                {r?.reason && <small data-note>{r.reason}</small>}
                                            </span>
                                            {!!r && (
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-ghost vp:btn-xs"
                                                    aria-expanded={isOpen ? "true" : "false"}
                                                    aria-label={`${isOpen ? $L.l9945 : $L.l9944}: ${q.question}`}
                                                    onclick={() => (open = isOpen ? "" : q._key)}
                                                >
                                                    {isOpen ? $L.l9945 : $L.l9944}
                                                </button>
                                            )}
                                            <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" aria-label={`${$L.l9943}: ${q.question}`} title={$L.l9943} onclick={() => remove(q)}>
                                                <i class="vp:i-[hugeicons--delete-02]" />
                                            </button>
                                        </div>
                                        {isOpen && r && (
                                            <div data-detail>
                                                <div data-eval-compare>
                                                    <div>
                                                        <h4>{$L.l9921}</h4>
                                                        <p>{r.expected}</p>
                                                        {r.groundTruthSql && (
                                                            <>
                                                                <h4>{$L.l9924}</h4>
                                                                <pre>{r.groundTruthSql}</pre>
                                                            </>
                                                        )}
                                                    </div>
                                                    <div>
                                                        <h4>{$L.l9922}</h4>
                                                        <p>{r.actual ?? "–"}</p>
                                                        <h4>{$L.l9923}</h4>
                                                        <pre>{r.generatedSql ?? "–"}</pre>
                                                    </div>
                                                </div>
                                                {r.reason && (
                                                    <p>
                                                        <b>{$L.l9925}:</b> {r.reason}
                                                    </p>
                                                )}
                                            </div>
                                        )}
                                    </li>
                                );
                            })}
                        </ul>
                    )}

                    {!!done.length && (
                        <section data-eval-history aria-labelledby="eval-history-title">
                            <h4 id="eval-history-title" class="vp:font-semibold">
                                {$L.l9926}
                            </h4>
                            {done.length < 2 ? <p data-team-intro>{$L.l9936}</p> : <p data-team-intro>{$L.l9953}</p>}
                            {m(RateChart, { runs: done })}
                            <table>
                                <caption class="vp:sr-only">{$L.l9927}</caption>
                                <thead>
                                    <tr>
                                        <th scope="col">{$L.l9928}</th>
                                        <th scope="col">{$L.l9929}</th>
                                        <th scope="col">{$L.l9930}</th>
                                        <th scope="col">{$L.l9933}</th>
                                        <th scope="col">{$L.l9955}</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {done.map((r, i) => (
                                        <tr>
                                            <td>{i + 1}</td>
                                            <td>{new Date(r.startedAt).toLocaleString()}</td>
                                            <td>{r.trigger == "scheduled" ? $L.l9932 : $L.l9931}</td>
                                            <td>{rate(r)}%</td>
                                            <td>{$L.l9946.replace("%p%", String(r.passed)).replace("%f%", String(r.failed)).replace("%e%", String(r.errors))}</td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                            <h4 class="vp:mt-2 vp:font-semibold">{$L.l9934}</h4>
                            {!changes.length ? (
                                <p data-team-intro>{$L.l9935}</p>
                            ) : (
                                <ul data-eval-changes>
                                    {changes.map((c) => (
                                        <li>
                                            <b>{c.question}</b>: {statusText(c.from)} → {statusText(c.to)}
                                        </li>
                                    ))}
                                </ul>
                            )}
                        </section>
                    )}
                </div>
            );
        },
    };
};
