import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ScrollThumb } from "@elements/ScrollThumb";
import { ChatInput } from "@modules/aichats/ChatInput";
import { DialogControls } from "@elements/DialogControls";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { BIBoardUpsert } from "@modules/bi/BIBoardUpsert";
import { ThreadProfile } from "@modules/aichats/ThreadProfile";
import { ThreadOptions } from "@modules/aichats/ThreadOptions";
import { ConversationList } from "@modules/aichats/ConversationList";
import { SkeletonIntroduction } from "@elements/SkeletonIntroduction";

interface ThreadDrawer extends VPTypeApp.DialogAttributes {
    annex?: VPTypeAIChats.ChatAnnex;
    entity?: VPTypeAIChats.ThreadLight;
    hub?: VPTypeApp.HubInstance;
    method?: string;
    payload?: VPTypeAIChats.PayloadBuilder;
    initial?: {
        method: string;
        payload: VPTypeAIChats.PayloadBuilder;
    };
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const ThreadDrawer: m.ClosureComponent<ThreadDrawer> = ({ attrs }) => {
    let wrapper = null as null | Element;
    const { entity, annex = {} } = attrs,
        session = $U.random.id(),
        started = new Date(),
        conversations = [] as VPTypeAIChats.Conversations,
        threadState = $U.http.document<VPTypeAIChats.ThreadFull>({
            path: $V.api.endpoints.threads.document,
            params: { id: entity?.id },
            status: attrs._status,
        }),
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        callbacks = {
            update: () => {
                threadState.get({ drop: true }); //Update self
                attrs.callbacks?.update?.(); //Update incoming
            },
            delete: () => {
                $U.dialog.close(attrs); //Close dialog
                attrs.callbacks?.delete?.(); //Delete incoming
            },
        },
        hub = Object.assign(
            {
                url: $V.api.hub.endpoints.chat,
                onconnect: () =>
                    attrs.initial &&
                    $U.socket.chat({
                        hub,
                        transient,
                        conversations,
                        wrapper,
                        session,
                        payload: attrs.initial.payload,
                        method: attrs.initial.method,
                    }),
            },
            attrs.hub,
        ),
        transient = {} as VPTypeAIChats.Transient,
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
                method: attrs.method,
                payload: attrs.payload,
            });
        },
        listen = () =>
            $U.socket.connect(hub)?.listen({
                wrapper,
                transient,
                conversations,
                transform: (response) => (typeof response == "string" ? { title: response } : response),
            });
    /** Set dialog parameters. */
    dialog._screen.size = "large";
    dialog._screen.controls = true;
    dialog._screen.mode = "drawer";
    entity && threadState.get().then((response) => conversations.push(...(response.conversations || [])));

    return {
        onremove: () => $U.socket.disconnect(hub),
        view: () => (
            <article class="ThreadDrawer">
                <header>
                    {entity ? (
                        m(ThreadProfile, {
                            entity,
                            profile: {
                                bold: true,
                                link: false,
                                tooltip: "left",
                                className: "vp:mr-auto",
                            },
                        })
                    ) : (
                        <div class="vp:mr-auto vp:sh-row-info">
                            <b>{$L.l467}</b>
                            <small>{$U.date.local(started)}</small>
                        </div>
                    )}
                    {entity &&
                        m(ThreadOptions, {
                            entity,
                            omit: ["details"],
                            callbacks,
                        })}
                    {m(DialogControls, {
                        dialog: attrs,
                        join: true,
                        className: "vp:mr-5",
                    })}
                </header>
                <section
                    oncreate={({ dom }) => {
                        wrapper = dom;
                        listen();
                    }}
                >
                    <div data-scroll-content class="vp:flex vp:min-h-full vp:flex-col">
                        {entity && !threadState.touched
                            ? m(SkeletonRecord, { className: "vp:p-0!", variant: true })
                            : entity && !threadState.data
                              ? m(NoData, { state: threadState, className: "vp:max-w-72!" })
                              : !conversations.length && (!hub.connected || attrs.initial)
                                ? m(SkeletonIntroduction)
                                : m(ConversationList, { list: conversations, action: ask, asking: transient.asking })}
                    </div>
                    {m(ScrollThumb)}
                </section>
                {(entity ? $U.auth.can($A.permissions.threadContinue, $A.scopes.threads, entity) : true) && (
                    <footer>
                        {m(ChatInput, {
                            hub,
                            annex,
                            transient,
                            action: ask,
                            disabled: entity && !threadState.data,
                            placeholder: hub.waiting
                                ? $L.l594 //Connecting
                                : !hub.connected
                                  ? $L.l596 //Not connected
                                  : transient.asking
                                    ? $L.l595 //Working
                                    : conversations.length > 1
                                      ? $L.l301 //Ask further
                                      : $L.l591, //Ask agent
                        })}
                    </footer>
                )}
            </article>
        ),
    };
};
