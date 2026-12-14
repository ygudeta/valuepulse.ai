import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";

type Link = { threadId: string; answerId?: string } | null;
type Insights = {
    days: number;
    totals: { questions: number; noData: number; lowConfidence: number; thumbsDown: number };
    topQuestions: Array<{ question: string; count: number; previous: number; trend: "new" | "up" | "down" | "steady"; link: Link }>;
    needsAttention: Array<{ question: string; reason: string; count: number; link: Link }>;
    feedback: Array<{ key: string; question: string; comment?: string; status: string; createdAt: string; link: Link }>;
    glossaryGaps: Array<{ term: string; count: number; example: string }>;
    trend: Array<{ date: string; questions: number; problems: number }>;
};

interface ProductAnswerInsights {
    entity: VPTypeProducts.CompoundLight;
    dialog: VPTypeApp.DialogAttributes;
}

/** A thread opens in the PulseIQ page (a link only exists when the reader may open it). */
const threadHref = (l: NonNullable<Link>) => `/?thread=${encodeURIComponent(l.threadId)}`;

/** Trend and status are words as well as symbols (never colour only). */
const trendLabel = (t: string) => ({ new: $L.l13111, up: $L.l13112, down: $L.l13113, steady: $L.l13114 })[t] ?? t;
const trendIcon = (t: string) => ({ new: "✦", up: "▲", down: "▼", steady: "■" })[t] ?? "";
const reasonLabel = (r: string) => (r == "empty_result" ? $L.l13119 : $L.l13120);

/**
 * What people ask about this data product and where answers fell short: top questions with their trend, no-data and
 * low-confidence answers, thumbs-down feedback with comments, and words the glossary lacks (with an Add to glossary
 * draft that saves nothing until it is confirmed). Counts never show who asked.
 */
export const ProductAnswerInsights: m.ClosureComponent<ProductAnswerInsights> = ({ attrs }) => {
    const productId = attrs.entity.id;
    let days = 30,
        data: Insights | undefined,
        failed = false,
        draft: { term: string; text: string } | null = null,
        saving = false;
    const canEditGlossary = () => $U.auth.can($A.permissions.productGlossaryUpdate, $A.scopes.products),
        load = () => {
            data = undefined;
            failed = false;
            $U.http
                .query({ url: $V.api.endpoints.pulseiq.insights, params: { productId, days }, background: true } as any)
                .then((r: any) => (data = (r?.data ?? r) as Insights))
                .catch(() => (failed = true))
                .finally(() => m.redraw());
        },
        openDraft = (g: { term: string; example: string }) =>
            (draft = { term: g.term, text: `**${g.term.charAt(0).toUpperCase()}${g.term.slice(1)}**: \n\n_${$L.l13125.replace("%q%", g.example)}_` }),
        /** The existing glossary path: read the current text, add the confirmed entry, save the whole glossary. */
        confirm = async () => {
            if (!draft || !draft.text.trim()) return;
            saving = true;
            try {
                const current: any = await $U.http.query({ url: $V.api.endpoints.products.glossary, params: { id: productId }, background: true } as any);
                const content = String((current?.data ?? current)?.content ?? "");
                await $U.http.query({
                    method: "PUT",
                    url: $V.api.endpoints.products.glossary,
                    params: { id: productId },
                    body: { content: `${content}${content.trim() ? "\n\n" : ""}${draft.text.trim()}` },
                    background: true,
                } as any);
                $U.toast.open({ type: "success", message: $L.l13126 });
                const done = draft.term;
                draft = null;
                if (data) data.glossaryGaps = data.glossaryGaps.filter((g) => g.term != done);
            } catch {
                $U.toast.open({ type: "warning", message: $L.l13128 });
            } finally {
                saving = false;
                m.redraw();
            }
        },
        linkTo = (l: Link, answer: boolean) =>
            l && (
                <a class="vp:btn vp:btn-xs vp:btn-ghost" href={threadHref(l)} target="_blank" rel="noopener">
                    {answer && l.answerId ? $L.l13108 : $L.l13109}
                </a>
            );
    load();
    return {
        view: () => {
            const d = data;
            const max = Math.max(1, ...(d?.trend.map((p) => p.questions) ?? [1]));
            return (
                <div class="ProductAnswerInsights" data-answer-insights>
                    <p data-insights-intro>{$L.l13101}</p>
                    <div class="vp:join" role="group" aria-label={$L.l13130} data-insights-period>
                        {[7, 30, 90].map((n) => (
                            <button
                                type="button"
                                class="vp:join-item vp:btn vp:btn-sm"
                                aria-pressed={days == n ? "true" : "false"}
                                onclick={() => ((days = n), load())}
                            >
                                {$L.l13107.replace("%n%", String(n))}
                            </button>
                        ))}
                    </div>
                    {failed ? (
                        <p role="alert" data-insights-error>
                            {$L.l13128}
                        </p>
                    ) : !d ? (
                        <div class="vp:skeleton vp:h-40" />
                    ) : (
                        <>
                            <ul data-insights-totals>
                                <li>
                                    <b>{d.totals.questions}</b> {$L.l13129}
                                </li>
                                <li>
                                    <b>{d.totals.noData}</b> {$L.l13119}
                                </li>
                                <li>
                                    <b>{d.totals.lowConfidence}</b> {$L.l13120}
                                </li>
                                <li>
                                    <b>{d.totals.thumbsDown}</b> {$L.l13104}
                                </li>
                            </ul>

                            <section aria-labelledby="ins-top">
                                <h4 id="ins-top">{$L.l13102}</h4>
                                {!d.topQuestions.length ? (
                                    <p data-insights-empty>{$L.l13115}</p>
                                ) : (
                                    <ul data-insights-list="top">
                                        {d.topQuestions.map((q) => (
                                            <li>
                                                <span>
                                                    <b>{q.question}</b>
                                                    <small>
                                                        {$L.l13121.replace("%n%", String(q.count))} ·{" "}
                                                        <span data-trend={q.trend}>
                                                            <span aria-hidden="true">{trendIcon(q.trend)} </span>
                                                            {trendLabel(q.trend)}
                                                        </span>
                                                    </small>
                                                </span>
                                                {linkTo(q.link, true)}
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </section>

                            <section aria-labelledby="ins-attention">
                                <h4 id="ins-attention">{$L.l13103}</h4>
                                {!d.needsAttention.length ? (
                                    <p data-insights-empty>{$L.l13116}</p>
                                ) : (
                                    <ul data-insights-list="attention">
                                        {d.needsAttention.map((a) => (
                                            <li>
                                                <span>
                                                    <b>{a.question}</b>
                                                    <small>
                                                        {reasonLabel(a.reason)} · {$L.l13121.replace("%n%", String(a.count))}
                                                    </small>
                                                </span>
                                                {linkTo(a.link, true)}
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </section>

                            <section aria-labelledby="ins-feedback">
                                <h4 id="ins-feedback">{$L.l13104}</h4>
                                {!d.feedback.length ? (
                                    <p data-insights-empty>{$L.l13117}</p>
                                ) : (
                                    <ul data-insights-list="feedback">
                                        {d.feedback.map((f) => (
                                            <li>
                                                <span>
                                                    <b>{f.question}</b>
                                                    {f.comment && <q>{f.comment}</q>}
                                                    <small>
                                                        {f.status == "reviewed" ? $L.l1824 : $L.l13127} · {new Date(f.createdAt).toLocaleDateString()}
                                                    </small>
                                                </span>
                                                {linkTo(f.link, true)}
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </section>

                            <section aria-labelledby="ins-glossary">
                                <h4 id="ins-glossary">{$L.l13105}</h4>
                                {!d.glossaryGaps.length ? (
                                    <p data-insights-empty>{$L.l13118}</p>
                                ) : (
                                    <ul data-insights-list="glossary">
                                        {d.glossaryGaps.map((g) => (
                                            <li>
                                                <span>
                                                    <b>{g.term}</b>
                                                    <small>
                                                        {$L.l13121.replace("%n%", String(g.count))} · {$L.l13125.replace("%q%", g.example)}
                                                    </small>
                                                </span>
                                                {canEditGlossary() && (
                                                    <button type="button" class="vp:btn vp:btn-xs vp:btn-primary" data-add-glossary onclick={() => openDraft(g)}>
                                                        {$L.l13110}
                                                    </button>
                                                )}
                                            </li>
                                        ))}
                                    </ul>
                                )}
                                {draft && (
                                    <div data-glossary-draft role="group" aria-labelledby="ins-draft">
                                        <h5 id="ins-draft">{$L.l13122}</h5>
                                        <p>{$L.l13123}</p>
                                        <textarea
                                            class="vp:textarea vp:w-full"
                                            rows={5}
                                            aria-label={$L.l13122}
                                            value={draft.text}
                                            oninput={(e: Event) => draft && (draft.text = (e.target as HTMLTextAreaElement).value)}
                                        />
                                        <div>
                                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (draft = null)}>
                                                {$L.l080}
                                            </button>
                                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-confirm-glossary disabled={saving} onclick={confirm}>
                                                {$L.l13124}
                                            </button>
                                        </div>
                                    </div>
                                )}
                            </section>

                            <section aria-labelledby="ins-trend">
                                <h4 id="ins-trend">{$L.l13106}</h4>
                                <ul data-insights-trend>
                                    {d.trend.map((p) => (
                                        <li title={`${p.date}: ${p.questions} / ${p.problems}`}>
                                            <span data-bar style={{ height: `${Math.max(2, Math.round((p.questions / max) * 40))}px` }} />
                                            <small>
                                                {p.date.slice(5)}: {p.questions} ({p.problems})
                                            </small>
                                        </li>
                                    ))}
                                </ul>
                            </section>
                        </>
                    )}
                </div>
            );
        },
    };
};
