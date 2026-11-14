import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { PageWrapper } from "@elements/PageWrapper";
import { ChatInput } from "@modules/aichats/ChatInput";
import { BIBoardUpsert } from "@modules/bi/BIBoardUpsert";
import { ConversationList } from "@modules/aichats/ConversationList";
import { SkeletonIntroduction } from "@elements/SkeletonIntroduction";

const modeEnums = {
    source: 0,
    enterprise: 1,
    websearch: 2,
};

export const HomePage: m.ClosureComponent = () => {
    let session = $U.random.id(),
        wrapper = null as null | Element;
    const hub = { url: $V.api.hub.endpoints.search } as VPTypeApp.HubInstance,
        conversations = [] as VPTypeAIChats.Conversations,
        transient = {} as VPTypeAIChats.Transient,
        annex = { mode: "enterprise", omit: ["biwidget", "repository"] } as VPTypeAIChats.ChatAnnex,
        ask = (chunkAction?: VPTypeAIChats.ChunkAction) => {
            if (chunkAction?.type == "create_dashboard")
                return $U.dialog.open(BIBoardUpsert, {
                    auto: chunkAction.value?.auto,
                    prompt: chunkAction.value?.prompt,
                    sources: [chunkAction.value?.source],
                });
            $U.socket.chat({
                hub,
                transient,
                conversations,
                chunkAction,
                wrapper,
                session,
                method: $V.api.hub.methods.search,
                payload: ({ transient, session, chunkAction }) => [
                    {
                        sessionId: session,
                        query: chunkAction?.prompt || transient.html,
                        mode: (modeEnums as any)[annex.mode || (annex.source ? "source" : "")],
                        source: annex.mode ? null : { from: annex.source?.from, entity: annex.source?.entity.id },
                        parentContextId: null,
                        // the Deep research switch (product chats only)
                        research: !annex.mode && annex.source?.from == "product" && !!annex.research,
                    },
                ],
            });
        },
        listen = () =>
            $U.socket
                .connect(hub)
                ?.listen({ wrapper, transient, conversations /* , transform: (response) => ({ title: response }) */ });

    return {
        onremove: () => $U.socket.disconnect(hub),
        view: () => {
            const lastConversation = conversations.at(-1); //Use -1 after tought stopped for $V.api.hub.prompts.productIntroduction
            return m(
                PageWrapper,
                { className: "HomePage" },
                <section
                    oncreate={({ dom }) => {
                        wrapper = dom.parentElement;
                        listen();
                    }}
                    data-chat-board
                    data-scroll-content
                >
                    {/** Welcome/Moto message */}
                    {!conversations.length && (
                        <div data-chat-moto>
                            <span>
                                <i class={$A.icons.ui.sparkleFill} />
                            </span>
                            <b
                                class="vp:sh-type-writer"
                                oncreate={({ dom }) =>
                                    $U.text.typeWriter(dom as HTMLElement, [
                                        $L.l602,
                                        $L.l664,
                                        $L.l665,
                                        $L.l667,
                                        $L.l668,
                                    ])
                                }
                            ></b>
                        </div>
                    )}
                    {/** Product introduction skeleton */}
                    {lastConversation?.type == "prompt" &&
                        lastConversation.html == $V.api.hub.prompts.productIntroduction &&
                        m(SkeletonIntroduction)}
                    {/** Conversation list */}
                    {m(ConversationList, { list: conversations, action: ask, asking: transient.asking })}
                    {/** Chat input */}
                    <div data-chat-input data-input-sticky={!!conversations.length}>
                        {m(ChatInput, {
                            hub,
                            annex,
                            transient,
                            action: ask,
                            placeholder: hub.waiting
                                ? $L.l594 //Connecting
                                : !hub.connected
                                  ? $L.l596 //Not connected
                                  : transient.asking
                                    ? $L.l595 //Working
                                    : conversations.length > 1
                                      ? $L.l301 //Ask further
                                      : $L.l591, //Ask agent
                            onAnnex: () => {
                                if (annex.source?.from == "product") {
                                    session = $U.random.id();
                                    conversations.length = 0;
                                    transient.hidden = true;
                                    transient.html = $V.api.hub.prompts.productIntroduction;
                                    ask();
                                    console.log(conversations, transient, annex);
                                }
                            },
                        })}
                    </div>
                </section>,
            );
        },
    };
};
