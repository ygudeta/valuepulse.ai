import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import type { Collab } from "./collab";
import { clock, collabApi, copyText, duration } from "./collab";
import { recordHere, recorder, recorderElapsed } from "./CollabRecordings";
import { agentVoice, linesToSpeak } from "./agentVoice";

const tx = (s: string) => s;

// =====================================================================================================================
// A CollabIQ video meeting, Google Meet-style: a join screen (camera preview, microphone / speaker / camera choice,
// background, "Take notes with PulseIQ"), then the call (Jitsi, embedded) with a top bar and a notes panel.
// The video server is only contacted when you press Join (Jitsi's own lobby could sit there and drop its connection).
// =====================================================================================================================

const LANGUAGES: Array<[string, string]> = [
    ["auto", $L.l3619],
    ["en", "English"],
    ["es", "Español"],
    ["fr", "Français"],
    ["de", "Deutsch"],
    ["pt", "Português"],
    ["it", "Italiano"],
    ["am", "አማርኛ (Amharic)"],
    ["ar", "العربية"],
    ["hi", "हिन्दी"],
    ["zh", "中文"],
    ["ja", "日本語"],
];
const BACKGROUNDS: Array<[string, string]> = [
    ["none", $L.l3620],
    ["slight-blur", $L.l3621],
    ["blur", $L.l3622],
];
const pref = (k: string, v?: string) => {
    try {
        if (v == null) return localStorage.getItem(`vp.collab.meet.${k}`) ?? "";
        localStorage.setItem(`vp.collab.meet.${k}`, v);
    } catch {
        /* fine */
    }
    return v ?? "";
};
const loadScript = (src: string) =>
    new Promise<void>((ok, bad) => {
        if ((window as any).JitsiMeetExternalAPI) return ok();
        const el = document.createElement("script");
        el.src = src;
        el.onload = () => ok();
        el.onerror = () => bad(new Error("script"));
        document.head.appendChild(el);
    });

type Mt = Collab.Meeting & {
    found?: boolean;
    autoNotes?: boolean;
    notesTo?: string;
    notesLanguage?: string;
    seriesId?: string | null;
    repeat?: string | null;
};

export const CollabMeet: m.ClosureComponent = () => {
    const room = String(m.route.param("room") ?? "");
    // the signed-in person (may load after this page opens in a new tab)
    const meNow = () => (($V.user.me as any) ?? {}) as { name?: string; email?: string };
    const s = {
        phase: "lobby" as "lobby" | "joining" | "call" | "left" | "error",
        mt: null as Mt | null,
        error: "",
        mic: pref("mic") != "off",
        cam: pref("cam") != "off",
        devices: [] as Array<MediaDeviceInfo>,
        audioIn: pref("audioIn"),
        audioOut: pref("audioOut"),
        videoIn: pref("videoIn"),
        background: pref("background") || "none",
        level: 0,
        previewError: "",
        name: "",
        // notes
        notesOn: false,
        notesPanel: false,
        // the call's side panel (ours, on the right like Meet): people, chat, notes, brief
        panel: "" as "" | "people" | "chat" | "notes" | "brief",
        chat: [] as Array<{ from: string; mine: boolean; text: string; at: Date; private?: boolean }>,
        draft: "",
        myId: "",
        roster: [] as Array<{ id: string; name: string; role?: string }>,
        hands: new Set<string>(),
        invite: "",
        brief: null as
            null | "loading" | { brief: Collab.MeetingBrief; sources: { notes: number; chat: number; emails: number } },
        notesTo: "me",
        language: "auto",
        future: true,
        notesState: "off" as "off" | "starting" | "on" | "saving",
        people: 1,
        // the call's controls (our bar; Jitsi's own toolbar is hidden)
        muted: false,
        camOff: false,
        sharing: false,
        hand: false,
        blur: false,
        tiles: true,
        // AI agents that joined the meeting, and the meeting chat they post into (kept by CollabIQ, unlike the call's chat)
        agents: [] as Array<{ id: number; name: string; shortName: string }>,
        agentMuted: false,
        agentChannel: "",
        agentMsgs: [] as Array<{
            id: number;
            from: string;
            mine: boolean;
            text: string;
            at: Date;
            agent: boolean;
            private?: boolean;
        }>,
        chatOpen: false,
        chatUnread: 0,
        peopleOpen: false,
        menu: "" as "" | "mic" | "cam" | "more",
        callDevices: {} as Record<string, Array<{ deviceId: string; label: string }>>,
        current: {} as Record<string, string>,
        otherWays: false,
        now: new Date(),
    };
    let preview: MediaStream | null = null,
        video: HTMLVideoElement | null = null,
        api: any = null,
        audioCtx: AudioContext | null = null,
        meter: number | undefined,
        tick: number | undefined;

    const stopPreview = () => {
        preview?.getTracks().forEach((t) => t.stop());
        preview = null;
        clearInterval(meter);
        audioCtx?.close().catch(() => {});
        audioCtx = null;
    };
    const startPreview = async () => {
        stopPreview();
        if (!s.cam && !s.mic) return m.redraw();
        try {
            preview = await navigator.mediaDevices.getUserMedia({
                video: s.cam
                    ? { deviceId: s.videoIn ? { ideal: s.videoIn } : undefined, width: 1280, height: 720 }
                    : false,
                audio: s.mic ? { deviceId: s.audioIn ? { ideal: s.audioIn } : undefined } : false,
            });
            s.previewError = "";
            if (video) video.srcObject = preview;
            s.devices = await navigator.mediaDevices.enumerateDevices();
            if (s.mic && preview.getAudioTracks().length) {
                // the little level bars on the microphone button
                audioCtx = new AudioContext();
                const an = audioCtx.createAnalyser();
                an.fftSize = 256;
                audioCtx.createMediaStreamSource(preview).connect(an);
                const buf = new Uint8Array(an.frequencyBinCount);
                meter = window.setInterval(() => {
                    an.getByteFrequencyData(buf);
                    s.level = Math.min(1, buf.reduce((a, b) => a + b, 0) / buf.length / 60);
                    m.redraw();
                }, 120);
            }
        } catch (e: any) {
            s.previewError = e?.name == "NotAllowedError" ? $L.l3623 : $L.l3624;
        }
        m.redraw();
    };

    const notesLabel = () => LANGUAGES.find((l) => l[0] == s.language)?.[1] ?? "";
    /** start PulseIQ notes: records this tab (everyone's audio) and your microphone, then transcribes */
    // ---- PulseIQ notes: recorded inside the call (no screen-share prompt); tab capture only as a fallback ----
    let notesVia: "call" | "tab" | "" = "";
    let notesSince = 0;
    const callWindow = () => (api?.getIFrame?.() as HTMLIFrameElement | undefined)?.contentWindow ?? null;
    const callOrigin = () => new URL(s.mt?.joinUrl ?? "", location.href).origin;
    /** ask the call's page; resolves with its answer (or null after a few seconds) */
    const askCall = (cmd: string, wait = 5000) =>
        new Promise<any>((done) => {
            const w = callWindow();
            if (!w) return done(null);
            const on = (ev: MessageEvent) => {
                if (ev.origin != callOrigin() || ev.data?.collabiq != "notes") return;
                window.removeEventListener("message", on);
                clearTimeout(t);
                done(ev.data);
            };
            const t = setTimeout(() => (window.removeEventListener("message", on), done(null)), wait);
            window.addEventListener("message", on);
            w.postMessage({ collabiq: "notes", cmd }, callOrigin());
        });
    const announce = (on: boolean) =>
        api?.executeCommand("sendChatMessage", on ? `📝 ${s.name || $L.l3625} ${$L.l3626}` : `📝 ${$L.l3627}`);
    const startNotes = async () => {
        if (s.notesState != "off") return;
        s.notesState = "starting";
        m.redraw();
        if (s.mt?.found !== false && s.mt?.isOrganizer && s.mt.id)
            collabApi
                .notesSettings(s.mt.id, {
                    autoNotes: s.future && !!s.mt.seriesId,
                    notesTo: s.notesTo,
                    language: s.language == "auto" ? "" : s.language,
                    future: s.future,
                })
                .catch(() => {});
        const answer = await askCall("start");
        if (answer?.state == "started") {
            notesVia = "call";
            notesSince = Date.now();
        } else {
            // the call's page can't record (an older video server): share this tab instead
            await recordHere(
                {
                    camera: false,
                    mic: true,
                    title: s.mt?.title || $L.l3516,
                    meeting: {
                        id: s.mt?.found === false ? undefined : s.mt?.id,
                        notesTo: s.notesTo,
                        language: s.language,
                    },
                },
                () => {},
            );
            if (recorder.phase == "recording") notesVia = "tab";
        }
        s.notesState = notesVia ? "on" : "off";
        if (notesVia) {
            if (s.panel == "notes") s.panel = "";
            announce(true);
        } else
            $U.toast.open({
                type: "warning",
                message: tx("Notes couldn't start. Check the microphone permission and try again."),
            });
        m.redraw();
    };
    const stopNotes = async () => {
        if (s.notesState != "on") return;
        s.notesState = "saving";
        m.redraw();
        if (notesVia == "call") {
            const answer = await askCall("stop", 15000);
            const blob: Blob | null = answer?.blob ?? null;
            if (blob && blob.size > 2000) {
                const form = new FormData();
                form.append("title", s.mt?.title || $L.l3516);
                form.append("startedAt", new Date(notesSince).toISOString());
                form.append("durationSeconds", String(Math.round((Date.now() - notesSince) / 1000)));
                form.append("audio", blob, "meeting.webm");
                if (s.mt?.id && s.mt.found !== false) form.append("meetingId", s.mt.id);
                form.append("notesTo", s.notesTo);
                form.append("language", s.language || "auto");
                try {
                    await collabApi.upload(form);
                    $U.toast.open({
                        type: "success",
                        message: tx(
                            "Notes are on their way: they'll be in Recordings and the meeting chat in a few minutes.",
                        ),
                    });
                } catch (e: any) {
                    $U.toast.open({
                        type: "error",
                        message: e?.message ?? tx("The notes recording couldn't be saved."),
                    });
                }
            } else $U.toast.open({ type: "warning", message: tx("Nothing was recorded, so there are no notes.") });
        } else await recorder.stop?.();
        notesVia = "";
        s.notesState = "off";
        announce(false);
        m.redraw();
    };
    const notesElapsed = () => (notesVia == "call" ? (Date.now() - notesSince) / 1000 : recorderElapsed());

    const join = async () => {
        if (s.phase == "joining") return;
        pref("mic", s.mic ? "on" : "off");
        pref("cam", s.cam ? "on" : "off");
        pref("background", s.background);
        // notes start with the click (the browser only shares a tab right after one)
        s.phase = "joining";
        m.redraw();
        const base = new URL(s.mt?.joinUrl ?? "", location.href);
        try {
            await loadScript(`${base.origin}/external_api.js`);
        } catch {
            s.phase = "error";
            s.error = $L.l3227;
            return m.redraw();
        }
        const labelOf = (id: string, kind: string) => s.devices.find((d) => d.deviceId == id && d.kind == kind)?.label;
        stopPreview(); // the call opens the camera itself
        s.phase = "call";
        m.redraw();
        await new Promise((r) => requestAnimationFrame(r));
        const host = document.querySelector("[data-meet-stage]") as HTMLElement;
        const API = (window as any).JitsiMeetExternalAPI;
        api = new API(base.host, {
            roomName: room,
            parentNode: host,
            width: "100%",
            height: "100%",
            userInfo: { displayName: s.name, email: meNow().email },
            devices: {
                audioInput: labelOf(s.audioIn, "audioinput"),
                audioOutput: labelOf(s.audioOut, "audiooutput"),
                videoInput: labelOf(s.videoIn, "videoinput"),
            },
            configOverwrite: {
                prejoinConfig: { enabled: false },
                prejoinPageEnabled: false,
                startWithAudioMuted: !s.mic,
                startWithVideoMuted: !s.cam,
                subject: s.mt?.title || " ",
                disableDeepLinking: true,
                hideConferenceSubject: true,
                hideConferenceTimer: true,
                readOnlyName: true,
                enableWelcomePage: false,
                enableClosePage: false,
                // our own control bar replaces Jitsi's toolbar; no Jitsi recorder, pop-ups or labels
                toolbarButtons: [],
                toolbarConfig: { alwaysVisible: false, autoHideWhileChatIsOpen: true },
                notifications: [],
                disableSelfViewSettings: false,
                hideRecordingLabel: true,
                localRecording: { disable: true },
                recordingService: { enabled: false },
                fileRecordingsEnabled: false,
                liveStreamingEnabled: false,
                disableInviteFunctions: false,
                disableReactions: false,
                disableTileEnlargement: true,
                tileView: { numberOfVisibleTiles: 25 },
            },
            interfaceConfigOverwrite: {
                SHOW_JITSI_WATERMARK: false,
                SHOW_WATERMARK_FOR_GUESTS: false,
                MOBILE_APP_PROMO: false,
                SHOW_CHROME_EXTENSION_BANNER: false,
            },
        });
        const iframe = api.getIFrame() as HTMLIFrameElement;
        iframe.allow = "camera; microphone; display-capture; autoplay; clipboard-write; fullscreen";
        api.addListener("videoConferenceJoined", () => {
            // Meet's look: everyone in tiles (alone, you're one big tile with your name)
            api.executeCommand("setTileView", true);
            s.muted = !s.mic;
            s.camOff = !s.cam;
            s.blur = s.background != "none";
            if (s.background != "none") api.executeCommand("setBlurredBackground", s.background);
            if (s.notesOn && s.notesState == "off") setTimeout(startNotes, 1500);
        });
        const count = () => ((s.people = api?.getNumberOfParticipants?.() ?? s.people), m.redraw());
        api.addListener("participantJoined", count);
        api.addListener("participantLeft", count);
        api.addListener("videoConferenceLeft", () => leave());
        const set = (k: keyof typeof s, v: any) => (((s as any)[k] = v), m.redraw());
        api.addListener("audioMuteStatusChanged", (e: any) => set("muted", e.muted));
        api.addListener("videoMuteStatusChanged", (e: any) => set("camOff", e.muted));
        api.addListener("screenSharingStatusChanged", (e: any) => set("sharing", e.on));
        api.addListener("tileViewChanged", (e: any) => set("tiles", e.enabled));
        // our chat and people panels, fed by the call's events
        api.addListener("incomingMessage", (e: any) => {
            s.chat.push({
                from: e.nick || tx("Guest"),
                mine: false,
                text: e.message,
                at: new Date(),
                private: !!e.privateMessage,
            });
            if (s.panel != "chat") s.chatUnread++;
            m.redraw();
        });
        api.addListener(
            "outgoingMessage",
            (e: any) => (
                s.chat.push({ from: s.name, mine: true, text: e.message, at: new Date(), private: !!e.privateMessage }),
                m.redraw()
            ),
        );
        const roster = async () => {
            try {
                const info = await api?.getRoomsInfo();
                const main = info?.rooms?.find((r: any) => r.isMainRoom) ?? info?.rooms?.[0];
                s.roster = (main?.participants ?? []).map((p: any) => ({
                    id: p.id,
                    name: p.displayName || tx("Guest"),
                    role: p.role,
                }));
            } catch {
                s.roster = (api?.getParticipantsInfo?.() ?? []).map((p: any) => ({
                    id: p.participantId,
                    name: p.displayName || p.formattedDisplayName || tx("Guest"),
                }));
            }
            m.redraw();
        };
        api.addListener("videoConferenceJoined", (e: any) => ((s.myId = e.id), roster()));
        api.addListener("participantJoined", roster);
        api.addListener("participantLeft", roster);
        api.addListener("displayNameChange", roster);
        api.addListener("raiseHandUpdated", (e: any) => {
            if (e.handRaised) s.hands.add(e.id);
            else s.hands.delete(e.id);
            if (e.id == s.myId || !e.id) s.hand = !!e.handRaised;
            m.redraw();
        });
        api.addListener("readyToClose", () => leave());
    };
    // ---- the control bar ----
    const cmd = (name: string, ...args: Array<unknown>) => (
        api?.executeCommand(name, ...args),
        (s.menu = ""),
        m.redraw()
    );
    const openMenu = async (which: "mic" | "cam" | "more") => {
        if (s.menu == which) return void (s.menu = "");
        s.menu = which;
        if (which != "more" && api) {
            try {
                const all = await api.getAvailableDevices();
                const cur = await api.getCurrentDevices();
                s.callDevices = all ?? {};
                s.current = {
                    audioInput: cur?.audioInput?.deviceId,
                    audioOutput: cur?.audioOutput?.deviceId,
                    videoInput: cur?.videoInput?.deviceId,
                };
            } catch {
                /* the menu still shows */
            }
        }
        m.redraw();
    };
    const pickDevice = (kind: string, d: { deviceId: string; label: string }) => {
        if (kind == "audioInput") api?.setAudioInputDevice(d.label, d.deviceId);
        if (kind == "audioOutput") api?.setAudioOutputDevice(d.label, d.deviceId);
        if (kind == "videoInput") api?.setVideoInputDevice(d.label, d.deviceId);
        s.current[kind] = d.deviceId;
        s.menu = "";
    };
    const deviceMenu = (kinds: Array<[string, string]>) => (
        <div data-call-menu onclick={(e: Event) => e.stopPropagation()}>
            {kinds.map(([kind, title]) => (
                <section>
                    <h5>{title}</h5>
                    {(s.callDevices[kind] ?? []).map((d) => (
                        <button
                            type="button"
                            data-on={s.current[kind] == d.deviceId}
                            onclick={() => pickDevice(kind, d)}
                        >
                            <i
                                class={
                                    s.current[kind] == d.deviceId
                                        ? "vp:i-[solar--check-circle-bold]"
                                        : "vp:i-[solar--record-linear]"
                                }
                            />
                            <span>{d.label || kind}</span>
                        </button>
                    ))}
                </section>
            ))}
        </div>
    );
    const togglePanel = (p: "people" | "chat" | "notes" | "brief") => {
        s.panel = s.panel == p ? "" : p;
        s.menu = "";
        if (s.panel == "chat") s.chatUnread = 0;
        if (s.panel == "brief" && !s.brief && s.mt?.id && s.mt.found !== false) {
            s.brief = "loading";
            collabApi
                .meetingBrief(s.mt.id)
                .then((b) => (s.brief = b))
                .catch(() => (s.brief = null))
                .finally(() => m.redraw());
        }
        m.redraw();
    };
    // ---- AI agents: they join when the meeting starts, post a status, answer questions typed in the chat ----
    let agentTimer: number | undefined,
        agentSeen = new Set<number>(),
        gone = false, // left the call or the page: nothing more is spoken
        openedAt = Date.now();
    const voices = agentVoice(() => $V.api.endpoints.root);
    const hush = () => voices.hush();
    const say = (agentId: number, text: string) => {
        // only to someone who is in the call; muted: the chat message is still there
        if (s.phase != "call" || gone || s.agentMuted) return;
        voices.say(agentId, text);
    };
    const expectedAgents = () => (s.mt?.attendees ?? []).filter((a) => a.agent && a.status == "accepted").length;
    let polling = false, // one round at a time, also on a slow connection
        heardOnce = false;
    const pollAgents = async () => {
        const id = s.mt?.id;
        if (polling || gone || !id || s.mt?.found === false || !expectedAgents()) return;
        polling = true;
        try {
            if (!s.agentChannel || s.agents.length < expectedAgents()) {
                const r = await collabApi.agentsJoin(id);
                s.agents = r.agents;
                if (r.channelId) s.agentChannel = r.channelId;
            }
            // before joining, only the agents are brought in: their messages are read (and spoken) once you're in the call
            if (!s.agentChannel || s.phase != "call") return m.redraw();
            const me = Number(($V.user.me as any)?.id ?? 0);
            const ids = new Set(s.agents.map((a) => a.id));
            const r = await collabApi.chat(s.agentChannel);
            const fresh = r.items.filter((x) => !x.deleted && !agentSeen.has(x.id)); // everything in the meeting's own thread: agents' updates and answers, and every participant's questions
            const inOrder = [...fresh].sort((a, b) => a.id - b.id);
            for (const x of inOrder) {
                agentSeen.add(x.id);
                s.agentMsgs.push({ id: x.id, from: x.author, mine: x.userId == me, text: x.body, at: new Date(x.createdAt), agent: ids.has(x.userId) });
            }
            const fromAgents = inOrder.filter((x) => ids.has(x.userId));
            const start = s.mt?.startsAt ? new Date(s.mt.startsAt).getTime() : openedAt;
            for (const x of linesToSpeak(fromAgents, !heardOnce, start, openedAt)) {
                say(x.userId, `${x.author.replace(/\s*\(AI agent\)\s*$/i, "")}. ${x.body}`);
                if (s.panel != "chat") s.chatUnread++;
            }
            if (fromAgents.length) heardOnce = true;
        } catch (e: any) {
            // not invited: asking again won't change that. Anything else is tried on the next round
            if ((e?.code ?? e?.status) == 403) clearInterval(agentTimer);
        } finally {
            polling = false;
        }
        m.redraw();
    };
    // agents invited to this meeting join when it starts and post their status in its chat
    const watchAgents = () => {
        clearInterval(agentTimer);
        if (gone || !expectedAgents()) return;
        pollAgents();
        agentTimer = window.setInterval(pollAgents, 4000);
    };
    const stopAgents = () => {
        gone = true;
        clearInterval(agentTimer);
        hush();
    };
    const agentMention =(text: string) =>
        s.agents.some((a) => new RegExp("@\\s*" + a.shortName.replace(/[.*+?^${}()|[\]\\]/g, "\\$&") + "\\b", "i").test(text));
    const sendChat = async () => {
        const text = s.draft.trim();
        if (!text) return;
        // a question for an agent goes to the meeting chat, where the agent answers; everything else to the call
        if (s.mt?.id && agentMention(text)) {
            s.draft = "";
            try {
                await collabApi.agentsAsk(s.mt.id, text);
            } catch {
                /* toast shown */
            }
            pollAgents();
            return;
        }
        if (!api) return;
        api.executeCommand("sendChatMessage", text);
        s.draft = "";
    };
    const inviteGuest = async () => {
        const email = s.invite.trim();
        if (!email || !s.mt?.id) return;
        try {
            await collabApi.updateMeeting(s.mt.id, {
                attendees: [...s.mt.attendees.map((a) => a.email), email],
                replaceAttendees: true,
            });
            s.mt = { ...s.mt, attendees: [...s.mt.attendees, { email, status: "needs-action" } as Collab.Attendee] };
            s.invite = "";
            $U.toast.open({ type: "success", message: `${tx("Invite sent to")} ${email}` });
        } catch {
            /* toast shown */
        }
        m.redraw();
    };
    /** "daniel.okafor@…" → "Daniel Okafor" when an invite has no name */
    const nameOf = (a: { name?: string | null; email: string }) =>
        a.name ||
        a.email
            .split("@")[0]!
            .split(/[._-]+/)
            .map((w) => w.charAt(0).toUpperCase() + w.slice(1))
            .join(" ");
    const panelView = () => {
        const tabs: Array<[typeof s.panel, string, string]> = [
            ["people", tx("People"), "vp:i-[solar--users-group-rounded-linear]"],
            ["chat", tx("Chat"), "vp:i-[solar--chat-round-line-linear]"],
            ["notes", tx("Notes"), "vp:i-[solar--pen-new-round-linear]"],
            ...(s.mt?.found !== false
                ? ([["brief", tx("Brief"), "vp:i-[solar--magic-stick-3-linear]"]] as Array<
                      [typeof s.panel, string, string]
                  >)
                : []),
        ];
        const initials2 = (n: string) =>
            n
                .split(/\s+/)
                .map((x) => x[0])
                .join("")
                .slice(0, 2)
                .toUpperCase();
        return (
            <aside data-meet-side>
                <header data-side-tabs>
                    {tabs.map(([k, l, icon]) => (
                        <button type="button" data-active={s.panel == k} onclick={() => togglePanel(k as any)}>
                            <i class={icon} /> {l}
                            {k == "chat" && s.chatUnread > 0 && <b>{s.chatUnread}</b>}
                        </button>
                    ))}
                    <button type="button" data-plain data-close aria-label={tx("Close")} onclick={() => (s.panel = "")}>
                        <i class="vp:i-[solar--close-circle-linear]" />
                    </button>
                </header>
                {s.panel == "people" && (
                    <section data-side-people>
                        {s.mt?.isOrganizer && (
                            <div data-invite>
                                <input
                                    type="email"
                                    placeholder={tx("Invite by email")}
                                    value={s.invite}
                                    oninput={(e: Event) => (s.invite = (e.target as HTMLInputElement).value)}
                                    onkeydown={(e: KeyboardEvent) => void (e.key == "Enter" && inviteGuest())}
                                />
                                <button
                                    type="button"
                                    data-primary
                                    disabled={!s.invite.includes("@")}
                                    onclick={inviteGuest}
                                >
                                    {tx("Invite")}
                                </button>
                            </div>
                        )}
                        <button
                            type="button"
                            data-copy
                            onclick={() => copyText(s.mt?.joinUrl ?? "", tx("Meeting link copied"))}
                        >
                            <i class="vp:i-[solar--link-linear]" /> {tx("Copy the joining link")}
                        </button>
                        <h5>
                            {tx("In the call")} · {s.roster.length || s.people}
                        </h5>
                        <ul>
                            {s.roster.map((p) => (
                                <li>
                                    <span
                                        data-avatar
                                        style={`--h:${[...p.name].reduce((a, c) => a + c.charCodeAt(0), 0) % 360}`}
                                    >
                                        {initials2(p.name)}
                                    </span>
                                    <span data-who>
                                        <b>
                                            {p.name}
                                            {p.id == s.myId && ` (${tx("you")})`}
                                        </b>
                                        <small>
                                            {p.name == s.mt?.organizer
                                                ? tx("Organizer")
                                                : p.role == "moderator"
                                                  ? tx("Host")
                                                  : tx("Guest")}
                                        </small>
                                    </span>
                                    {s.hands.has(p.id) && (
                                        <i data-hand class="vp:i-[lucide--hand]" title={tx("Hand raised")} />
                                    )}
                                    {p.id == s.myId && (
                                        <i
                                            class={
                                                s.muted ? "vp:i-[lucide--mic-off]" : "vp:i-[solar--microphone-3-linear]"
                                            }
                                        />
                                    )}
                                </li>
                            ))}
                        </ul>
                        {s.agents.length > 0 && (
                            <>
                                <h5>
                                    {tx("AI agents")} · {s.agents.length}
                                </h5>
                                <ul data-agents-in>
                                    {s.agents.map((a) => (
                                        <li data-agent-in>
                                            <span
                                                data-avatar
                                                data-agent
                                                style={`--h:${[...a.name].reduce((x, c) => x + c.charCodeAt(0), 0) % 360}`}
                                            >
                                                {initials2(a.shortName)}
                                            </span>
                                            <span data-who>
                                                <b>{a.name.replace(/\s*\(AI agent\)\s*$/i, "")}</b>
                                                <small>{tx("In the meeting chat")}</small>
                                            </span>
                                            <small data-agent-badge>{tx("AI agent")}</small>
                                        </li>
                                    ))}
                                </ul>
                            </>
                        )}
                        {s.mt && s.mt.found !== false && s.mt.attendees.some((a) => !s.agents.some((g) => g.name == a.name)) && (
                            <>
                                <h5>{tx("Invited")}</h5>
                                <ul data-invited>
                                    {s.mt.attendees
                                        .filter(
                                            (a) =>
                                                !s.roster.some((p) => p.name.toLowerCase() == nameOf(a).toLowerCase()) &&
                                                !s.agents.some((g) => g.name == a.name),
                                        )
                                        .map((a) => (
                                            <li>
                                                <span data-avatar data-dim>
                                                    {initials2(nameOf(a))}
                                                </span>
                                                <span data-who>
                                                    <b title={a.email}>{nameOf(a)}</b>
                                                    <small>
                                                        {a.status == "accepted"
                                                            ? tx("Said yes")
                                                            : a.status == "declined"
                                                              ? tx("Said no")
                                                              : a.status == "tentative"
                                                                ? tx("Maybe")
                                                                : tx("Hasn't answered")}
                                                    </small>
                                                </span>
                                            </li>
                                        ))}
                                </ul>
                            </>
                        )}
                    </section>
                )}
                {s.panel == "chat" && (
                    <section data-side-chat>
                        <p data-chat-note>
                            <i class="vp:i-[solar--info-circle-linear]" />{" "}
                            {s.agents.length > 0
                                ? tx("Messages are seen by everyone in the call and disappear when it ends, except messages that mention an AI agent: those are kept in the meeting chat under your name, processed by AI and noted in the audit log. AI agents' replies are kept too.")
                                : tx("Messages are seen by everyone in the call and disappear when it ends.")}
                        </p>
                        {s.agents.length > 0 && (
                            <p data-chat-note data-agents-note>
                                <i class="vp:i-[solar--chat-round-dots-linear]" />{" "}
                                {tx("AI agents are in this chat. Mention @Name in a message to ask one.")}
                            </p>
                        )}
                        <ul role="log" aria-live="polite" onupdate={({ dom }) => (dom.scrollTop = dom.scrollHeight)}>
                            {(() => {
                                const all = [...s.chat.map((x) => ({ ...x, agent: false })), ...s.agentMsgs].sort(
                                    (a, b) => a.at.getTime() - b.at.getTime(),
                                );
                                return all.map((x, i) => {
                                    const grouped = i > 0 && all[i - 1]!.from == x.from;
                                    return (
                                        <li data-mine={x.mine} data-grouped={grouped} data-agent-msg={x.agent}>
                                            {!grouped && (
                                                <small>
                                                    <b>{x.mine ? tx("You") : x.agent ? x.from.replace(/\s*\(AI agent\)\s*$/i, "") : x.from}</b>
                                                    {x.agent && <span data-agent-badge>{tx("AI agent")}</span>}{" "}
                                                    {clock(x.at)}
                                                    {x.private && ` · ${tx("private")}`}
                                                </small>
                                            )}
                                            <p>{x.text}</p>
                                        </li>
                                    );
                                });
                            })()}
                        </ul>
                        {s.agents.length > 0 && (
                            <div data-agent-asks>
                                {s.agents.map((a) => (
                                    <button type="button" data-plain onclick={() => (s.draft = `@${a.shortName} ${s.draft}`)}>
                                        @{a.shortName}
                                    </button>
                                ))}
                            </div>
                        )}
                        {agentMention(s.draft) && (
                            <p data-chat-note data-keep-note role="status">
                                <i class="vp:i-[solar--archive-linear]" />{" "}
                                {tx("This message will be kept in the meeting chat and processed by AI.")}
                            </p>
                        )}
                        <div data-chat-send>
                            <input
                                type="text"
                                placeholder={tx("Send a message")}
                                value={s.draft}
                                oninput={(e: Event) => (s.draft = (e.target as HTMLInputElement).value)}
                                onkeydown={(e: KeyboardEvent) => void (e.key == "Enter" && sendChat())}
                            />
                            <button
                                type="button"
                                data-send
                                disabled={!s.draft.trim()}
                                title={tx("Send")}
                                onclick={sendChat}
                            >
                                <i class="vp:i-[solar--plain-2-bold]" />
                            </button>
                        </div>
                    </section>
                )}
                {s.panel == "notes" &&
                    (s.notesState == "on" ? (
                        <section data-notes-card data-in-call>
                            <h3>{$L.l3665}</h3>
                            <p>
                                {duration(notesElapsed())} · {notesLabel()}
                            </p>
                            <p>
                                {tx(
                                    "When the meeting ends (or you stop), the transcript, summary, decisions and action items appear in Recordings and the meeting's chat.",
                                )}
                            </p>
                            <button type="button" data-wide onclick={stopNotes}>
                                {$L.l3660}
                            </button>
                        </section>
                    ) : (
                        notesSettings(true)
                    ))}
                {s.panel == "brief" && (
                    <section data-side-brief>
                        {s.brief == "loading" || s.brief == null ? (
                            <p data-loading>
                                <span data-spinner />{" "}
                                {tx("PulseIQ is reading the emails, chat and past notes for this meeting…")}
                            </p>
                        ) : (
                            <>
                                <p data-summary>{s.brief.brief.summary}</p>
                                {(s.brief.brief.prep?.length ?? 0) > 0 && (
                                    <>
                                        <h5>{tx("To cover")}</h5>
                                        <ul>
                                            {s.brief.brief.prep!.map((x) => (
                                                <li>{x}</li>
                                            ))}
                                        </ul>
                                    </>
                                )}
                                {(s.brief.brief.openItems?.length ?? 0) > 0 && (
                                    <>
                                        <h5>{tx("Open items")}</h5>
                                        <ul>
                                            {s.brief.brief.openItems!.map((x) => (
                                                <li>
                                                    {x.task}
                                                    {x.owner && <em> · {x.owner}</em>}
                                                </li>
                                            ))}
                                        </ul>
                                    </>
                                )}
                                {(s.brief.brief.questions?.length ?? 0) > 0 && (
                                    <>
                                        <h5>{tx("Worth asking")}</h5>
                                        <ul>
                                            {s.brief.brief.questions!.map((x) => (
                                                <li>{x}</li>
                                            ))}
                                        </ul>
                                    </>
                                )}
                                {s.mt?.agenda && (
                                    <>
                                        <h5>{tx("Agenda")}</h5>
                                        <p data-agenda>{s.mt.agenda}</p>
                                    </>
                                )}
                            </>
                        )}
                    </section>
                )}
            </aside>
        );
    };

    const controls = () => (
        <footer data-call-bar onclick={() => s.menu && ((s.menu = ""), m.redraw())}>
            <div data-call-left>
                <b>{clock(s.now)}</b>
                <span>|</span>
                <span data-title>{s.mt?.found === false ? room : s.mt?.title}</span>
            </div>
            <div data-call-center>
                <span data-split data-off={s.muted}>
                    <button
                        type="button"
                        data-chev
                        title={tx("Audio settings")}
                        onclick={(e: Event) => (e.stopPropagation(), openMenu("mic"))}
                    >
                        <i class="vp:i-[solar--alt-arrow-up-linear]" />
                    </button>
                    <button
                        type="button"
                        data-main
                        title={s.muted ? tx("Turn on microphone") : tx("Turn off microphone")}
                        onclick={() => cmd("toggleAudio")}
                    >
                        <i class={s.muted ? "vp:i-[lucide--mic-off]" : "vp:i-[solar--microphone-3-bold]"} />
                    </button>
                    {s.menu == "mic" &&
                        deviceMenu([
                            ["audioInput", tx("Microphone")],
                            ["audioOutput", tx("Speakers")],
                        ])}
                </span>
                <span data-split data-off={s.camOff}>
                    <button
                        type="button"
                        data-chev
                        title={tx("Video settings")}
                        onclick={(e: Event) => (e.stopPropagation(), openMenu("cam"))}
                    >
                        <i class="vp:i-[solar--alt-arrow-up-linear]" />
                    </button>
                    <button
                        type="button"
                        data-main
                        title={s.camOff ? tx("Turn on camera") : tx("Turn off camera")}
                        onclick={() => cmd("toggleVideo")}
                    >
                        <i class={s.camOff ? "vp:i-[lucide--camera-off]" : "vp:i-[solar--videocamera-record-bold]"} />
                    </button>
                    {s.menu == "cam" && deviceMenu([["videoInput", tx("Camera")]])}
                </span>
                <button
                    type="button"
                    data-ctl
                    data-on={s.sharing}
                    title={s.sharing ? tx("Stop presenting") : tx("Present now")}
                    onclick={() => cmd("toggleShareScreen")}
                >
                    <i class="vp:i-[lucide--monitor-up]" />
                </button>
                <button
                    type="button"
                    data-ctl
                    data-on={s.blur}
                    title={s.blur ? tx("Turn off background blur") : tx("Blur your background")}
                    onclick={() => ((s.blur = !s.blur), cmd("setBlurredBackground", s.blur ? "slight-blur" : "none"))}
                >
                    <i class="vp:i-[lucide--sparkles]" />
                </button>
                <button
                    type="button"
                    data-ctl
                    data-on={s.hand}
                    title={s.hand ? tx("Lower hand") : tx("Raise hand")}
                    onclick={() => ((s.hand = !s.hand), cmd("toggleRaiseHand"))}
                >
                    <i class="vp:i-[lucide--hand]" />
                </button>
                <span data-split data-plain-split>
                    <button
                        type="button"
                        data-ctl
                        title={tx("More options")}
                        onclick={(e: Event) => (e.stopPropagation(), openMenu("more"))}
                    >
                        <i class="vp:i-[solar--menu-dots-bold]" />
                    </button>
                    {s.menu == "more" && (
                        <div data-call-menu onclick={(e: Event) => e.stopPropagation()}>
                            <button type="button" onclick={() => cmd("setTileView", !s.tiles)}>
                                <i class="vp:i-[solar--widget-4-linear]" />
                                <span>{s.tiles ? tx("Spotlight the speaker") : tx("Show everyone in tiles")}</span>
                            </button>
                            <button type="button" onclick={() => cmd("toggleVirtualBackgroundDialog")}>
                                <i class="vp:i-[solar--gallery-wide-linear]" />
                                <span>{tx("Backgrounds and effects")}</span>
                            </button>
                            <button type="button" onclick={() => ((s.menu = ""), togglePanel("notes"))}>
                                <i class="vp:i-[solar--pen-new-round-linear]" />
                                <span>{tx("Take notes with PulseIQ")}</span>
                            </button>
                            <button
                                type="button"
                                onclick={() => (
                                    (s.menu = ""),
                                    copyText(s.mt?.joinUrl ?? "", tx("Meeting link copied"))
                                )}
                            >
                                <i class="vp:i-[solar--link-linear]" />
                                <span>{tx("Copy the meeting link")}</span>
                            </button>
                            <button
                                type="button"
                                onclick={() => (
                                    (s.menu = ""),
                                    document.documentElement.requestFullscreen?.().catch(() => {})
                                )}
                            >
                                <i class="vp:i-[solar--maximize-square-linear]" />
                                <span>{tx("Full screen")}</span>
                            </button>
                        </div>
                    )}
                </span>
                <button
                    type="button"
                    data-leave
                    title={tx("Leave call")}
                    onclick={() => (api ? api.executeCommand("hangup") : leave(), setTimeout(leave, 1500))}
                >
                    <i class="vp:i-[lucide--phone-off]" />
                </button>
            </div>
            <div data-call-right>
                <button
                    type="button"
                    data-ctl-flat
                    data-on={s.panel == "chat"}
                    title={tx("Chat with everyone")}
                    onclick={() => togglePanel("chat")}
                >
                    <i class="vp:i-[solar--chat-round-line-linear]" />
                    {s.chatUnread > 0 && <b>{s.chatUnread}</b>}
                </button>
                <button
                    type="button"
                    data-ctl-flat
                    data-on={s.panel == "people"}
                    title={tx("People")}
                    onclick={() => togglePanel("people")}
                >
                    <i class="vp:i-[solar--users-group-rounded-linear]" />
                    <b data-count>{s.people}</b>
                </button>
                <button
                    type="button"
                    data-ctl-flat
                    data-on={s.panel == "notes" || s.notesState == "on"}
                    title={tx("Take notes with PulseIQ")}
                    onclick={() => togglePanel("notes")}
                >
                    <i class="vp:i-[solar--pen-new-round-linear]" />
                </button>
                {s.mt?.found !== false && (
                    <button
                        type="button"
                        data-ctl-flat
                        data-on={s.panel == "brief"}
                        title={tx("Meeting brief by PulseIQ")}
                        onclick={() => togglePanel("brief")}
                    >
                        <i class="vp:i-[solar--magic-stick-3-linear]" />
                    </button>
                )}
            </div>
        </footer>
    );

    const leave = async () => {
        if (s.phase == "left") return;
        stopAgents(); // at once: saving notes below can take a while
        if (s.notesState == "on") await stopNotes();
        api?.dispose();
        api = null;
        s.phase = "left";
        m.redraw();
    };

    const when = () => {
        const mt = s.mt;
        if (!mt || mt.found === false) return null;
        const st = new Date(mt.startsAt),
            en = new Date(mt.endsAt);
        if (s.now > en) return [$L.l3628, clock(en)];
        if (s.now >= st) return [$L.l3629, clock(st)];
        const today = st.toDateString() == s.now.toDateString();
        return [
            $L.l3630,
            today
                ? clock(st)
                : `${st.toLocaleDateString([], { weekday: "short", month: "short", day: "numeric" })}, ${clock(st)}`,
        ];
    };
    const deviceSelect = (kind: MediaDeviceKind, value: string, icon: string, set: (v: string) => void) => {
        const list = s.devices.filter((d) => d.kind == kind);
        if (!list.length) return null;
        return (
            <label data-device>
                <i class={icon} />
                <select
                    value={value || list[0]!.deviceId}
                    onchange={(e: Event) => {
                        set((e.target as HTMLSelectElement).value);
                        if (kind != "audiooutput") startPreview();
                        else (video as any)?.setSinkId?.((e.target as HTMLSelectElement).value).catch(() => {});
                    }}
                >
                    {list.map((d, i) => (
                        <option value={d.deviceId}>{d.label || `${kind} ${i + 1}`}</option>
                    ))}
                </select>
            </label>
        );
    };

    const notesSettings = (inCall: boolean) => (
        <section data-notes-card data-in-call={inCall}>
            <h3>{$L.l3631}</h3>
            <label data-notes-row>
                <i class="vp:i-[solar--letter-linear]" />
                <span>
                    <small>{$L.l3632}</small>
                    <select
                        value={s.notesTo}
                        onchange={(e: Event) => (s.notesTo = (e.target as HTMLSelectElement).value)}
                    >
                        <option value="me">{$L.l3633}</option>
                        <option value="host">{$L.l3634}</option>
                        <option value="everyone">{$L.l3635}</option>
                    </select>
                </span>
            </label>
            <label data-notes-row>
                <i class="vp:i-[solar--global-linear]" />
                <span>
                    <small>{$L.l3636}</small>
                    <select
                        value={s.language}
                        onchange={(e: Event) => (s.language = (e.target as HTMLSelectElement).value)}
                    >
                        {LANGUAGES.map(([v, l]) => (
                            <option value={v}>{l}</option>
                        ))}
                    </select>
                </span>
            </label>
            <p data-notes-row>
                <i class="vp:i-[solar--shield-check-linear]" />
                <span>
                    {tx(
                        "The meeting's audio is recorded to write the transcript and notes. They're kept in your WorkIQ (CollabIQ › Recordings), private unless you share them. Everyone in the call is told notes are on.",
                    )}
                </span>
            </p>
            {s.mt?.seriesId && s.mt.isOrganizer && (
                <label data-notes-row data-check>
                    <input type="checkbox" checked={s.future} onchange={() => (s.future = !s.future)} />
                    <span>{$L.l3637}</span>
                </label>
            )}
            <button
                type="button"
                data-primary
                data-wide
                disabled={s.notesState == "starting"}
                onclick={() => (inCall ? startNotes() : ((s.notesOn = true), (s.notesPanel = false)))}
            >
                {s.notesState == "starting" ? $L.l3638 : `${inCall ? $L.l3639 : $L.l3640} (${notesLabel()})`}
            </button>
        </section>
    );

    const lobby = () => {
        const w = when();
        return (
            <div data-meet-lobby>
                <header data-meet-brand>
                    <a href="/collab" onclick={(e: Event) => (e.preventDefault(), m.route.set("/collab"))}>
                        <i class="vp:i-[solar--videocamera-record-bold-duotone]" />
                        <b>CollabIQ</b> <span>Meet</span>
                    </a>
                    <span data-me>
                        <small>{meNow().email}</small>
                        <span data-avatar data-small>
                            {(s.name || "?").slice(0, 1)}
                        </span>
                    </span>
                </header>
                <div data-meet-lobby-body>
                    <div data-meet-preview-col>
                        <div data-meet-preview data-off={!s.cam}>
                            {[
                                <video
                                    key="v"
                                    autoplay
                                    muted
                                    playsinline
                                    oncreate={({ dom }) => (
                                        (video = dom as HTMLVideoElement),
                                        preview && (video.srcObject = preview)
                                    )}
                                />,
                            ]}
                            {!s.cam && <p data-cam-off>{$L.l3641}</p>}
                            {s.previewError && <p data-cam-off>{s.previewError}</p>}
                            <span data-name-tag>{s.name}</span>
                            <div data-preview-tools>
                                <button
                                    type="button"
                                    data-round
                                    data-off={!s.mic}
                                    title={s.mic ? $L.l3642 : $L.l3643}
                                    onclick={() => ((s.mic = !s.mic), startPreview())}
                                    style={`--lvl:${s.mic ? s.level.toFixed(2) : 0}`}
                                >
                                    <i class={s.mic ? "vp:i-[solar--microphone-3-bold]" : "vp:i-[lucide--mic-off]"} />
                                </button>
                                <button
                                    type="button"
                                    data-round
                                    data-off={!s.cam}
                                    title={s.cam ? $L.l3644 : $L.l3645}
                                    onclick={() => ((s.cam = !s.cam), startPreview())}
                                >
                                    <i
                                        class={
                                            s.cam
                                                ? "vp:i-[solar--videocamera-record-bold]"
                                                : "vp:i-[lucide--camera-off]"
                                        }
                                    />
                                </button>
                            </div>
                        </div>
                        <div data-device-row>
                            {deviceSelect("audioinput", s.audioIn, "vp:i-[solar--microphone-3-linear]", (v) =>
                                pref("audioIn", (s.audioIn = v)),
                            )}
                            {deviceSelect("audiooutput", s.audioOut, "vp:i-[solar--volume-loud-linear]", (v) =>
                                pref("audioOut", (s.audioOut = v)),
                            )}
                            {deviceSelect("videoinput", s.videoIn, "vp:i-[solar--videocamera-linear]", (v) =>
                                pref("videoIn", (s.videoIn = v)),
                            )}
                            <label data-device>
                                <i class="vp:i-[solar--gallery-wide-linear]" />
                                <select
                                    value={s.background}
                                    onchange={(e: Event) => (s.background = (e.target as HTMLSelectElement).value)}
                                >
                                    {BACKGROUNDS.map(([v, l]) => (
                                        <option value={v}>{l}</option>
                                    ))}
                                </select>
                            </label>
                        </div>
                    </div>
                    <div data-meet-join-col>
                        <h1 title={s.mt?.title}>{s.mt?.found === false ? $L.l3646 : (s.mt?.title ?? "…")}</h1>
                        {w && (
                            <p data-when>
                                <small>
                                    <i class="vp:i-[solar--calendar-linear]" /> {w[0]}
                                </small>
                                <b>{w[1]}</b>
                            </p>
                        )}
                        {s.mt?.repeat && <p data-sub>{s.mt.repeat}</p>}
                        {s.notesPanel ? (
                            notesSettings(false)
                        ) : (
                            <div data-notes-pill data-on={s.notesOn}>
                                <i class="vp:i-[solar--pen-new-round-bold-duotone]" />
                                <span>
                                    <b>{s.notesOn ? $L.l3647 : $L.l3648}</b>
                                    <small>
                                        {s.notesOn
                                            ? `${s.notesTo == "everyone" ? $L.l3649 : s.notesTo == "host" ? $L.l3650 : $L.l3651} · ${notesLabel()}`
                                            : $L.l3652}
                                    </small>
                                </span>
                                {s.notesOn ? (
                                    <button type="button" data-plain onclick={() => (s.notesOn = false)}>
                                        {$L.l3653}
                                    </button>
                                ) : (
                                    <button type="button" onclick={() => (s.notesPanel = true)}>
                                        {$L.l3073}
                                    </button>
                                )}
                            </div>
                        )}
                        <button type="button" data-join disabled={s.phase == "joining"} onclick={join}>
                            {s.phase == "joining" ? $L.l3654 : $L.l3655}
                        </button>
                        <div data-other-ways>
                            <button type="button" data-plain onclick={() => (s.otherWays = !s.otherWays)}>
                                {$L.l3656} <i class="vp:i-[solar--alt-arrow-down-linear]" />
                            </button>
                            {s.otherWays && (
                                <ul data-menu>
                                    <li>
                                        <button
                                            type="button"
                                            onclick={() => (
                                                (s.otherWays = false),
                                                copyText(s.mt?.joinUrl ?? "", $L.l3657)
                                            )}
                                        >
                                            <i class="vp:i-[solar--link-linear]" /> {$L.l3658}
                                        </button>
                                    </li>
                                    <li>
                                        <button
                                            type="button"
                                            onclick={() => (
                                                (s.otherWays = false),
                                                window.open(s.mt?.joinUrl, "_blank", "noopener")
                                            )}
                                        >
                                            <i class="vp:i-[solar--square-top-up-linear]" /> {$L.l3659}
                                        </button>
                                    </li>
                                </ul>
                            )}
                        </div>
                    </div>
                </div>
            </div>
        );
    };

    const call = () => (
        <div data-meet-call data-panel={!!s.panel}>
            <header data-meet-top>
                <span data-spacer />
                {/* here, not in the chat panel: visible on every screen size for as long as you're in the call */}
                {expectedAgents() > 0 && (
                    <button
                        type="button"
                        data-agent-voices
                        onclick={() => {
                            s.agentMuted = !s.agentMuted;
                            if (s.agentMuted) hush();
                        }}
                    >
                        <i class={s.agentMuted ? "vp:i-[solar--volume-cross-linear]" : "vp:i-[solar--volume-loud-linear]"} />{" "}
                        {s.agentMuted ? tx("Unmute agent voices") : tx("Mute agent voices")}
                    </button>
                )}
                {s.notesState == "on" && (
                    <button type="button" data-notes-live title={$L.l3660} onclick={stopNotes}>
                        <i data-dot /> {$L.l3661} {duration(notesElapsed())}{" "}
                        <i class="vp:i-[solar--stop-circle-bold]" />
                    </button>
                )}
                {s.notesState == "saving" && (
                    <span data-notes-live>
                        <span data-spinner /> {$L.l3662}
                    </span>
                )}
            </header>
            <div data-meet-body>
                {[<div key="stage" data-meet-stage />]}
                {s.panel && panelView()}
            </div>
            {controls()}
        </div>
    );

    return {
        oninit: async () => {
            document.title = $L.l3516;
            try {
                s.mt = await collabApi.meetingByRoom(room);
                if (s.mt.found !== false) {
                    document.title = s.mt.title;
                    s.notesOn = !!s.mt.autoNotes;
                    s.notesTo = s.mt.notesTo || "me";
                    s.language = s.mt.notesLanguage || "auto";
                }
            } catch {
                s.mt = { found: false } as Mt;
            }
            m.redraw();
            startPreview();
            tick = window.setInterval(() => ((s.now = new Date()), m.redraw()), 1000);
            watchAgents(); // does nothing if the page was already closed while the meeting loaded
        },
        onremove: () => (stopPreview(), clearInterval(tick), stopAgents(), api?.dispose()),
        view: () => {
            if (!s.name && meNow().name) s.name = String(meNow().name);
            return (
                <div data-meet>
                    {s.phase == "lobby" || s.phase == "joining" ? (
                        lobby()
                    ) : s.phase == "call" ? (
                        call()
                    ) : (
                        <div data-meet-end>
                            <h2>{s.phase == "error" ? s.error : $L.l3666}</h2>
                            {s.phase == "error" && (
                                <p>
                                    {tx(
                                        "If this is a local server with its own certificate, open it once and accept it:",
                                    )}{" "}
                                    <a href={s.mt?.joinUrl} target="_blank" rel="noopener">
                                        {s.mt?.joinUrl}
                                    </a>
                                </p>
                            )}
                            <div>
                                <button
                                    type="button"
                                    onclick={() => (
                                        (s.phase = "lobby"),
                                        startPreview(),
                                        (gone = false),
                                        (openedAt = Date.now()),
                                        watchAgents()
                                    )}
                                >
                                    {$L.l3667}
                                </button>
                                <button type="button" data-primary onclick={() => m.route.set("/collab")}>
                                    {$L.l3668}
                                </button>
                            </div>
                        </div>
                    )}
                </div>
            );
        },
    };
};
