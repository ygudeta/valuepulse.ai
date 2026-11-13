import { $L } from "@core/locales";
import m from "mithril";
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
        if (["cards", "buttons", "list"].includes(chunks[i]?.type)) cut = i;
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

export const ConversationList: m.ClosureComponent<ConversationList> = () => {
    const colorStore = { stop: 0, why: "conv?" };
    return {
        view: ({ attrs: { list, size, action, asking, className = "" } }) =>
            !!list?.length && (
                <ul data-conversation-size={size} class={`ConversationList ${className}`.trim()}>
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
                                {
                                    // the answer first: its headline, then the summary and chart
                                    type == "response" && context?.basis?.metric && [m(AnswerTitle, { context }), m(KeyFigures, { context })]
                                }
                                {
                                    // the answer, then its actions (rate, copy, download, benchmark), then the follow-ups
                                    (type == "response" || type == "error") &&
                                        (() => {
                                            const chunks = (conversation as any).chunks ?? [],
                                                cut = type == "response" && context?.productId ? followUpsFrom(chunks) : chunks.length;
                                            return [
                                                m(ResponseChunks, { chunks: chunks.slice(0, cut), action, colorStore }),
                                                type == "response" &&
                                                    context?.productId &&
                                                    m(AnswerActions, { question: questionBefore(list, index), conversation, context }),
                                                cut < chunks.length && m(ResponseChunks, { chunks: chunks.slice(cut), action, colorStore }),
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
