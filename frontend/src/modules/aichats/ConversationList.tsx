import m from "mithril";
import { $V } from "@core/values";
import { CopyText } from "@elements/CopyText";
import { UserProfile } from "@modules/users/UserProfile";
import { ThoughtBox } from "@modules/aichats/ThoughtBox";
import { ResponseChunks } from "@modules/aichats/ResponseChunks";

interface ConversationList {
    list?: VPTypeAIChats.Conversations;
    action?: VPTypeAIChats.ResponseAction;
    asking?: boolean;
    size?: "small";
    className?: string;
}

export const ConversationList: m.ClosureComponent<ConversationList> = () => {
    const colorStore = { stop: 0, why: "conv?" };
    return {
        view: ({ attrs: { list, size, action, asking, className = "" } }) =>
            !!list?.length && (
                <ul data-conversation-size={size} class={`ConversationList ${className}`.trim()}>
                    {list.map((conversation, index) => {
                        const { type } = conversation,
                            isLast = list.length == index + 1;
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
                                        m(ThoughtBox, {
                                            thought: conversation,
                                            thinking: asking && isLast,
                                        })
                                }
                                {
                                    /** Response or Error */
                                    (type == "response" || type == "error") &&
                                        m(ResponseChunks, {
                                            chunks: conversation.chunks,
                                            action,
                                            colorStore,
                                        })
                                }
                            </li>
                        );
                    })}
                </ul>
            ),
    };
};
