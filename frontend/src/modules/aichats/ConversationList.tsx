import { $L } from "@core/locales";
import m from "mithril";
import { $U } from "@core/utilities";
import { NextSteps } from "@modules/aichats/NextSteps";
import { $V } from "@core/values";
import { CopyText } from "@elements/CopyText";
import { UserProfile } from "@modules/users/UserProfile";
import { ThoughtBox } from "@modules/aichats/ThoughtBox";
import { ResponseChunks } from "@modules/aichats/ResponseChunks";
import { BIBuildTrace } from "@modules/bi/BIBuildTrace";
import { answerContextOf, answerTrace, AnswerTitle, KeyFigures } from "@modules/aichats/AnswerContext";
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
            const div = document.createElement("div");
            div.innerHTML = list[i].html ?? "";
            return (div.textContent ?? "").trim();
        }
    return "";
};

const routeIcon: Record<string, string> = {
    product: "vp:i-[mdi--basket-unfill]",
    enterprise: "vp:i-[hugeicons--building-06]",
    web: "vp:i-[hugeicons--globe-02]",
    connectors: "vp:i-[hugeicons--plug-socket]",
};
/** where PulseIQ's supervisor sent the question: one agent (routed) or several at once (broadcast) */
const RouteChips: m.Component<{ route: NonNullable<VPTypeAIChats.Response["route"]> }> = {
    view: ({ attrs: { route } }) => (
        <div data-answer-route title={route.reason || undefined}>
            <small>{route.targets.length > 1 ? $L.l2823 : $L.l2824}</small>
            {route.targets.map((t) => (
                <span data-route-target={t}>
                    <i class={routeIcon[t]} />
                    {t == "product" ? route.product?.name || $L.l2825 : t == "enterprise" ? $L.l2826 : t == "connectors" ? "Your apps" : $L.l2827}
                </span>
            ))}
            {route.reason && <em>{route.reason}</em>}
        </div>
    ),
};

/**
 * Enterprise search cards: a product or table opens its drawer, a dashboard, saved query or file opens its page, and
 * the overview counts jump to their section.
 */
const openResult = async (event: MouseEvent) => {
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

export const ConversationList: m.ClosureComponent<ConversationList> = () => {
    const colorStore = { stop: 0, why: "conv?" };
    return {
        view: ({ attrs: { list, size, action, asking, className = "" } }) =>
            !!list?.length && (
                <ul data-conversation-size={size} class={`ConversationList ${className}`.trim()} onclick={openResult}>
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
                                                {m.trust(conversation.html)}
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
                                    /** Response or Error */
                                    // a saved thread has no thought step: the reasoning sits above the answer
                                    type == "response" &&
                                        trace &&
                                        (list[index - 1] as any)?.type != "thought" &&
                                        m(BIBuildTrace, { trace, heading: $L.l1797, collapsed: true })
                                }
                                {type == "response" && (conversation as VPTypeAIChats.Response).route?.targets?.length && m(RouteChips, { route: (conversation as VPTypeAIChats.Response).route! })}
                                {
                                    // the answer first: its headline, then the summary and chart
                                    type == "response" && context?.basis?.metric && [m(AnswerTitle, { context }), m(KeyFigures, { context })]
                                }
                                {
                                    // the answer, then its actions (rate, copy, download, benchmark), then the follow-ups
                                    (type == "response" || type == "error") &&
                                        (() => {
                                            const chunks = (conversation as any).chunks ?? [],
                                                cut = type == "response" ? followUpsFrom(chunks) : chunks.length;
                                            return [
                                                m(ResponseChunks, { chunks: chunks.slice(0, cut), action, colorStore }),
                                                type == "response" &&
                                                    context?.productId &&
                                                    m(AnswerActions, { question: questionBefore(list, index), conversation, context }),
                                                cut < chunks.length && m(NextSteps, { chunks: chunks.slice(cut), action }),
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
