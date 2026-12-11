import m from "mithril";

import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";
import { collabApi, type Collab } from "@modules/collab/collab";

type Task = {
    key: string;
    name: string;
    question: string;
    productId: number;
    productName?: string;
    kind: "schedule" | "condition";
    frequency: "daily" | "weekly" | "monthly";
    hour: number;
    minute: number;
    weekday: number;
    day: number;
    timeZone: string;
    conditionOp?: string;
    conditionValue?: number;
    checkEvery: "hourly" | "daily";
    destKind: "channel" | "dm" | "email";
    channelId?: string;
    personId?: number;
    destName: string;
    paused: boolean;
    pausedReason?: string;
    nextAt?: string;
    lastRunAt?: string;
    lastError?: string;
    cadence: string;
    status: string;
};

type Run = {
    /** runs are stored documents: their id is _key */
    _key: string;
    at: string;
    trigger: "schedule" | "condition" | "run-now";
    status: string;
    answer?: string;
    columns?: Array<string>;
    rows?: Array<Array<string>>;
    sql?: string;
    value?: number;
    met?: boolean;
    delivery?: string;
    error?: string;
};

/** What the Schedule button hands over: the answer's question and its data product. */
export type ScheduleDraft = { question: string; productId: number; productName?: string; name?: string };

interface ScheduledTasks extends VPTypeApp.DialogAttributes {
    /** Open the form for a new task made from an answer; without it the list opens. */
    draft?: ScheduleDraft;
}

const weekdays = () => Array.from({ length: 7 }, (_, i) => new Date(2024, 0, 7 + i).toLocaleDateString(undefined, { weekday: "long" }));
const pad = (n: number) => String(n).padStart(2, "0");
const when = (iso?: string) => (iso ? new Date(iso.endsWith("Z") ? iso : iso + "Z").toLocaleString() : "–");
const triggerName = (t: Run["trigger"]) => (t == "run-now" ? $L.l6814 : t == "condition" ? $L.l6836 : $L.l6835);
const unwrap = (res: any) => res?.data ?? res;
const errorOf = (e: any) => e?.response?.message ?? e?.message ?? $L.l6837;

/**
 * PulseIQ questions that run on their own and send the answer to CollabIQ. One dialog: the list of the person's tasks
 * (run now, pause, edit, delete), the form to schedule a question, a task's history and two runs side by side.
 */
export const ScheduledTasks: m.ClosureComponent<ScheduledTasks> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        zone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
    let view: "list" | "form" | "history" = attrs.draft ? "form" : "list",
        tasks: Array<Task> | undefined,
        runs: Array<Run> | undefined,
        current: Task | undefined,
        editing: Task | undefined,
        picked: Array<string> = [],
        busy = "",
        error = "",
        notice = "",
        channels: Array<Collab.Channel> = [],
        people: Array<Collab.Person> = [];
    const form = {
        name: attrs.draft?.name ?? "",
        question: attrs.draft?.question ?? "",
        productId: attrs.draft?.productId ?? 0,
        kind: "schedule" as Task["kind"],
        frequency: "weekly" as Task["frequency"],
        weekday: 1,
        day: 1,
        time: "08:00",
        timeZone: zone,
        conditionOp: ">",
        conditionValue: "",
        checkEvery: "daily" as Task["checkEvery"],
        destKind: "channel" as Task["destKind"],
        channelId: "",
        personId: "",
    };
    dialog._screen.size = "large";

    const url = (u: string, key?: string) => u.replace(":key", key ?? ""),
        say = (text: string) => ((notice = text), (error = ""), m.redraw()),
        fail = (e: any) => ((error = errorOf(e)), (notice = ""), m.redraw()),
        load = () =>
            $U.http
                .query({ url: $V.api.endpoints.pulseiq.scheduledTasks, background: true } as any)
                .then((r: any) => (tasks = unwrap(r)?.data ?? unwrap(r) ?? []))
                .catch((e: any) => ((tasks = []), fail(e)))
                .finally(() => m.redraw()),
        loadRuns = (t: Task) => {
            runs = undefined;
            return $U.http
                .query({ url: url($V.api.endpoints.pulseiq.scheduledTaskRuns, t.key), background: true } as any)
                .then((r: any) => (runs = unwrap(r)?.data ?? unwrap(r) ?? []))
                .catch((e: any) => ((runs = []), fail(e)))
                .finally(() => m.redraw());
        },
        loadDestinations = () => {
            collabApi.channels().then((r: any) => ((channels = (unwrap(r) ?? []).filter((c: Collab.Channel) => c.kind == "channel")), m.redraw())).catch(() => {});
            collabApi.people().then((r: any) => ((people = unwrap(r) ?? []), m.redraw())).catch(() => {});
        },
        openForm = (t?: Task) => {
            editing = t;
            if (t) {
                Object.assign(form, {
                    name: t.name,
                    question: t.question,
                    productId: t.productId,
                    kind: t.kind,
                    frequency: t.frequency,
                    weekday: t.weekday,
                    day: t.day,
                    time: `${pad(t.hour)}:${pad(t.minute)}`,
                    timeZone: t.timeZone,
                    conditionOp: t.conditionOp ?? ">",
                    conditionValue: t.conditionValue == undefined ? "" : String(t.conditionValue),
                    checkEvery: t.checkEvery,
                    destKind: t.destKind,
                    channelId: t.channelId ?? "",
                    personId: t.personId == undefined ? "" : String(t.personId),
                });
            }
            error = notice = "";
            view = "form";
            loadDestinations();
        },
        body = () => {
            const [hour, minute] = form.time.split(":").map((x) => Number(x));
            return {
                name: form.name.trim() || undefined,
                question: form.question.trim(),
                productId: form.productId,
                kind: form.kind,
                frequency: form.frequency,
                weekday: form.weekday,
                day: form.day,
                hour,
                minute,
                timeZone: form.timeZone.trim() || zone,
                conditionOp: form.conditionOp,
                conditionValue: form.conditionValue.trim() == "" ? undefined : form.conditionValue.trim(),
                checkEvery: form.checkEvery,
                destKind: form.destKind,
                channelId: form.destKind == "channel" ? form.channelId || undefined : undefined,
                personId: form.destKind != "channel" && form.personId ? Number(form.personId) : undefined,
            };
        },
        save = (e: Event) => {
            e.preventDefault();
            if (busy) return;
            busy = "save";
            error = "";
            $U.http
                .query({
                    method: editing ? "PUT" : "POST",
                    url: editing ? url($V.api.endpoints.pulseiq.scheduledTask, editing.key) : $V.api.endpoints.pulseiq.scheduledTasks,
                    background: true,
                    body: body(),
                } as any)
                .then(() => {
                    view = "list";
                    editing = undefined;
                    say($L.l6833);
                    return load();
                })
                .catch(fail)
                .finally(() => ((busy = ""), m.redraw()));
        },
        act = (t: Task, what: "run" | "pause" | "resume" | "delete") => {
            if (busy) return;
            if (what == "delete" && !confirm($L.l6831)) return;
            busy = t.key + what;
            error = notice = "";
            const ep = $V.api.endpoints.pulseiq;
            $U.http
                .query({
                    method: what == "delete" ? "DELETE" : "POST",
                    url: url(what == "run" ? ep.scheduledTaskRun : what == "pause" ? ep.scheduledTaskPause : what == "resume" ? ep.scheduledTaskResume : ep.scheduledTask, t.key),
                    background: true,
                } as any)
                .then((r: any) => {
                    if (what == "run") {
                        const run = unwrap(r) as Run;
                        say(run.status == "delivered" ? run.delivery ?? "" : run.error ?? run.delivery ?? run.status);
                    } else say(what == "delete" ? "" : t.name);
                    return load();
                })
                .catch(fail)
                .finally(() => ((busy = ""), m.redraw()));
        },
        openHistory = (t: Task) => {
            current = t;
            picked = [];
            view = "history";
            error = notice = "";
            loadRuns(t);
        },
        pick = (key: string) => (picked = picked.includes(key) ? picked.filter((k) => k != key) : [...picked.slice(-1), key]);
    load();
    if (attrs.draft) loadDestinations();

    /* ------------------------------------------------------------ pieces */

    const field = (label: string, control: m.Children, hint?: string) => (
        <label data-field>
            <span>{label}</span>
            {control}
            {hint && <small>{hint}</small>}
        </label>
    );

    const answerCell = (r: Run) => (
        <div data-run-answer>
            {r.value != undefined && (
                <p>
                    {$L.l6830}: <b>{r.value}</b>
                    {r.met != undefined && <> · {r.met ? "✓" : "✗"}</>}
                </p>
            )}
            {r.answer && <p data-text>{r.answer}</p>}
            {r.columns?.length && r.rows?.length ? (
                <table>
                    <thead>
                        <tr>{r.columns.map((c) => <th scope="col">{c}</th>)}</tr>
                    </thead>
                    <tbody>
                        {r.rows.slice(0, 10).map((row) => (
                            <tr>{row.map((c) => <td>{c}</td>)}</tr>
                        ))}
                    </tbody>
                </table>
            ) : null}
            {r.sql && (
                <details>
                    <summary>{$L.l6828}</summary>
                    <pre>{r.sql}</pre>
                </details>
            )}
            {r.error && <p data-run-error>{r.error}</p>}
        </div>
    );

    const listView = () => (
        <section>
            {!tasks ? (
                <div class="vp:skeleton vp:h-24" role="status" aria-label={$L.l6838} />
            ) : !tasks.length ? (
                <p data-empty>{$L.l6822}</p>
            ) : (
                <ul data-task-list>
                    {tasks.map((t) => (
                        <li data-task={t.key} data-paused={t.paused ? "true" : "false"}>
                            <div data-task-head>
                                <b>{t.name}</b>
                                <span data-status data-state={t.status}>
                                    {t.status}
                                </span>
                            </div>
                            <p data-question>{t.question}</p>
                            <dl>
                                <div>
                                    <dt>{$L.l6791}</dt>
                                    <dd>{t.cadence}</dd>
                                </div>
                                <div>
                                    <dt>{$L.l6820}</dt>
                                    <dd>{t.paused ? "–" : when(t.nextAt)}</dd>
                                </div>
                                <div>
                                    <dt>{$L.l6839}</dt>
                                    <dd>{t.destName}</dd>
                                </div>
                            </dl>
                            {(t.pausedReason || t.lastError) && <p data-run-error>{t.paused ? t.pausedReason : t.lastError}</p>}
                            <div data-task-actions>
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={!!busy} onclick={() => act(t, "run")}>
                                    <i class={busy == t.key + "run" ? "vp:loading vp:loading-spinner vp:loading-xs" : "vp:i-[hugeicons--play]"} />
                                    {busy == t.key + "run" ? $L.l6832 : $L.l6814}
                                </button>
                                <button type="button" class="vp:btn vp:btn-sm" disabled={!!busy} onclick={() => act(t, t.paused ? "resume" : "pause")}>
                                    {t.paused ? $L.l6816 : $L.l6815}
                                </button>
                                <button type="button" class="vp:btn vp:btn-sm" disabled={!!busy} onclick={() => openForm(t)}>
                                    {$L.l6817}
                                </button>
                                <button type="button" class="vp:btn vp:btn-sm" onclick={() => openHistory(t)}>
                                    {$L.l6819}
                                </button>
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" disabled={!!busy} onclick={() => act(t, "delete")}>
                                    {$L.l6818}
                                </button>
                            </div>
                        </li>
                    ))}
                </ul>
            )}
        </section>
    );

    const formView = () => (
        <form onsubmit={save} novalidate>
            <fieldset disabled={!!busy}>
                {field($L.l6789, <input class="vp:input vp:w-full" value={form.name} maxlength={80} oninput={(e: InputEvent) => (form.name = (e.target as HTMLInputElement).value)} />)}
                {field(
                    $L.l6790,
                    <textarea class="vp:textarea vp:w-full" rows={2} required value={form.question} maxlength={1000} oninput={(e: InputEvent) => (form.question = (e.target as HTMLTextAreaElement).value)} />,
                )}

                <div role="radiogroup" aria-label={$L.l6791} data-choice>
                    {(["schedule", "condition"] as const).map((k) => (
                        <label>
                            <input type="radio" name="kind" class="vp:radio vp:radio-sm" checked={form.kind == k} onchange={() => (form.kind = k)} />
                            <span>{k == "schedule" ? $L.l6792 : $L.l6793}</span>
                        </label>
                    ))}
                </div>

                {form.kind == "schedule" ? (
                    <div data-row>
                        {field(
                            $L.l6791,
                            <select class="vp:select" value={form.frequency} onchange={(e: Event) => (form.frequency = (e.target as HTMLSelectElement).value as Task["frequency"])}>
                                <option value="daily" selected={form.frequency == "daily"}>{$L.l6794}</option>
                                <option value="weekly" selected={form.frequency == "weekly"}>{$L.l6795}</option>
                                <option value="monthly" selected={form.frequency == "monthly"}>{$L.l6796}</option>
                            </select>,
                        )}
                        {form.frequency == "weekly" &&
                            field(
                                $L.l6797,
                                <select class="vp:select" onchange={(e: Event) => (form.weekday = Number((e.target as HTMLSelectElement).value))}>
                                    {weekdays().map((d, i) => (
                                        <option value={i} selected={form.weekday == i}>{d}</option>
                                    ))}
                                </select>,
                            )}
                        {form.frequency == "monthly" &&
                            field(
                                $L.l6798,
                                <input type="number" class="vp:input" min="1" max="28" value={form.day} oninput={(e: InputEvent) => (form.day = Number((e.target as HTMLInputElement).value))} />,
                            )}
                    </div>
                ) : (
                    <div data-row>
                        {field(
                            $L.l6801,
                            <select class="vp:select" onchange={(e: Event) => (form.conditionOp = (e.target as HTMLSelectElement).value)}>
                                {[">", ">=", "<", "<=", "="].map((o) => (
                                    <option value={o} selected={form.conditionOp == o}>{o}</option>
                                ))}
                            </select>,
                        )}
                        {field(
                            $L.l6802,
                            <input class="vp:input" inputmode="decimal" value={form.conditionValue} oninput={(e: InputEvent) => (form.conditionValue = (e.target as HTMLInputElement).value)} />,
                        )}
                        {field(
                            $L.l6803,
                            <select class="vp:select" onchange={(e: Event) => (form.checkEvery = (e.target as HTMLSelectElement).value as Task["checkEvery"])}>
                                <option value="hourly" selected={form.checkEvery == "hourly"}>{$L.l6804}</option>
                                <option value="daily" selected={form.checkEvery == "daily"}>{$L.l6805}</option>
                            </select>,
                        )}
                    </div>
                )}
                {(form.kind == "schedule" || form.checkEvery == "daily") && (
                    <div data-row>
                        {field($L.l6799, <input type="time" class="vp:input" required value={form.time} oninput={(e: InputEvent) => (form.time = (e.target as HTMLInputElement).value)} />)}
                        {field($L.l6800, <input class="vp:input" value={form.timeZone} oninput={(e: InputEvent) => (form.timeZone = (e.target as HTMLInputElement).value)} />)}
                    </div>
                )}

                <div data-row>
                    {field(
                        $L.l6806,
                        <select class="vp:select" onchange={(e: Event) => (form.destKind = (e.target as HTMLSelectElement).value as Task["destKind"])}>
                            <option value="channel" selected={form.destKind == "channel"}>{$L.l6807}</option>
                            <option value="dm" selected={form.destKind == "dm"}>{$L.l6808}</option>
                            <option value="email" selected={form.destKind == "email"}>{$L.l6809}</option>
                        </select>,
                    )}
                    {form.destKind == "channel"
                        ? field(
                              $L.l6810,
                              <select class="vp:select" onchange={(e: Event) => (form.channelId = (e.target as HTMLSelectElement).value)}>
                                  <option value="">{$L.l6812}</option>
                                  {channels.map((c) => (
                                      <option value={c.id} selected={form.channelId == c.id}>#{c.name}</option>
                                  ))}
                              </select>,
                          )
                        : field(
                              $L.l6811,
                              <select class="vp:select" onchange={(e: Event) => (form.personId = (e.target as HTMLSelectElement).value)}>
                                  <option value="">{$L.l6812}</option>
                                  {people.map((p) => (
                                      <option value={String(p.id)} selected={form.personId == String(p.id)}>{p.name}</option>
                                  ))}
                              </select>,
                          )}
                </div>
            </fieldset>
            <footer>
                <button type="button" class="vp:btn vp:btn-ghost" onclick={() => (attrs.draft && !tasks?.length ? $U.dialog.close(attrs) : ((view = "list"), (error = "")))}>
                    {$L.l6823}
                </button>
                <button type="submit" class="vp:btn vp:btn-primary" disabled={!!busy}>
                    <i class={busy == "save" ? "vp:loading vp:loading-spinner vp:loading-xs" : "vp:i-[hugeicons--calendar-02]"} />
                    {$L.l6813}
                </button>
            </footer>
        </form>
    );

    const historyView = () => {
        const [a, b] = picked.map((k) => runs?.find((r) => r._key == k)).filter(Boolean) as Array<Run>;
        return (
            <section>
                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => ((view = "list"), load())}>
                    <i class="vp:i-[hugeicons--arrow-left-02]" /> {$L.l6823}
                </button>
                <h4>{current?.name}</h4>
                {!runs ? (
                    <div class="vp:skeleton vp:h-24" role="status" aria-label={$L.l6838} />
                ) : !runs.length ? (
                    <p data-empty>{$L.l6826}</p>
                ) : (
                    <>
                        <p data-hint>{$L.l6825}</p>
                        <ul data-run-list>
                            {runs.map((r, i) => (
                                <li data-run={r._key} data-status={r.status}>
                                    <label>
                                        <input
                                            type="checkbox"
                                            class="vp:checkbox vp:checkbox-sm"
                                            aria-label={$L.l6841.replace("%n%", String(runs!.length - i))}
                                            checked={picked.includes(r._key)}
                                            onchange={() => pick(r._key)}
                                        />
                                        <span data-when>{when(r.at)}</span>
                                    </label>
                                    <span data-trigger>{triggerName(r.trigger)}</span>
                                    <span data-run-status>{r.status}</span>
                                    {r.delivery && <small data-delivery>{$L.l6829}: {r.delivery}</small>}
                                    {picked.length < 2 && answerCell(r)}
                                </li>
                            ))}
                        </ul>
                        {a && b && (
                            <div data-compare aria-label={$L.l6824}>
                                {[a, b].map((r) => (
                                    <article>
                                        <h5>{when(r.at)}</h5>
                                        {answerCell(r)}
                                    </article>
                                ))}
                            </div>
                        )}
                    </>
                )}
            </section>
        );
    };

    return {
        view: () => (
            <article class="ScheduledTasks">
                <header>
                    <div>
                        <h3 class="vp:sh-text-gradient-linear vp:text-xl">{view == "form" ? (editing ? $L.l6817 : $L.l6788) : $L.l6787}</h3>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                {/* errors and status are announced to a screen reader */}
                <div role="alert" data-error>{error}</div>
                <div role="status" aria-live="polite" data-notice>{notice}</div>
                {view == "list" ? listView() : view == "form" ? formView() : historyView()}
            </article>
        ),
    };
};
