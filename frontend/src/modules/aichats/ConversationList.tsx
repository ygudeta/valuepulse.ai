import { $L } from "@core/locales";
import m from "mithril";
import { literalMarkup, modelHtml } from "@core/html";
import { $U } from "@core/utilities";
import { NextSteps } from "@modules/aichats/NextSteps";
import { $V } from "@core/values";
import { CopyText } from "@elements/CopyText";
import { UserProfile } from "@modules/users/UserProfile";
import { ThoughtBox } from "@modules/aichats/ThoughtBox";
import { ResponseChunks } from "@modules/aichats/ResponseChunks";
import { KpiError, KpiSkeleton } from "@elements/KpiStates";
import { BIBuildTrace } from "@modules/bi/BIBuildTrace";
import { answerContextOf, answerTrace, AnswerTitle, KeyFigures, certifiedSources } from "@modules/aichats/AnswerContext";
import { AnswerActions } from "@modules/aichats/AnswerActions";

interface ConversationList {
    list?: VPTypeAIChats.Conversations;
    action?: VPTypeAIChats.ResponseAction;
    asking?: boolean;
    size?: "small";
    className?: string;
}

/** Where an answer's follow-up suggestions start (the cards, quick filters and related questions at its end). */
const followUpsFrom = (chunks: Array<any>) => {
    let cut = chunks.length;
    for (let i = chunks.length - 1; i >= 0; i--) {
        // suggestions only: their items ask a follow-up question (a list of source links is part of the answer)
        const c = chunks[i],
            // html and markdown chunks carry text, not a list
            follows = Array.isArray(c?.data) && c.data.length > 0 && (c.data as Array<any>).every((d) => ["follow", "followup"].includes(d?.action?.type));
        if (["cards", "buttons", "list"].includes(c?.type) && follows) cut = i;
        else break;
    }
    return cut;
};

/** The question an answer replies to: the nearest prompt before it. */
const questionBefore = (list: Array<any>, index: number) => {
    for (let i = index - 1; i >= 0; i--)
        if (list[i]?.type == "prompt") {
            const div = document.createElement("template").content.appendChild(document.createElement("div"));
            div.innerHTML = literalMarkup(list[i].html ?? "");
            return (div.textContent ?? "").trim();
        }
    return "";
};

const routeIcon: Record<string, string> = {
    product: "vp:i-[mdi--basket-unfill]",
    enterprise: "vp:i-[hugeicons--building-06]",
    web: "vp:i-[hugeicons--globe-02]",
    connectors: "vp:i-[hugeicons--plug-socket]",
    decisions: "vp:i-[hugeicons--ai-magic]",
    general: "vp:i-[hugeicons--bulb]",
};
/** One name per source, the same as the answer's section headings: Your data, Files & knowledge, The web, Your apps. */
const routeLabel = (t: string, route: NonNullable<VPTypeAIChats.Response["route"]>) =>
    t == "product"
        ? // one product answering alone: its name says more than "Your data"
          route.targets.length == 1 && route.product?.name
            ? route.product.name
            : $L.l6700
        : t == "enterprise"
          ? $L.l6701
          : t == "connectors"
            ? $L.l6603
            : t == "decisions"
              ? $L.l6604
              : t == "general"
                ? $L.l6714
                : $L.l6702;
/**
 * Where PulseIQ's supervisor sent the question: one agent (routed) or several at once (broadcast). Sources the fan-out
 * skipped follow as quiet chips; clicking one asks just that source (a follow-up that adds its section).
 */
const RouteChips: m.Component<{ route: NonNullable<VPTypeAIChats.Response["route"]>; empty?: Array<string>; action?: (a: any) => void }> = {
    view: ({ attrs: { route, empty = [], action } }) => (
        <div data-answer-route title={route.reason || undefined}>
            <small>{route.targets.length > 1 ? $L.l2823 : $L.l2824}</small>
            {route.targets.map((t) => {
                // asked, found nothing: a dimmed chip that says so (no empty section below)
                const none = route.empty?.includes(t) || empty.includes(t);
                return (
                    <span data-route-target={t} data-route-empty={none ? "true" : undefined} title={t == "product" && route.product?.name ? route.product.name : undefined}>
                        <i class={routeIcon[t] ?? "vp:i-[hugeicons--ai-magic]"} />
                        {routeLabel(t, route)}
                        {none && <small>· {$L.l6601}</small>}
                    </span>
                );
            })}
            {route.reason && <em>{route.reason}</em>}
            {!!route.skipped?.length && <small data-route-skip>{$L.l6600}</small>}
            {route.skipped?.map((s) => (
                <button
                    type="button"
                    data-route-skipped={s.target}
                    title={`${s.reason}. ${$L.l6602}`}
                    onclick={() => action?.({ type: "followup", prompt: s.prompt, reference: s.prompt })}
                >
                    <i class={routeIcon[s.target] ?? "vp:i-[hugeicons--search-01]"} />
                    {s.target == "product" ? $L.l6700 : routeLabel(s.target, route)}
                </button>
            ))}
        </div>
    ),
};

/**
 * A reopened chat has no live thinking: what PulseIQ searched for (catalog / documents and the web) as quiet lines
 * under the reasoning, and the rest of its steps folded.
 */
const RouteSteps: m.Component<{ route: NonNullable<VPTypeAIChats.Response["route"]> }> = {
    view: ({ attrs: { route } }) => {
        const lines = [
                route.searchedFor && { icon: "vp:i-[hugeicons--search-01]", label: $L.l6783, text: route.searchedFor },
                route.webQuestion && { icon: routeIcon.web, label: $L.l6784, text: route.webQuestion },
            ].filter(Boolean) as Array<{ icon: string; label: string; text: string }>,
            // the searching lines already say these
            steps = (route.steps ?? []).filter((t) => typeof t == "string" && t.trim() && !lines.some((l) => t.includes(l.text)));
        if (!lines.length && !steps.length) return null;
        return (
            <div data-route-steps>
                {lines.map((l) => (
                    <p>
                        <i class={l.icon} />
                        <span>
                            {l.label} <b>{l.text}</b>
                        </span>
                    </p>
                ))}
                {!!steps.length && (
                    <details>
                        <summary>{$L.l6785.replace("%n%", String(steps.length))}</summary>
                        <ol>
                            {steps.map((t) => (
                                <li>{t}</li>
                            ))}
                        </ol>
                    </details>
                )}
            </div>
        );
    },
};

/* ---------------------------------------------------------------- combined (several sources) answers */

/** The section a chunk opens ("data", "web", "knowledge", "together"), when it is a section heading. */
const sectionOf = (c: any): string | undefined =>
    c?.type == "html" && typeof c.data == "string" ? /<h4 data-answer-part[^>]*data-section="([a-z]+)"/.exec(c.data)?.[1] : undefined;
const targetOf = (c: any): string | undefined => (typeof c?.data == "string" ? /<h4 data-answer-part[^>]*data-target="([a-z]+)"/.exec(c.data)?.[1] : undefined);
const htmlHas = (c: any, attr: string) => c?.type == "html" && typeof c.data == "string" && c.data.includes(attr);

/** Expanded "Files & knowledge" lists, by answer. */
const expandedHits = new Set<string>();
const compacted = new WeakMap<object, { open: boolean; chunk: any }>();
const HITS = 5;
/**
 * In a combined answer the catalog search is one source among several: its top hits as a short linked list (title,
 * kind), not the full search page with counts and cards. More than five fold under "Show more".
 */
const compactHits = (chunk: any, key: string) => {
    const open = expandedHits.has(key),
        known = compacted.get(chunk);
    if (known && known.open == open) return known.chunk;
    const t = document.createElement("template");
    t.innerHTML = chunk.data;
    const groups = [...t.content.querySelectorAll("[data-search-group]")].map((g) => [...g.querySelectorAll("li[data-kind]")]);
    // a few of each kind first (products, dashboards, KPIs, tables, concepts, files), then the rest in order
    const hits: Array<Element> = [];
    for (let round = 0; hits.length < groups.flat().length; round++)
        groups.forEach((g) => g[round] && hits.push(g[round]));
    if (!hits.length) return chunk;
    const list = document.createElement("ul");
    // the cards' kind icons and colours, in a list's layout
    list.setAttribute("data-result-cards", "");
    list.setAttribute("data-result-list", "");
    hits.forEach((li, i) => {
        li.querySelectorAll("[data-result-snippet], [data-result-matches]").forEach((x) => x.remove());
        if (i >= HITS && !open) li.setAttribute("hidden", "");
        list.append(li);
    });
    const box = document.createElement("div");
    box.setAttribute("data-search-results", "");
    box.setAttribute("data-compact", "");
    box.append(list);
    if (hits.length > HITS) {
        const more = document.createElement("button");
        more.type = "button";
        more.setAttribute("data-show-more", key);
        more.textContent = open ? $L.l6704 : $L.l6703.replace("%n%", String(hits.length - HITS));
        box.append(more);
    }
    const out = { ...chunk, data: box.outerHTML };
    compacted.set(chunk, { open, chunk: out });
    return out;
};

/** The search overview's count reads "1 results" in answers the server wrote before it said "1 result". */
const singularResults = (c: any) =>
    c?.type == "html" && typeof c.data == "string" && c.data.includes("data-search-overview") && /<span>1 results /.test(c.data)
        ? (singular.get(c) ?? (singular.set(c, { ...c, data: c.data.replace(/<span>1 results /, "<span>1 result ") }), singular.get(c)))
        : c;
const singular = new WeakMap<object, any>();

/** Converted synthesis chunks, by original (the same object each redraw). */
const cited = new WeakMap<object, any>();
const escapeHtml = (s: string) => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
/**
 * "Putting it together" cites its sources as "[Web]" / "[Acme Air Operations 360]" / "[Files & knowledge]". Until the
 * server sends structured references, each known marker becomes the same source pill the web answer uses; clicking one
 * jumps to that source's section. Unknown brackets are left as written.
 */
const citeSources = (text: string, productName?: string) => {
    const known = (label: string): { jump: string; icon: string; name: string } | undefined => {
        const l = label.trim().replace(/&amp;/g, "&"),
            low = l.toLowerCase();
        if (low == "web" || low == "the web") return { jump: "web", icon: routeIcon.web, name: $L.l6702 };
        if (low == "files & knowledge" || low == "enterprise" || low == "files") return { jump: "enterprise", icon: routeIcon.enterprise, name: $L.l6701 };
        if (low == "your apps") return { jump: "connectors", icon: routeIcon.connectors, name: $L.l6603 };
        if (low == "decisioniq") return { jump: "decisions", icon: routeIcon.decisions, name: $L.l6604 };
        if (low == "your data" || (productName && low == productName.toLowerCase())) return { jump: "data", icon: routeIcon.product, name: productName || $L.l6700 };
        return undefined;
    };
    const pill = (jump: string, name: string) => {
        const icon = jump == "data" ? routeIcon.product : (routeIcon[jump] ?? routeIcon.general);
        return `<a data-cite data-source-jump="${jump}" href="#" title="${escapeHtml(name)}"><i class="${icon}"></i>${escapeHtml(name)}</a>`;
    };
    // the server's structured form, "[Acme Air Operations 360](#source=product)": the pill keeps the label it wrote
    text = text.replace(/\s*\[([^\[\]\n]{1,80})\]\(#source=(\w+)\)([.,;:]?)/g, (_w, label: string, target: string, stop: string) => {
        const t = target == "product" ? "data" : target;
        return `${stop} ${pill(t, label.trim().replace(/&amp;/g, "&"))}`;
    });
    // older answers: "…were canceled [Web]." reads "…were canceled. (The web)": the pill after the sentence, as in the web answer
    return text.replace(/\s*\[([^\[\]\n]{2,80})\](?!\()([.,;:]?)/g, (whole, inner: string, stop: string) => {
        const parts = inner.split(/\s*[;,]\s*/).map(known);
        if (!parts.length || parts.some((p) => !p)) return whole;
        return stop + " " + parts
            .map((p) => pill(p!.jump, p!.name))
            .join("");
    });
};

/**
 * A combined answer laid out as one page: sections in the server's order, a section that found nothing left out (its
 * chip says so), the catalog search as a short list, and where the product's headline and tiles go: inside "Your
 * data", under "From <product>" when several of your sources answered, else right under the heading.
 */
const arrange = (chunks: Array<any>, key: string, productName?: string) => {
    const out: Array<any> = [],
        empty: Array<string> = [];
    let together = false;
    for (let i = 0; i < chunks.length; i++) {
        let c = chunks[i];
        if (sectionOf(c)) together = sectionOf(c) == "together";
        // the synthesis's "[Web]"-style markers as source pills (text chunks only; a structured reference needs nothing)
        else if (["markdown", "html"].includes(c?.type) && typeof c.data == "string" && ((together && c.data.includes("[")) || c.data.includes("](#source=")))
            c = cited.get(c) ?? (cited.set(c, { ...c, data: citeSources(c.data, productName) }), cited.get(c));
        if (sectionOf(c)) {
            let j = i + 1;
            while (j < chunks.length && !sectionOf(chunks[j])) j++;
            const body = chunks.slice(i + 1, j);
            // "Nothing in the data products… matches": no section, a dimmed chip instead
            if (body.every((b) => htmlHas(b, "data-search-empty"))) {
                const t = targetOf(c);
                t && empty.push(t);
                i = j - 1;
                continue;
            }
        }
        out.push(htmlHas(c, "data-search-results") && htmlHas(c, "data-search-group") ? compactHits(c, `${key}:${i}`) : c);
    }
    // where the product's tiles go (none when the server already put them in the section)
    let figuresAt = -1;
    const data = out.findIndex((c) => sectionOf(c) == "data");
    // no "Your data" heading (an older answer): the tiles go just before the first section
    if (data < 0 && !out.some((c) => htmlHas(c, "data-key-figures"))) figuresAt = Math.max(0, out.findIndex(sectionOf));
    if (data >= 0) {
        let end = data + 1;
        while (end < out.length && !sectionOf(out[end])) end++;
        const section = out.slice(data + 1, end);
        if (!section.some((c) => htmlHas(c, "data-key-figures"))) {
            const from = productName ? section.findIndex((c) => htmlHas(c, "data-answer-from") && c.data.includes(productName)) : -1;
            figuresAt = data + 1 + (from >= 0 ? from + 1 : 0);
        }
    }
    return { chunks: out, empty, figuresAt };
};

/**
 * Enterprise search cards: a product or table opens its drawer, a dashboard, saved query or file opens its page, and
 * the overview counts jump to their section.
 */
const openResult = async (event: MouseEvent) => {
    const more = (event.target as Element)?.closest?.("[data-show-more]") as HTMLElement | null;
    if (more) {
        const key = more.dataset.showMore!;
        expandedHits.has(key) ? expandedHits.delete(key) : expandedHits.add(key);
        return;
    }
    // "Add as work card" on an action item of a cited answer: the review form opens; nothing is created until Confirm
    const card = (event.target as Element)?.closest?.("button[data-add-work-card]") as HTMLElement | null;
    if (card) {
        (event as any).redraw = false;
        const d = card.dataset;
        const { openCreateFromAnswer } = await import("@modules/collab/CollabWorkItems");
        await openCreateFromAnswer({ kind: d.cardKind!, sourceId: d.cardSource!, second: d.cardSecond ? Number(d.cardSecond) : null, text: d.cardTitle!, owner: d.cardOwner, due: d.cardDate, cite: d.cardCite });
        return;
    }
    // a synthesis source pill: scroll to that source's section of the same answer
    const cite = (event.target as Element)?.closest?.("a[data-source-jump]") as HTMLAnchorElement | null;
    if (cite) {
        event.preventDefault();
        (event as any).redraw = false;
        const to = cite.dataset.sourceJump!,
            answer = cite.closest("li[data-response]");
        (to == "data"
            ? answer?.querySelector('[data-answer-part][data-section="data"]')
            : answer?.querySelector(`[data-answer-part][data-target="${to}"]`)
        )?.scrollIntoView({ behavior: "smooth", block: "start" });
        return;
    }
    const a = (event.target as Element)?.closest?.("a[data-open], a[data-jump]") as HTMLAnchorElement | null;
    if (!a || event.metaKey || event.ctrlKey) return;
    event.preventDefault();
    (event as any).redraw = false;
    const d = a.dataset;
    if (d.jump) {
        a.closest("li")?.querySelector(`[data-search-group="${d.jump}"]`)?.scrollIntoView({ behavior: "smooth", block: "start" });
        return;
    }
    const entity = { id: d.id, name: d.name } as any;
    if (d.open == "product") {
        const { ProductRecords } = await import("@modules/products/ProductRecords");
        $U.dialog.open(ProductRecords, { entity, tab: (d.tab as any) || "details" });
    } else if (d.open == "repository") {
        const { RepositoryRecords } = await import("@modules/repositories/RepositoryRecords");
        $U.dialog.open(RepositoryRecords, { entity, tab: (d.tab as any) || "details" });
    } else {
        const href = a.getAttribute("href");
        if (href && href != "#") (href.startsWith("http") ? window.open(href, "_blank") : m.route.set(href));
    }
    m.redraw();
};

/** A web story's picture that doesn't load is left out (no broken-image box); errors don't bubble, so this listens in capture. */
const hideBroken = (event: Event) => {
    const img = event.target as HTMLElement;
    if (img?.tagName == "IMG") img.setAttribute("data-broken", "");
};

export const ConversationList: m.ClosureComponent<ConversationList> = () => {
    const colorStore = { stop: 0, why: "conv?" };
    return {
        view: ({ attrs: { list, size, action, asking, className = "" } }) =>
            !!list?.length && (
                <ul
                    data-conversation-size={size}
                    class={`ConversationList ${className}`.trim()}
                    onclick={openResult}
                    oncreate={({ dom }) => dom.addEventListener("error", hideBroken, true)}
                    onupdate={({ dom }) => dom.querySelectorAll<HTMLImageElement>("img[data-thumb]:not([data-broken])").forEach((img) => img.complete && !img.naturalWidth && img.src && img.setAttribute("data-broken", ""))}
                >
                    {list.map((conversation, index) => {
                        const { type } = conversation,
                            isLast = list.length == index + 1,
                            // the answer's own reasoning (PulseBI-style stages), once it has arrived
                            context =
                                type == "thought"
                                    ? answerContextOf(list[index + 1] as any)
                                    : type == "response"
                                      ? answerContextOf(conversation as any)
                                      : undefined,
                            trace = context?.stages?.length ? answerTrace(context) : undefined,
                            thinking = asking && isLast;
                        return (
                            <li {...{ [`data-${type}`]: "" }} data-last={isLast}>
                                {
                                    /** Prompt (not hidden one) */
                                    type == "prompt" && !conversation.hidden && (
                                        <>
                                            {m(UserProfile, {
                                                entity: conversation.owner || $V.user.me,
                                                profile: { text: false },
                                            })}
                                            <div class="vp:chat-bubble">
                                                {m(CopyText, { value: conversation.html })}
                                                {m.trust(modelHtml(conversation.html))}
                                            </div>
                                        </>
                                    )
                                }
                                {
                                    /** Thought */
                                    type == "thought" &&
                                        (trace && !thinking
                                            ? m(BIBuildTrace, { trace, heading: $L.l1797, collapsed: true })
                                            : m(ThoughtBox, {
                                                  thought: conversation,
                                                  thinking,
                                              }))
                                }
                                {
                                    /** "Certified sources only": the mode was on, and which certified items were used (or that none could be) */
                                    !thinking &&
                                        (type == "thought" || (type == "response" && (list[index - 1] as any)?.type != "thought")) &&
                                        certifiedSources(context?.certified)
                                }
                                {
                                    /** The answer is on its way: the same skeleton the dashboard card loads with */
                                    type == "thought" && thinking && (
                                        <div data-answer-loading>
                                            {m(KpiSkeleton)}
                                        </div>
                                    )
                                }
                                {
                                    /** Reasoning of a saved answer */
                                    // a saved thread has no thought step: the reasoning sits above the answer
                                    type == "response" &&
                                        trace &&
                                        (list[index - 1] as any)?.type != "thought" &&
                                        m(BIBuildTrace, { trace, heading: $L.l1797, collapsed: true })
                                }
                                {
                                    /** What the answer searched for: the thought before it is gone or folded into the reasoning
                                     * trace (a plain saved thought still lists its own steps) */
                                    type == "response" &&
                                        !thinking &&
                                        (conversation as VPTypeAIChats.Response).route &&
                                        ((list[index - 1] as any)?.type != "thought" || !!trace) &&
                                        m(RouteSteps, { route: (conversation as VPTypeAIChats.Response).route! })
                                }
                                {
                                    /** Response or Error */
                                    (type == "response" || type == "error") &&
                                        (() => {
                                            const response = conversation as VPTypeAIChats.Response,
                                                route = response.route,
                                                raw = ((conversation as any).chunks ?? []).map(singularResults),
                                                // several sources in one answer: laid out as one page (see arrange)
                                                combined = type == "response" && raw.some(sectionOf),
                                                layout = combined
                                                    ? arrange(raw, String(response.id ?? index), route?.product?.name ?? context?.productName)
                                                    : { chunks: raw, empty: [] as Array<string>, figuresAt: -1 },
                                                chunks = layout.chunks,
                                                cut = type == "response" ? followUpsFrom(chunks) : chunks.length,
                                                answer = chunks.slice(0, cut),
                                                figures = !!context?.basis?.metric,
                                                // the product's headline and tiles: at the top of a single answer, inside "Your data" of a combined one
                                                at = !figures ? -1 : combined ? (layout.figuresAt >= 0 && layout.figuresAt <= cut ? layout.figuresAt : -1) : 0,
                                                headline = route?.headline ?? (conversation as any).headline;
                                            return [
                                                // answered from general knowledge alone: no sources to list
                                                type == "response" &&
                                                    route?.targets?.some((t) => t != "general") &&
                                                    m(RouteChips, { route, empty: layout.empty, action }),
                                                // one headline for the whole combined answer, when the server writes one
                                                combined && headline && <h2 data-answer-title data-combined-title>{headline}</h2>,
                                                at < 0
                                                    ? m(ResponseChunks, { chunks: answer, action, colorStore })
                                                    : [
                                                          at > 0 && m(ResponseChunks, { chunks: answer.slice(0, at), action, colorStore }),
                                                          <div data-answer-figures data-in-section={combined ? "" : undefined}>
                                                              {m(AnswerTitle, { context: context! })}
                                                              {m(KeyFigures, { context: context! })}
                                                          </div>,
                                                          m(ResponseChunks, { chunks: answer.slice(at), action, colorStore }),
                                                      ],
                                                type == "response" &&
                                                    context?.productId &&
                                                    m(AnswerActions, { question: questionBefore(list, index), conversation, context }),
                                                cut < chunks.length && m(NextSteps, { chunks: chunks.slice(cut), action }),
                                                // the latest answer failed: the dashboard card's message and "Try again", which asks again
                                                type == "error" &&
                                                    action &&
                                                    index == list.length - 1 &&
                                                    !!questionBefore(list, index) &&
                                                    m(KpiError, {
                                                        onretry: () => {
                                                            const question = questionBefore(list, index);
                                                            action({ type: "followup", prompt: question, reference: question } as any);
                                                        },
                                                    }),
                                            ];
                                        })()
                                }
                            </li>
                        );
                    })}
                </ul>
            ),
    };
};
