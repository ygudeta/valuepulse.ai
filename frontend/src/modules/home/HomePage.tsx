import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { PageWrapper } from "@elements/PageWrapper";
import { ChatInput } from "@modules/aichats/ChatInput";
import { BIBoardUpsert } from "@modules/bi/BIBoardUpsert";
import { ConversationList } from "@modules/aichats/ConversationList";
import { ScheduledTasks } from "@modules/aichats/ScheduledTasks";
import { SkeletonIntroduction } from "@elements/SkeletonIntroduction";
import { PulseSidebar } from "@modules/home/PulseSidebar";
import { ShareThread } from "@modules/home/ShareThread";
import { connectors, ConnectorsDialog, connectorIcon } from "@modules/home/Connectors";
import { WorkPanel, workPanel, parseDoc } from "@modules/home/WorkPreview";



import { voice, speak, spokenText, speakStop } from "@modules/aichats/voice";
import { stripTags } from "@core/html";





const modeEnums = {
    source: 0,
    enterprise: 1,
    websearch: 2,
    // the supervisor picks data products, enterprise search or the web per question
    auto: 3,
};

const SIDEBAR_KEY = "vp.pulseiq.sidebar";
/** a narrow window (tablet, phone): the chat list opens over the chat as a drawer, closed to start */
const narrow = () => window.matchMedia?.("(max-width: 768px)").matches ?? false;
const readSidebar = () => {
    if (narrow()) return false;
    try {
        return localStorage.getItem(SIDEBAR_KEY) != "closed";
    } catch {
        return true;
    }
};

/** Chat answers questions; Work makes a deck or a report (researched, then saved to WorkIQ) */
type Mode = "chat" | "work";

/** A chat message that asks for a file: the Work format it wants, or null ("build a deck on …" → slides). */
const fileFormatAsked = (html?: string | null): WorkFormat | null => {
    const t = (html || "").replace(/<[^>]+>/g, " ").toLowerCase();
    if (!/\b(make|build|create|write|draft|prepare|generate|turn|put|give me|export)\b/.test(t)) return null;
    if (/\b(deck|slides?|presentation|powerpoint|pptx)\b/.test(t)) return "slides";
    if (/\b(workbook|spreadsheet|excel|xlsx)\b/.test(t)) return "sheet";
    if (/\bpdf\b/.test(t)) return "pdf";
    if (/\b(report|document|docx|word doc|brief|memo)\b/.test(t)) return "document";
    return null;
};
type WorkFormat = "auto" | "slides" | "document" | "sheet" | "pdf";
const MODE_KEY = "vp.pulseiq.mode";
const readMode = (): Mode => {
    try {
        return localStorage.getItem(MODE_KEY) == "work" ? "work" : "chat";
    } catch {
        return "chat";
    }
};

/** a Work run that was sent and not answered yet: kept for this tab so a reload (or a dropped connection) re-attaches to it */
const PENDING_WORK_KEY = "vp.pulseiq.work";
type PendingWork = { session: string; question: string; askedAt: number; threadId: string | null; format: string };
const readPendingWork = (): PendingWork | null => {
    try {
        const p = JSON.parse(sessionStorage.getItem(PENDING_WORK_KEY) || "null") as PendingWork | null;
        // a run has a 20-minute deadline on the server
        return p && Date.now() - p.askedAt < 25 * 60000 ? p : null;
    } catch {
        return null;
    }
};
const writePendingWork = (p: PendingWork | null) => {
    try {
        p ? sessionStorage.setItem(PENDING_WORK_KEY, JSON.stringify(p)) : sessionStorage.removeItem(PENDING_WORK_KEY);
    } catch {}
};

/** the product a chat was pinned to with "@Name": the newest answer from a product whose name a question @-mentions */
const pinnedProduct = (conversations: Array<any>): { id: string; name: string } | null => {
    const asked = conversations.filter((c) => c?.type == "prompt").map((c) => String(c.html ?? ""));
    for (const c of [...conversations].reverse())
        for (const k of c?.type == "response" ? (c.chunks ?? []) : []) {
            // an answer names its product on the chunk; a Work file in its lineage
            const found: Array<{ id?: unknown; name?: unknown }> = [{ id: k?.productId ?? k?.data?.productId, name: k?.productName ?? k?.data?.productName }];
            if (k?.type == "document")
                try {
                    const d = typeof k.data == "string" ? JSON.parse(k.data) : k.data;
                    found.push(...((d?.lineage ?? []) as Array<any>).filter((l) => l?.kind == "product"));
                } catch {}
            for (const { id, name } of found)
                if (id && name && asked.some((q) => q.includes(`@${name}`))) return { id: String(id), name: String(name) };
        }
    return null;
};

const greeting = () => {
    const h = new Date().getHours(),
        first = String($V.user.me?.name || "").trim().split(/\s+/)[0];
    const part = h < 5 ? $L.l2791 : h < 12 ? $L.l2792 : h < 18 ? $L.l2793 : $L.l2791;
    return first ? `${part}, ${first}` : part;
};

type Starter = { text: string; route: "product" | "enterprise" | "web" | "broadcast" };

/**
 * PulseIQ: one place to ask about the company's data products, its enterprise knowledge and the web. In Auto mode a
 * supervisor agent routes each question to the right agent, or asks several at once and merges their answers.
 * Every chat is saved and listed in the left menu; questions can be typed, dictated or asked in a voice chat.
 */
export const HomePage: m.ClosureComponent = () => {
    // without PulseIQ (AI chat on data products) the start page is the product catalog (checked once the person is loaded)
    let routedAway = false;
    // the "Open the task" link in a scheduled answer (/?scheduled=<key>) opens the person's Scheduled tasks
    if (new URLSearchParams(location.search).has("scheduled")) {
        const clean = new URL(location.href);
        clean.searchParams.delete("scheduled");
        history.replaceState(null, "", clean.pathname + clean.search + clean.hash);
        setTimeout(() => $U.dialog.open(ScheduledTasks, {}), 600);
    }
    const awayIfNoPulseIq = () => {
        if (routedAway || !($V.user.me as any)?.effective) return;
        if (!$U.auth.can($A.permissions.pulseiqAccess, $A.scopes.pulseiq) && $U.auth.can($A.permissions.productsList, $A.scopes.products)) {
            routedAway = true;
            queueMicrotask(() => m.route.set($V.routes.list.products, {}, { replace: true }));
        }
    };
    let session = $U.random.id(),
        threadId: string | null = null,
        /** the open chat: its name, and whether it is mine (a shared one is read-only until asked further) */
        meta = null as null | { name: string; mine: boolean; owner?: string },
        wrapper = null as null | Element,
        sidebarOpen = readSidebar(),
        listVersion = 0,
        opening = false,
        /** "Try again" is reconnecting and looking for the saved answer */
        trying = false,
        talk: (() => void) | null = null,
        starters: Array<Starter> = [],
        mode: Mode = readMode(),
        format: WorkFormat = "auto",
        /** a file request typed into an existing chat ("build a 3-slide deck…"): held back and offered to Work, not answered as a data question */
        workOffer: string | null = null,
        /** the same request after "Answer in Chat" was chosen: sent as a chat question once */
        chatAnyway: string | null = null,
        workStarters: Array<{ text: string; icon: string }> = [],
        /** the last question sent: how long the chat was, on which connection, what and when */
        asked = null as null | { length: number; connection: string | null; question: string; at: number },
        /** "Needs your attention": emails to answer, meetings, quality issues, chats shared with me */
        attention = { items: [] as Array<any>, loading: true, all: false };
    const hub = { url: $V.api.hub.endpoints.search } as VPTypeApp.HubInstance,
        conversations = [] as VPTypeAIChats.Conversations,
        transient = {} as VPTypeAIChats.Transient,
        annex = { auto: true, omit: ["biwidget", "repository"] } as VPTypeAIChats.ChatAnnex,
        ask = (chunkAction?: VPTypeAIChats.ChunkAction) => {
            // a chat thread asked for a file: answering it as a data question gave a new, different count ("70")
            // with no file. Hold it, keep the text in the composer and offer Work (which makes the file) instead.
            const typed = (transient.html || "").trim();
            if (mode == "chat" && !chunkAction?.type && conversations.length && typed && typed != chatAnyway && fileFormatAsked(typed)) {
                workOffer = typed;
                requestAnimationFrame(() => {
                    const ta = wrapper?.querySelector("textarea") as HTMLTextAreaElement | null;
                    if (ta && !ta.value) (ta.value = typed), ta.dispatchEvent(new Event("input"));
                    m.redraw();
                });
                return;
            }
            workOffer = null;
            chatAnyway = null;
            // Work: the panel opens now and shows the work as it happens
            if (mode == "work" && !chunkAction?.type && (transient.html || "").trim())
                writePendingWork({ session, question: (transient.html || "").trim(), askedAt: Date.now(), threadId, format });
            if (mode == "work" && !chunkAction?.type)
                workPanel.startBuild({
                    session,
                    kind: format == "slides" ? "deck" : format == "sheet" ? "workbook" : format == "document" || format == "pdf" ? "document" : undefined,
                    format: format == "slides" ? "pptx" : format == "sheet" ? "xlsx" : format == "pdf" ? "pdf" : format == "document" ? "docx" : undefined,
                });
            if (chunkAction?.type == "create_dashboard")
                return $U.dialog.open(BIBoardUpsert, {
                    auto: chunkAction.value?.auto,
                    prompt: chunkAction.value?.prompt,
                    sources: [chunkAction.value?.source],
                });
            // what the box's busy state is checked against (see the view and the hub's reconnect)
            asked = { length: conversations.length, connection: hub.connection?.connectionId ?? null, question: (chunkAction?.prompt || transient.html || "").trim(), at: Date.now() };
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
                        mode: (modeEnums as any)[annex.mode || (annex.source ? "source" : "auto")],
                        source: annex.mode || !annex.source ? null : { from: annex.source?.from, entity: annex.source?.entity.id },
                        parentContextId: null,
                        // the Deep research switch: a product chat, or Auto (used when the answer comes from a data product)
                        research: !annex.mode && (!annex.source || annex.source.from == "product") && !!annex.research,
                        // "Certified sources only": this question's toggle (the company default can force it on or off)
                        certifiedOnly: !!annex.certified,
                        // continue the chat's saved thread; enterprise and web answers are saved too
                        threadId,
                        keep: true,
                        // connected apps picked in the + menu
                        // connected apps are used automatically: the supervisor decides when they help
                        connectors: [],
                        // Work: a researched deck or report instead of an answer
                        // (a follow-up chip is a question about the answer, so it's answered as a chat)
                        work: mode == "work" && !chunkAction?.type ? format : null,
                    },
                ],
                onLost: (question: string, askedAt: number) => (readPendingWork()?.session == session ? reattachWork() : recover(question, askedAt)),
                onResponse: (response: any) => {
                    writePendingWork(null);
                    if (response?.thread && response.thread != threadId) {
                        // a new chat, or my own copy of a chat shared with me
                        threadId = response.thread;
                        meta = { name: meta?.name || questionOf(), mine: true };
                        setUrl(threadId);
                    }
                    listVersion++;
                    // a deck or report opens beside the chat
                    const made = (response?.chunks ?? response?.data?.chunks ?? []).find((c: any) => c?.type == "document");
                    const doc = made && parseDoc(made.data);
                    doc ? workPanel.show(doc) : workPanel.building && workPanel.close();
                    // voice chat: read the answer, then listen for the next question
                    if (voice.talking && response?.type != "error")
                        speak(spokenText(response), () => voice.talking && talk?.());
                    else if (voice.talking) voice.talking = false;
                },
            });
        },
        listen = () => {
            $U.socket.connect(hub)?.listen({ wrapper, transient, conversations });
            // Work progress for this chat, kept bound across reconnects
            const base = hub.listen;
            hub.listen = () => {
                base?.();
                // a reconnect is a new connection: a question asked on the old one has no call left to answer it,
                // so the box stops "Working…" and the answer is fetched from the saved chat when it is ready
                const id = hub.connection?.connectionId ?? null;
                if (transient.asking && asked && asked.connection && id != asked.connection) {
                    transient.asking = false;
                    recover(asked.question, asked.at);
                }
                hub.connection?.off("ReceiveWorkProgress");
                hub.connection?.on("ReceiveWorkProgress", (raw: any) => {
                    try {
                        const p = typeof raw == "string" ? JSON.parse(raw) : raw;
                        // also while re-attaching to a run whose call was cut off (reconnect, reload)
                        if (p?.session == session && (transient.asking || transient.recovering)) workPanel.progress(p);
                    } catch {
                        /* ignore */
                    }
                });
            };
            hub.listen?.();
        },
        setUrl = (id: string | null) => {
            try {
                history.replaceState(history.state, "", id ? `/?thread=${encodeURIComponent(id)}` : "/");
            } catch {}
        },
        questionOf = () => stripTags((conversations.find((c: any) => c.type == "prompt" && !c.hidden) as any)?.html).slice(0, 80),
        newChat = () => {
            if (transient.asking) return;
            speakStop();
            session = $U.random.id();
            threadId = null;
            meta = null;
            setUrl(null);
            transient.recovering = false;
            writePendingWork(null);
            conversations.length = 0;
            transient.html = undefined;
            workPanel.close();
            delete annex.source;
            delete annex.mode;
            delete annex.research;
            (wrapper?.querySelector("textarea") as HTMLTextAreaElement | null)?.focus();
        },
        /** ask the last question again after the connection dropped (its unanswered question and thought are replaced) */
        retry = () => {
            const question = asked?.question;
            if (!question) return;
            transient.recovering = false;
            transient.error = null;
            while (conversations.length && ["thought", "prompt"].includes(conversations.at(-1)?.type as string)) conversations.pop();
            transient.html = question;
            ask();
        },
        openThread = async (thread: VPTypeAIChats.ThreadLight) => {
            if (transient.asking || opening || thread.id == threadId) return;
            opening = true;
            speakStop();
            try {
                const res: any = await $U.http.query({
                    url: $V.api.endpoints.threads.document.replace(":id", String(thread.id)),
                });
                const full = res?.data ?? res;
                session = $U.random.id();
                threadId = String(thread.id);
                meta = { name: full?.name ?? thread.name ?? "", mine: full?.mine !== false, owner: full?.owner?.name };
                setUrl(threadId);
                conversations.length = 0;
                conversations.push(...(full?.conversations ?? []));
                mode = JSON.stringify(full?.conversations ?? []).includes('"type":"document"') ? "work" : "chat";
                workPanel.close();
                delete annex.source;
                delete annex.mode;
                // follow-ups stay on the product the chat was asked about with "@" (the router would otherwise pick
                // whichever product it guesses, and the answer could come from another data product)
                const pinned = pinnedProduct(full?.conversations ?? []);
                if (pinned) annex.source = { from: "product", entity: { id: pinned.id, name: pinned.name } as any };
                // the newest answer in view from its start (question, headline, traced card and graph), not its
                // last line: a long research report would otherwise open with its top scrolled under the title bar.
                // Charts above settle their height a moment later, so place it again once they have.
                const toNewest = () => {
                    const last = [...(wrapper?.querySelectorAll(".ConversationList > li[data-prompt]") ?? [])].at(-1);
                    last ? last.scrollIntoView({ block: "start" }) : wrapper?.scrollTo({ top: wrapper.scrollHeight });
                };
                requestAnimationFrame(toNewest);
                setTimeout(toNewest, 400);
            } finally {
                opening = false;
                m.redraw();
            }
        },
        /**
         * The connection dropped while an answer was being made (long Deep research, a network blip): the server
         * finishes and saves it to the chat. Poll for it (this chat's thread, or for a new chat the newest thread
         * whose last question is this one) and open it when it is there.
         */
        /** the saved thread that already holds the answer to this question (this chat's, or for a new chat one of the newest), or null */
        findSaved = async (question: string, askedAt: number): Promise<string | null> => {
            const known = threadId;
            const plain = (h: string) => stripTags(h).replace(/\s+/g, " ").trim();
            const q = plain(question);
            const answered = (full: any) => {
                const conv: Array<any> = full?.conversations ?? [];
                const i = conv.map((c) => c?.type).lastIndexOf("prompt");
                return i >= 0 && plain(conv[i]?.html) == q && conv.slice(i + 1).some((c) => c?.type && c.type != "prompt" && c.type != "thought");
            };
            const ids: Array<string> = known
                ? [known]
                : ((((await $U.http.query({ url: $V.api.endpoints.threads.collection, params: { limit: 5 }, background: true } as any)) as any)?.data ?? []) as Array<any>)
                      .filter((t) => !t.updatedAt || new Date(t.updatedAt).getTime() >= askedAt - 60000)
                      .map((t) => String(t.id));
            for (const id of ids) {
                const res: any = await $U.http.query({ url: $V.api.endpoints.threads.document.replace(":id", id), background: true } as any);
                if (answered(res?.data ?? res)) return id;
            }
            return null;
        },
        showSaved = async (id: string) => {
            threadId = null;
            await openThread({ id } as VPTypeAIChats.ThreadLight);
            listVersion++;
        },
        /** connect again (after "Not connected") and wait for it, up to 30 s */
        reconnect = async () => {
            if (hub.connected) return true;
            $U.socket.reconnect(hub);
            m.redraw();
            for (let i = 0; i < 120 && !hub.connected && !hub.closed; i++) await new Promise((r) => setTimeout(r, 250));
            return !!hub.connected;
        },
        /**
         * "Try again" on a dropped answer: reconnect first, then show the answer the server saved for that question;
         * when none was saved, ask it again (the unanswered question is replaced, never doubled).
         */
        tryAgain = async () => {
            const question = asked?.question;
            if (!question || trying) return;
            trying = true;
            m.redraw();
            try {
                if (!(await reconnect())) return;
                transient.recovering = false; // stops a background look for the same answer
                const id = await findSaved(question, asked?.at ?? 0).catch(() => null);
                if (id) {
                    transient.error = null;
                    await showSaved(id);
                } else retry();
            } finally {
                trying = false;
                m.redraw();
            }
        },
        recover = (question: string, askedAt: number) => {
            // already waiting for it (the reconnect and the cancelled call both report the same drop)
            if (transient.recovering) return;
            transient.recovering = true;
            $U.toast.open({ type: "warning", message: $L.l5724 });
            let tries = 0;
            const look = async () => {
                if (!transient.recovering) return;
                tries++;
                try {
                    const id = await findSaved(question, askedAt);
                    if (id) {
                        transient.recovering = false;
                        await showSaved(id);
                        return;
                    }
                } catch {
                    /* keep looking */
                }
                // about 20 minutes, the longest a Deep research run takes
                if (tries < 120) setTimeout(look, 10000);
                else ((transient.recovering = false), (transient.error = new Error("connection")), m.redraw());
            };
            setTimeout(look, 5000);
        },
        /**
         * A Work run outlives its call: a reconnect gets a new connection (the call is cancelled, the run goes on) and a
         * reload gets a new page. Ask the server for the run of this chat session (WorkStatus re-joins its progress)
         * until it has the answer, then show it as if it had just arrived. When the server doesn't know the run (it
         * restarted), look for the answer in the saved chat instead.
         */
        reattachWork = () => {
            const pending = readPendingWork();
            if (!pending) return;
            transient.recovering = true;
            workPanel.building || workPanel.startBuild({ session });
            let tries = 0,
                failed = 0;
            const look = async () => {
                if (!transient.recovering || readPendingWork()?.session != pending.session) return;
                tries++;
                try {
                    if (hub.connected && hub.connection) {
                        const st: any = await hub.connection.invoke("WorkStatus", pending.session).catch((e: unknown) => {
                            // a server without WorkStatus (or that keeps failing): look for the answer in the saved chat
                            if (++failed >= 3) return null;
                            throw e;
                        });
                        if (!st) {
                            writePendingWork(null);
                            transient.recovering = false;
                            return recover(pending.question, pending.askedAt);
                        }
                        if (st.progress) workPanel.progress(typeof st.progress == "string" ? JSON.parse(st.progress) : st.progress);
                        if (!st.running && st.answer) {
                            writePendingWork(null);
                            transient.recovering = false;
                            conversations.push(st.answer);
                            if (st.threadId && st.threadId != threadId) {
                                threadId = String(st.threadId);
                                meta = { name: meta?.name || questionOf(), mine: true };
                                setUrl(threadId);
                            }
                            listVersion++;
                            const made = (st.answer?.chunks ?? []).find((c: any) => c?.type == "document");
                            const doc = made && parseDoc(made.data);
                            doc ? workPanel.show(doc) : workPanel.close();
                            m.redraw();
                            return;
                        }
                        m.redraw();
                    }
                } catch {
                    /* keep looking */
                }
                if (tries < 200) setTimeout(look, 6000);
                else ((transient.recovering = false), writePendingWork(null), (transient.error = new Error("connection")), m.redraw());
            };
            setTimeout(look, 1500);
        },
        /** a reload while a Work run was going: show its question and the panel again, and re-attach to it */
        resumeWork = (pending: PendingWork) => {
            session = pending.session;
            mode = "work";
            const plain = (h: string) => stripTags(h).replace(/\s+/g, " ").trim();
            const last: any = [...conversations].reverse().find((c: any) => c?.type == "prompt");
            // already answered and saved (it finished while the page was away): nothing to wait for
            if (last && plain(last.html) == plain(pending.question) && conversations.at(-1)?.type != "prompt") return writePendingWork(null);
            conversations.push({ type: "prompt", html: pending.question } as any, { type: "thought", steps: [] } as any);
            workPanel.startBuild({ session });
            reattachWork();
        },
        /** the newest reasoning step of the question being answered (any agent's) */
        liveStep = () => {
            const last: any = conversations.at(-1);
            if (!transient.asking || last?.type != "thought") return undefined;
            const s = last.steps?.at(-1);
            const text = typeof s == "string" ? s : (s?.title ?? s?.message ?? s?.text);
            return typeof text == "string" ? stripTags(text).slice(0, 160) : undefined;
        },
        connectorsOpen = () => $U.dialog.open(ConnectorsDialog, {}),
        setMode = (next: Mode) => {
            mode = next;
            try {
                localStorage.setItem(MODE_KEY, next);
            } catch {}
            (wrapper?.querySelector("textarea") as HTMLTextAreaElement | null)?.focus();
        },
        toggleSidebar = () => {
            sidebarOpen = !sidebarOpen;
            // the drawer on a narrow window doesn't change the remembered choice for wide ones
            if (narrow()) return;
            try {
                localStorage.setItem(SIDEBAR_KEY, sidebarOpen ? "open" : "closed");
            } catch {}
        },
        keys = (e: KeyboardEvent) => {
            // ⇧⌘O: new chat (as in ChatGPT)
            if ((e.metaKey || e.ctrlKey) && e.shiftKey && e.key.toLowerCase() == "o") {
                e.preventDefault();
                newChat();
                m.redraw();
            }
        },
        /** starter questions from the company's own data products, one per kind of answer */
        loadStarters = async () => {
            try {
                // only products the person can ask PulseIQ about (productAIChat, the router's check): the list rows carry
                // their effective permissions, so a product they can find but not chat with never becomes a suggestion
                const chatty = (rows: Array<any>) => rows.filter((p) => (p?.permissions as Array<{ key: string }> | undefined)?.some((k) => k.key == "productAIChat"));
                const res: any = await $U.http.query({
                    url: `${$V.api.endpoints.products.collection}?limit=20&kit=360`,
                    background: true,
                } as any);
                let list: Array<any> = chatty(res?.data ?? []);
                if (!list.length) {
                    const all: any = await $U.http.query({ url: `${$V.api.endpoints.products.collection}?limit=20`, background: true } as any);
                    list = chatty(all?.data ?? []);
                }
                const a = list[0]?.name,
                    b = list[1]?.name ?? a,
                    topic = String(a ?? "").replace(/\b(360|data product|product)\b/gi, "").trim();
                starters = a
                    ? [
                          { text: `What are the top KPIs for ${a} this month?`, route: "product" },
                          { text: `How do our ${topic || a} results compare with the industry?`, route: "broadcast" },
                          { text: `Which dashboards and tables cover ${b}?`, route: "enterprise" },
                          { text: `What are the latest public trends and news about ${topic || "our industry"}?`, route: "web" },
                      ]
                    : [
                          { text: "Which data products can I ask about?", route: "enterprise" },
                          { text: "What's the latest news in our industry?", route: "web" },
                      ];
                const subject = topic || a || "our industry";
                workStarters = [
                    a ? { text: `Build a board deck on ${a} performance this quarter`, icon: "vp:i-[hugeicons--ppt-02]" } : { text: "Build a deck on our industry's outlook for next year", icon: "vp:i-[hugeicons--ppt-02]" },
                    { text: `Write a report comparing our ${subject} results with the industry`, icon: "vp:i-[hugeicons--doc-02]" },
                    { text: `Create a PDF brief on the latest ${subject} trends and news`, icon: "vp:i-[hugeicons--pdf-02]" },
                    { text: a ? `Build an Excel workbook of ${a} key metrics with charts` : "Build an Excel workbook comparing airline profit by region", icon: "vp:i-[hugeicons--xls-02]" },
                ];
                m.redraw();
            } catch {
                /* no starters */
            }
        };

    const starterIcon: Record<Starter["route"], string> = {
        product: "vp:i-[mdi--basket-unfill]",
        broadcast: "vp:i-[hugeicons--ai-magic]",
        enterprise: "vp:i-[hugeicons--building-06]",
        web: "vp:i-[hugeicons--globe-02]",
    };

    return {
        oncreate: () => {
            document.addEventListener("keydown", keys);
            loadStarters();
            connectors.load();
            $U.http
                .query({ url: "/pulseiq/attention", background: true } as any)
                .then((res: any) => (attention.items = Array.isArray(res) ? res : (res?.data ?? [])))
                .catch(() => (attention.items = []))
                .finally(() => ((attention.loading = false), m.redraw()));
            // back from connecting an app: /?connector=gmail&status=connected
            const back = new URLSearchParams(location.search);
            if (back.get("connector")) {
                back.get("status") == "connected"
                    ? $U.toast.open({ type: "success", message: $L.l2895 })
                    : back.get("status") == "partial"
                      ? $U.toast.open({ type: "warning", message: back.get("message") ?? "" })
                      : $U.toast.open({ type: "error", message: back.get("message") || $L.l2875 });
                history.replaceState(history.state, "", "/");
                $U.dialog.open(ConnectorsDialog, {});
            }
            // a shared link: /?thread=<id>
            const linked = new URLSearchParams(location.search).get("thread");
            const pending = readPendingWork();
            const opened = linked ? openThread({ id: linked } as VPTypeAIChats.ThreadLight) : Promise.resolve();
            // a Work run of this chat (or of a new chat) was still going when the page reloaded
            if (pending && (pending.threadId ?? null) == (linked ?? null)) opened.then(() => resumeWork(pending));
            else if (pending) writePendingWork(null);
            // from the ⌘K palette: /?ask=<question> asks PulseIQ right away
            const asked = new URLSearchParams(location.search).get("ask");
            if (asked && !linked) {
                history.replaceState(history.state, "", "/");
                transient.html = asked;
                ask();
            }
        },
        onremove: () => {
            document.removeEventListener("keydown", keys);
            speakStop();
            $U.socket.disconnect(hub);
        },
        view: () => {
            awayIfNoPulseIq();
            workPanel.threadId = threadId;
            const lastConversation = conversations.at(-1),
                empty = !conversations.length;
            // the answer is in but its call hasn't settled (a dropped socket can leave it hanging): the box is free again
            if (transient.asking && asked && conversations.length > asked.length + 1 && ["response", "error"].includes(lastConversation?.type as string))
                transient.asking = false;
            const dropped = !transient.asking && (transient.recovering || (transient.error as any)?.message == "connection") && !!asked?.question;
            return m(
                PageWrapper,
                { className: "HomePage", scroll: false },
                <div data-pulse-layout data-sidebar={sidebarOpen} data-work-open={!!(workPanel.doc || workPanel.building)}>
                    {m(PulseSidebar, {
                        active: threadId,
                        open: sidebarOpen,
                        version: listVersion,
                        onToggle: toggleSidebar,
                        // on a narrow window the drawer closes once a chat is chosen, so the chat shows
                        onNew: () => (newChat(), narrow() && (sidebarOpen = false)),
                        onOpen: (t: VPTypeAIChats.ThreadLight) => (narrow() && (sidebarOpen = false), openThread(t)),
                        onDeleted: (id) => id == threadId && newChat(),
                    })}
                    {/** narrow window: a scrim behind the open drawer; a click on it closes the drawer */}
                    {sidebarOpen && <div data-sidebar-scrim onclick={toggleSidebar} />}
                    <section
                        oncreate={({ dom }) => {
                            wrapper = dom;
                            listen();
                        }}
                        data-chat-board
                        data-chat-empty={empty}
                        data-scroll-content
                    >
                        {/** Chat or Work */}
                        {empty && (
                            <div data-mode-switch role="tablist">
                                {(["chat", "work"] as Array<Mode>).map((k) => (
                                    <button type="button" role="tab" aria-selected={mode == k} data-active={mode == k} onclick={() => setMode(k)}>
                                        <i class={k == "chat" ? "vp:i-[hugeicons--bubble-chat]" : "vp:i-[hugeicons--briefcase-01]"} />
                                        {k == "chat" ? $L.l2919 : $L.l2920}
                                    </button>
                                ))}
                            </div>
                        )}
                        {/** Welcome */}
                        {empty && (
                            <div data-chat-moto data-mode={mode}>
                                <span>
                                    <i class={mode == "work" ? "vp:i-[hugeicons--briefcase-01]" : $A.icons.ui.sparkleFill} />
                                </span>
                                <b>{mode == "work" ? $L.l2921 : greeting()}</b>
                                <p>
                                    {mode == "work"
                                        ? $L.l2922
                                        : $L.l2794}
                                </p>
                            </div>
                        )}
                        {/** Product introduction skeleton */}
                        {lastConversation?.type == "prompt" &&
                            lastConversation.html == $V.api.hub.prompts.productIntroduction &&
                            m(SkeletonIntroduction)}
                        {/** The open chat: share it, or who shared it */}
                        {!empty && meta && threadId && (
                            <div data-thread-bar>
                                <b title={meta.name}>{meta.name}</b>
                                {meta.mine ? (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-sm vp:btn-ghost"
                                        onclick={() => $U.dialog.open(ShareThread, { id: threadId!, name: meta!.name, onShared: () => listVersion++ })}
                                    >
                                        <i class="vp:i-[solar--share-linear]" />
                                        {$L.l1976}
                                    </button>
                                ) : (
                                    <small data-thread-viewonly>
                                        <i class="vp:i-[solar--users-group-rounded-linear]" />
                                        {meta.owner ? `${$L.l2828} ${meta.owner}` : $L.l2263} · {$L.l2829}
                                    </small>
                                )}
                            </div>
                        )}
                        {/** Conversation list */}
                        {// keyed by the chat: opening another chat builds its answers afresh (a chart or SQL tab never shows the previous chat's data)
                        <div data-chat-history>{[m(ConversationList, { key: session, list: conversations, action: ask, asking: transient.asking || transient.recovering })]}</div>}
                        {/** the connection dropped before the answer came: it may still arrive, or ask again */}
                        {dropped && (
                            <div data-chat-dropped role="status">
                                <i class="vp:i-[hugeicons--wifi-disconnected-02]" />
                                <span>{$L.l6705}</span>
                                <button type="button" class="vp:btn vp:btn-sm" disabled={trying} onclick={tryAgain}>
                                    <i class="vp:i-[hugeicons--reload]" />
                                    {$L.l6706}
                                </button>
                            </div>
                        )}
                        {/** Chat input */}
                        <div data-chat-input data-input-sticky={!empty}>
                            {/* the automatic retries gave up: connect again by hand (above the input so it is always in view) */}
                            {!hub.connected && !hub.waiting && (
                                <div data-chat-offline role="status">
                                    <span>{$L.l596}</span>
                                    <button type="button" class="vp:btn vp:btn-sm" data-chat-reconnect onclick={() => void reconnect()}>
                                        <i class="vp:i-[hugeicons--reload]" />
                                        {$L.l2889}
                                    </button>
                                </div>
                            )}
                            {m(ChatInput, {
                                hub,
                                annex,
                                transient,
                                action: ask,
                                voice: true,
                                connectors: true,
                                onTalk: () => {},
                                onMount: (_ask, t) => (talk = t),
                                placeholder: hub.waiting
                                    ? $L.l594 //Connecting
                                    : !hub.connected
                                      ? $L.l596 //Not connected
                                      : transient.asking
                                        ? $L.l595 //Working
                                        : mode == "work"
                                          ? conversations.length > 1
                                              ? $L.l2923
                                              : $L.l2924
                                          : conversations.length > 1
                                            ? $L.l301 //Ask further
                                            : $L.l2795,
                                onAnnex: () => {
                                    if (annex.source?.from == "product") {
                                        session = $U.random.id();
                                        threadId = null;
                                        conversations.length = 0;
                                        transient.hidden = true;
                                        transient.html = $V.api.hub.prompts.productIntroduction;
                                        ask();
                                    }
                                },
                            })}
                            {/* an existing chat asked for a file ("make a deck…"): offer Work instead of a chat answer */}
                            {mode == "chat" &&
                                !empty &&
                                (() => {
                                    const wanted = fileFormatAsked(transient.html);
                                    const held = !!workOffer && workOffer == (transient.html || "").trim();
                                    return (
                                        wanted && (
                                            <div data-work-formats data-work-offer>
                                                {held && <small>{$L.l6500}</small>}
                                                <button
                                                    type="button"
                                                    data-format={wanted}
                                                    title={$L.l6464}
                                                    onclick={() => {
                                                        setMode("work");
                                                        format = wanted;
                                                        // a held request goes straight to Work: the file is made from the same data
                                                        if (held) {
                                                            workOffer = null;
                                                            const ta = wrapper?.querySelector("textarea") as HTMLTextAreaElement | null;
                                                            ta && (ta.value = "");
                                                            ask();
                                                        }
                                                    }}
                                                >
                                                    <i class="vp:i-[hugeicons--briefcase-01]" />
                                                    {$L.l6463}
                                                </button>
                                                {held && (
                                                    <button
                                                        type="button"
                                                        data-back-to-chat
                                                        title={$L.l6502}
                                                        onclick={() => {
                                                            // they really meant a question about the data
                                                            chatAnyway = workOffer;
                                                            workOffer = null;
                                                            const ta = wrapper?.querySelector("textarea") as HTMLTextAreaElement | null;
                                                            ta && (ta.value = "");
                                                            ask();
                                                        }}
                                                    >
                                                        <i class="vp:i-[hugeicons--bubble-chat]" />
                                                        {$L.l6501}
                                                    </button>
                                                )}
                                            </div>
                                        )
                                    );
                                })()}
                            {mode == "work" && (
                                <div data-work-formats>
                                    <small>
                                        <i class="vp:i-[hugeicons--briefcase-01]" />
                                        {$L.l2920}
                                    </small>
                                    {(
                                        [
                                            ["auto", $L.l1852, "vp:i-[hugeicons--ai-magic]"],
                                            ["slides", $L.l1902, "vp:i-[hugeicons--ppt-02]"],
                                            ["document", $L.l1952, "vp:i-[hugeicons--doc-02]"],
                                            ["sheet", $L.l2926, "vp:i-[hugeicons--xls-02]"],
                                            ["pdf", $L.l1955, "vp:i-[hugeicons--pdf-02]"],
                                        ] as Array<[WorkFormat, string, string]>
                                    ).map(([k, label, icon]) => (
                                        <button type="button" data-format={k} data-active={format == k} onclick={() => (format = k)}>
                                            <i class={icon} />
                                            {label}
                                        </button>
                                    ))}
                                    {!empty && (
                                        <button type="button" data-back-to-chat onclick={() => setMode("chat")} title={$L.l2925}>
                                            <i class="vp:i-[hugeicons--bubble-chat]" />
                                            {$L.l2919}
                                        </button>
                                    )}
                                </div>
                            )}
                        </div>
                        {/** Needs your attention */}
                        {empty && (
                            <section data-attention>
                                <h4>
                                    <i class="vp:i-[solar--bell-bing-linear]" />
                                    {$L.l2899}
                                </h4>
                                {attention.loading ? (
                                    <ul>
                                        {[0, 1, 2].map(() => (
                                            <li data-attention-skeleton class="vp:skeleton" />
                                        ))}
                                    </ul>
                                ) : attention.items.length == 0 ? (
                                    // nothing waits on the person: say so, rather than hiding the section
                                    <p data-attention-empty>
                                        <i class="vp:i-[solar--check-circle-bold]" />
                                        <span>
                                            <b>{$L.l2967}</b>
                                            <small>{$L.l2968}</small>
                                        </span>
                                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => (connectorsOpen())}>
                                            {$L.l2969}
                                        </button>
                                    </p>
                                ) : (
                                    <ul>
                                        {attention.items.slice(0, attention.all ? undefined : 3).map((it: any) => {
                                            const icon =
                                                it.source == "gmail"
                                                    ? connectorIcon.gmail
                                                    : it.source == "slack"
                                                    ? connectorIcon.slack
                                                    : it.source == "teams"
                                                    ? connectorIcon.teams
                                                    : it.source == "salesforce"
                                                    ? connectorIcon.salesforce
                                                    : it.source == "outlook"
                                                    ? connectorIcon.outlook
                                                    : it.source == "calendar"
                                                      ? connectorIcon["google-calendar"]
                                                      : it.source == "quality"
                                                        ? "vp:i-[solar--shield-warning-linear]"
                                                        : it.source == "setup"
                                                        ? "vp:i-[solar--danger-triangle-linear]"
                                                        : it.source == "shared"
                                                          ? "vp:i-[solar--users-group-rounded-linear]"
                                                          : it.source == "collabiq-mail"
                                                            ? "vp:i-[solar--letter-bold-duotone]"
                                                            : it.source == "collabiq-chat"
                                                              ? "vp:i-[solar--chat-round-dots-bold-duotone]"
                                                              : it.source == "collabiq-invite"
                                                                ? "vp:i-[solar--calendar-add-bold-duotone]"
                                                                : it.source == "collabiq-meeting"
                                                                  ? "vp:i-[solar--videocamera-record-bold-duotone]"
                                                                  : it.source == "collabiq-notes"
                                                                    ? "vp:i-[solar--pen-new-round-bold-duotone]"
                                                                    : connectorIcon.custom;
                                            const when = it.when ? new Date(it.when) : null;
                                            const open = async () => {
                                                if (it.openKind == "thread") return openThread({ id: it.openId } as any);
                                                // CollabIQ: straight to the email, conversation, invite, meeting or notes
                                                if (it.openKind == "collab" && it.openId)
                                                    return String(it.openId).startsWith("/collab/meet")
                                                        ? window.open(it.openId, "_blank", "noopener")
                                                        : m.route.set(it.openId);
                                                if (it.openKind == "connectors") return $U.dialog.open(ConnectorsDialog, {});
                                                if (it.openKind == "table" && it.openId) {
                                                    const { RepositoryRecords } = await import("@modules/repositories/RepositoryRecords");
                                                    return $U.dialog.open(RepositoryRecords, { entity: { id: it.openId } as any, tab: "quality" as any });
                                                }
                                                if (it.prompt) {
                                                    transient.html = it.prompt;
                                                    return ask();
                                                }
                                                it.url && window.open(it.url, "_blank");
                                            };
                                            return (
                                                <li data-attention-item data-source={it.source}>
                                                    <button type="button" onclick={open} disabled={!hub.connected && !!it.prompt}>
                                                        <i data-attention-icon class={icon} />
                                                        <span data-attention-body>
                                                            <b>{it.title}</b>
                                                            <small>{it.detail}</small>
                                                        </span>
                                                        {when && (
                                                            <small data-attention-when>
                                                                {it.source == "calendar"
                                                                    ? when.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" })
                                                                    : when.toLocaleDateString(undefined, { month: "short", day: "numeric" })}
                                                            </small>
                                                        )}
                                                        <span data-attention-action>{it.action}</span>
                                                    </button>
                                                    {it.url && (
                                                        <a data-attention-link href={it.url} target="_blank" rel="noopener" title={$L.l2900}>
                                                            <i class="vp:i-[hugeicons--arrow-up-right-01]" />
                                                        </a>
                                                    )}
                                                </li>
                                            );
                                        })}
                                    </ul>
                                )}
                                {!attention.loading && attention.items.length > 3 && (
                                    <button type="button" data-attention-more onclick={() => (attention.all = !attention.all)}>
                                        {attention.all ? $L.l1791 : `${$L.l1140} ${attention.items.length - 3} ${$L.l2970}`}
                                        <i class={attention.all ? "vp:i-[hugeicons--arrow-up-01]" : "vp:i-[hugeicons--arrow-down-01]"} />
                                    </button>
                                )}
                            </section>
                        )}
                        {/** What Work can make */}
                        {empty && mode == "work" && !!workStarters.length && (
                            <ul data-chat-starters data-work-starters>
                                {workStarters.map((s) => (
                                    <li>
                                        <button
                                            type="button"
                                            disabled={!hub.connected || transient.asking}
                                            onclick={() => {
                                                transient.html = s.text;
                                                ask();
                                            }}
                                        >
                                            <i class={s.icon} />
                                            <span>{s.text}</span>
                                        </button>
                                    </li>
                                ))}
                            </ul>
                        )}
                        {/** Starter questions */}
                        {empty && mode == "chat" && !!starters.length && (
                            <ul data-chat-starters>
                                {starters.map((s) => (
                                    <li>
                                        <button
                                            type="button"
                                            disabled={!hub.connected || transient.asking}
                                            onclick={() => {
                                                transient.html = s.text;
                                                ask();
                                            }}
                                        >
                                            <i class={starterIcon[s.route]} />
                                            <span>{s.text}</span>
                                        </button>
                                    </li>
                                ))}
                            </ul>
                        )}
                    </section>
                    {(workPanel.doc || workPanel.building) && m(WorkPanel, { live: liveStep() })}
                </div>,
            );
        },
    };
};
