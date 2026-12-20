import m from "mithril";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import type { Collab } from "./collab";
import { collabApi, collabLive } from "./collab";
import { recorder, recordHere } from "./CollabRecordings";

const tx = (s: string) => s;

// =====================================================================================================================
// Huddles: one click from a channel or direct message header. A device check (camera off, microphone on), then a small
// call window docked at the bottom right (the same embedded video room the meetings use) while the chat stays usable.
// The card in the thread shows who is in and a Join button; when the last person leaves it shows the duration.
// The room name arrives only from the start / join calls, which the server checks against conversation membership.
// =====================================================================================================================

type Session = {
    channelId: string;
    title: string;
    /** the huddle to join; empty when starting (or joining the one running) from the header */
    huddleId: string;
    phase: "check" | "joining" | "call" | "page";
    huddle: Collab.Huddle | null;
    room: string;
    joinUrl: string;
};

/** the latest known state of every huddle card on screen */
const cards = new Map<string, Collab.Huddle>();
const asked = new Set<string>();
let session: Session | null = null;
let listening = false;

const ui = {
    mic: true,
    cam: false, // camera is off until the person turns it on
    devices: [] as Array<MediaDeviceInfo>,
    audioIn: "",
    videoIn: "",
    error: "",
    collapsed: false,
    x: 0,
    y: 0,
    notesAsk: false,
    notesBusy: false,
    muted: false,
    camOff: true,
};
let api: any = null,
    ping: number | undefined,
    notesMine = false;

const listen = () => {
    if (listening) return;
    listening = true;
    collabLive.listen("collabHuddle", (e: { huddle: Collab.Huddle }) => {
        cards.set(e.huddle.id, e.huddle);
        if (session?.huddle?.id == e.huddle.id) {
            session.huddle = e.huddle;
            if (!e.huddle.active && session.phase != "check") closeCall();
        }
    });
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

export const inHuddle = (channelId?: string) => !!session && session.phase != "check" && (!channelId || session.channelId == channelId);

/** the Huddle button (or a card's Join): opens the device check */
export const openHuddleCheck = async (channelId: string, title: string, huddleId = "") => {
    listen();
    if (session && session.phase != "check") {
        $U.toast.open({ type: "info", message: tx("Leave your current huddle first.") } as any);
        return;
    }
    session = { channelId, title, huddleId, phase: "check", huddle: null, room: "", joinUrl: "" };
    ui.error = "";
    try {
        // asking once lets the browser show device names
        const probe = await navigator.mediaDevices.getUserMedia({ audio: true });
        probe.getTracks().forEach((t) => t.stop());
    } catch {
        ui.error = tx("The microphone isn't available. You can still join and listen.");
    }
    try {
        ui.devices = await navigator.mediaDevices.enumerateDevices();
    } catch {
        ui.devices = [];
    }
    ui.audioIn = ui.devices.find((d) => d.kind == "audioinput")?.deviceId ?? "";
    ui.videoIn = ui.devices.find((d) => d.kind == "videoinput")?.deviceId ?? "";
    ui.mic = true;
    ui.cam = false;
    m.redraw();
};

const closeCheck = () => {
    if (session?.phase == "check") session = null;
    m.redraw();
};

const closeCall = () => {
    clearInterval(ping);
    try {
        api?.dispose();
    } catch {
        /* already gone */
    }
    api = null;
    if (notesMine) void stopNotes(false);
    session = null;
    ui.collapsed = false;
    m.redraw();
};

const joinNow = async () => {
    if (!session || session.phase != "check") return;
    const sess = session;
    sess.phase = "joining";
    m.redraw();
    try {
        const out = sess.huddleId ? await collabApi.huddleJoin(sess.huddleId) : await collabApi.huddleStart(sess.channelId);
        sess.huddle = out.huddle;
        cards.set(out.huddle.id, out.huddle);
        sess.huddleId = out.huddle.id;
        sess.room = out.room;
        sess.joinUrl = out.joinUrl ?? "";
        if (!sess.joinUrl) throw new Error(tx("The video service isn't set up."));
        await loadScript(`${new URL(sess.joinUrl).origin}/external_api.js`);
    } catch (e: any) {
        $U.toast.open({ type: "error", message: e?.message || tx("The huddle couldn't open.") });
        session = null;
        return m.redraw();
    }
    sess.phase = "call";
    ui.muted = !ui.mic;
    ui.camOff = !ui.cam;
    ui.collapsed = false;
    m.redraw();
    await new Promise((r) => requestAnimationFrame(r));
    mountCall(sess);
    clearInterval(ping);
    ping = window.setInterval(async () => {
        if (!session?.huddle) return;
        try {
            const r = await collabApi.huddlePresence(session.huddle.id);
            cards.set(r.huddle.id, r.huddle);
            session.huddle = r.huddle;
            if (r.ended || r.inCall === false) closeCall();
        } catch {
            /* a short network gap: the server waits 45 seconds */
        }
        m.redraw();
    }, 15000);
};

const mountCall = (sess: Session) => {
    const host = document.querySelector("[data-huddle-stage]") as HTMLElement | null;
    if (!host) return;
    const base = new URL(sess.joinUrl);
    const label = (id: string, kind: string) => ui.devices.find((d) => d.deviceId == id && d.kind == kind)?.label;
    const API = (window as any).JitsiMeetExternalAPI;
    api = new API(base.host, {
        roomName: sess.room,
        parentNode: host,
        width: "100%",
        height: "100%",
        userInfo: { displayName: (($V.user.me as any) ?? {}).name, email: (($V.user.me as any) ?? {}).email },
        devices: { audioInput: label(ui.audioIn, "audioinput"), videoInput: label(ui.videoIn, "videoinput") },
        configOverwrite: {
            prejoinConfig: { enabled: false },
            prejoinPageEnabled: false,
            startWithAudioMuted: !ui.mic,
            startWithVideoMuted: !ui.cam,
            subject: " ",
            disableDeepLinking: true,
            hideConferenceSubject: true,
            hideConferenceTimer: true,
            enableWelcomePage: false,
            enableClosePage: false,
            toolbarButtons: [],
            notifications: [],
            hideRecordingLabel: true,
            localRecording: { disable: true },
            recordingService: { enabled: false },
            fileRecordingsEnabled: false,
            liveStreamingEnabled: false,
            disableTileEnlargement: true,
        },
        interfaceConfigOverwrite: { SHOW_JITSI_WATERMARK: false, MOBILE_APP_PROMO: false, TOOLBAR_ALWAYS_VISIBLE: false },
    });
    const iframe = api.getIFrame() as HTMLIFrameElement;
    iframe.allow = "camera; microphone; display-capture; autoplay; clipboard-write; fullscreen";
    api.addListener("videoConferenceJoined", () => api.executeCommand("setTileView", true));
    api.addListener("audioMuteStatusChanged", (e: any) => ((ui.muted = e.muted), m.redraw()));
    api.addListener("videoMuteStatusChanged", (e: any) => ((ui.camOff = e.muted), m.redraw()));
    api.addListener("readyToClose", () => void leave());
};

export const leave = async () => {
    const id = session?.huddle?.id;
    if (id)
        try {
            const r = await collabApi.huddleLeave(id);
            cards.set(r.huddle.id, r.huddle);
        } catch {
            /* the server ends it by itself when presence stops */
        }
    closeCall();
};

// ---- Take notes (the existing notes flow: this tab's call audio is recorded and written up by PulseIQ) ----

const startNotes = async () => {
    const id = session?.huddle?.id;
    if (!id) return;
    ui.notesAsk = false;
    ui.notesBusy = true;
    m.redraw();
    try {
        const r = await collabApi.huddleNotes(id, true); // everyone sees the banner and the card's mark from here
        cards.set(r.huddle.id, r.huddle);
        if (session) session.huddle = r.huddle;
        await recordHere(
            { camera: false, mic: true, title: tx("Huddle in ") + (session?.title ?? ""), meeting: { notesTo: "me", language: "auto" } },
            () => {},
        );
        if (recorder.phase == "recording") notesMine = true;
        else await stopNotes(false); // the picker was closed: nothing is recorded, so nothing is announced
    } catch (e: any) {
        $U.toast.open({ type: "error", message: e?.message || tx("Notes couldn't start.") });
    }
    ui.notesBusy = false;
    m.redraw();
};

const stopNotes = async (stopRecorder = true) => {
    const id = session?.huddle?.id;
    notesMine = false;
    if (stopRecorder && recorder.phase == "recording") await recorder.stop?.();
    if (id)
        try {
            const r = await collabApi.huddleNotes(id, false);
            cards.set(r.huddle.id, r.huddle);
            if (session) session.huddle = r.huddle;
        } catch {
            /* ended already */
        }
    m.redraw();
};

// ---- views ----

const mins = (seconds: number) => (seconds < 60 ? tx("under a minute") : `${Math.round(seconds / 60)} min`);

const names = (h: Collab.Huddle) => h.people.map((p) => p.name).join(", ");

/** the Huddle button for a channel or direct message header */
export const HuddleButton: m.Component<{ channelId: string; title: string }> = {
    view: ({ attrs }) => (
        <button
            type="button"
            data-huddle-btn
            class="vp:inline-flex vp:items-center vp:gap-1.5"
            disabled={inHuddle(attrs.channelId)}
            title={tx("Start a huddle, or join the one running")}
            onclick={() => openHuddleCheck(attrs.channelId, attrs.title)}
        >
            <i class="vp:i-[solar--headphones-round-bold-duotone]" />
            {inHuddle(attrs.channelId) ? tx("In huddle") : tx("Huddle")}
        </button>
    ),
};

/** the card in the thread */
export const HuddleCard: m.ClosureComponent<{ id: string; channelId: string; title: string }> = () => {
    return {
        oninit: ({ attrs }) => {
            listen();
            if (!cards.has(attrs.id) && !asked.has(attrs.id)) {
                asked.add(attrs.id);
                collabApi
                    .huddleGet(attrs.id)
                    .then((r) => cards.set(r.huddle.id, r.huddle))
                    .catch(() => {})
                    .finally(() => m.redraw());
            }
        },
        view: ({ attrs }) => {
            const h = cards.get(attrs.id);
            if (!h) return <div data-huddle-card data-state="loading">…</div>;
            const mine = !!session && session.phase != "check" && session.huddle?.id == h.id;
            return (
                <div
                    data-huddle-card
                    data-state={h.active ? "live" : "ended"}
                    class="vp:flex vp:flex-wrap vp:items-center vp:gap-3 vp:rounded-lg vp:border vp:border-base-300 vp:bg-base-100 vp:px-3 vp:py-2"
                >
                    <i class="vp:i-[solar--headphones-round-bold-duotone] vp:text-xl vp:text-primary" />
                    <div class="vp:min-w-0 vp:flex-1">
                        {h.active ? (
                            <>
                                <b data-huddle-title>{tx("Huddle in progress")}</b>
                                <div data-huddle-people class="vp:text-sm">
                                    {h.count == 0 ? tx("Nobody in yet") : `${tx("In now")}: ${names(h)}`}
                                    <span data-huddle-count class="vp:ml-2 vp:opacity-70">
                                        {h.count}
                                    </span>
                                    {h.notesOn && (
                                        <span data-huddle-notes class="vp:ml-2 vp:rounded vp:bg-warning/20 vp:px-1.5 vp:text-xs">
                                            {tx("Notes on")}
                                        </span>
                                    )}
                                </div>
                            </>
                        ) : (
                            <>
                                <b data-huddle-title>
                                    {tx("Huddle ended")} · {mins(h.durationSeconds)}
                                </b>
                                <div data-huddle-people class="vp:text-sm">
                                    {names(h) || h.startedByName}
                                </div>
                            </>
                        )}
                    </div>
                    {h.active && !mine && (
                        <button
                            type="button"
                            data-huddle-join
                            class="vp:rounded-lg vp:bg-primary vp:px-3 vp:py-1 vp:text-sm vp:text-primary-content"
                            onclick={() => openHuddleCheck(attrs.channelId, attrs.title, h.id)}
                        >
                            {tx("Join")}
                        </button>
                    )}
                </div>
            );
        },
    };
};

const check = () => {
    const s = session!;
    const inputs = (kind: string) => ui.devices.filter((d) => d.kind == kind);
    const busy = s.phase == "joining";
    return (
        <div
            data-huddle-check
            role="dialog"
            aria-modal="true"
            aria-label={tx("Huddle device check")}
            class="vp:fixed vp:inset-0 vp:z-[1000] vp:flex vp:items-center vp:justify-center vp:bg-black/40"
            onkeydown={(e: KeyboardEvent) => e.key == "Escape" && closeCheck()}
        >
            <div class="vp:w-[26rem] vp:max-w-[92vw] vp:rounded-xl vp:bg-base-100 vp:p-5 vp:shadow-xl">
                <h3 class="vp:mb-1 vp:text-lg vp:font-semibold">{tx("Join huddle")} · {s.title}</h3>
                <p class="vp:mb-3 vp:text-sm vp:opacity-70">
                    {tx("Check your devices. Your camera is off until you turn it on.")}
                </p>
                {ui.error && <p class="vp:mb-2 vp:text-sm vp:text-warning">{ui.error}</p>}
                <label class="vp:mb-2 vp:flex vp:items-center vp:gap-2">
                    <input
                        type="checkbox"
                        data-huddle-mic
                        checked={ui.mic}
                        onchange={(e: Event) => (ui.mic = (e.target as HTMLInputElement).checked)}
                    />
                    {tx("Microphone on")}
                </label>
                <label class="vp:mb-2 vp:flex vp:items-center vp:gap-2">
                    <input
                        type="checkbox"
                        data-huddle-cam
                        checked={ui.cam}
                        onchange={(e: Event) => (ui.cam = (e.target as HTMLInputElement).checked)}
                    />
                    {tx("Camera on")}
                </label>
                <label class="vp:mb-2 vp:block vp:text-sm">
                    {tx("Microphone")}
                    <select
                        data-huddle-audio-in
                        class="vp:mt-1 vp:w-full vp:rounded vp:border vp:border-base-300 vp:bg-base-100 vp:p-1"
                        onchange={(e: Event) => (ui.audioIn = (e.target as HTMLSelectElement).value)}
                    >
                        {inputs("audioinput").map((d) => (
                            <option value={d.deviceId} selected={d.deviceId == ui.audioIn}>
                                {d.label || tx("Microphone")}
                            </option>
                        ))}
                    </select>
                </label>
                <label class="vp:mb-4 vp:block vp:text-sm">
                    {tx("Camera")}
                    <select
                        data-huddle-video-in
                        class="vp:mt-1 vp:w-full vp:rounded vp:border vp:border-base-300 vp:bg-base-100 vp:p-1"
                        onchange={(e: Event) => (ui.videoIn = (e.target as HTMLSelectElement).value)}
                    >
                        {inputs("videoinput").map((d) => (
                            <option value={d.deviceId} selected={d.deviceId == ui.videoIn}>
                                {d.label || tx("Camera")}
                            </option>
                        ))}
                    </select>
                </label>
                <div class="vp:flex vp:justify-end vp:gap-2">
                    <button type="button" data-huddle-cancel onclick={closeCheck}>
                        {tx("Cancel")}
                    </button>
                    <button
                        type="button"
                        data-huddle-go
                        disabled={busy}
                        class="vp:rounded-lg vp:bg-primary vp:px-3 vp:py-1 vp:text-primary-content"
                        onclick={joinNow}
                    >
                        {busy ? tx("Joining…") : tx("Join huddle")}
                    </button>
                </div>
            </div>
        </div>
    );
};

const dragStart = (e: PointerEvent) => {
    if ((e.target as HTMLElement).closest("button")) return;
    const sx = e.clientX - ui.x,
        sy = e.clientY - ui.y;
    const move = (ev: PointerEvent) => ((ui.x = ev.clientX - sx), (ui.y = ev.clientY - sy), m.redraw());
    const up = () => (window.removeEventListener("pointermove", move), window.removeEventListener("pointerup", up));
    window.addEventListener("pointermove", move);
    window.addEventListener("pointerup", up);
};

const dock = () => {
    const s = session!;
    const h = s.huddle;
    const notesByOther = !!h?.notesOn && !notesMine;
    return (
        <div
            data-huddle-dock
            data-collapsed={ui.collapsed}
            role="region"
            aria-label={tx("Huddle")}
            class="vp:fixed vp:bottom-4 vp:right-4 vp:z-[900] vp:flex vp:w-[22rem] vp:max-w-[94vw] vp:flex-col vp:overflow-hidden vp:rounded-xl vp:border vp:border-base-300 vp:bg-base-100 vp:shadow-2xl"
            style={`transform:translate(${ui.x}px,${ui.y}px)`}
        >
            <header
                data-huddle-head
                class="vp:flex vp:cursor-move vp:items-center vp:gap-2 vp:bg-base-200 vp:px-3 vp:py-1.5 vp:text-sm"
                onpointerdown={dragStart}
            >
                <i class="vp:i-[solar--headphones-round-bold-duotone] vp:text-primary" />
                <b class="vp:min-w-0 vp:flex-1 vp:truncate">
                    {tx("Huddle")} · {s.title}
                    <span data-huddle-dock-count class="vp:ml-1 vp:font-normal vp:opacity-70">
                        ({h?.count ?? 1})
                    </span>
                </b>
                <button
                    type="button"
                    data-huddle-collapse
                    aria-label={ui.collapsed ? tx("Expand") : tx("Collapse")}
                    title={ui.collapsed ? tx("Expand") : tx("Collapse")}
                    onclick={() => (ui.collapsed = !ui.collapsed)}
                >
                    <i class={ui.collapsed ? "vp:i-[solar--maximize-linear]" : "vp:i-[solar--minimize-linear]"} />
                </button>
                <button
                    type="button"
                    data-huddle-full
                    aria-label={tx("Open full page")}
                    title={tx("Open full page")}
                    onclick={() => {
                        window.open(`/collab/meet?room=${encodeURIComponent(s.room)}`, "_blank");
                    }}
                >
                    <i class="vp:i-[solar--square-top-down-linear]" />
                </button>
            </header>
            {h?.notesOn && (
                <div data-huddle-notes-banner role="status" class="vp:bg-warning/20 vp:px-3 vp:py-1 vp:text-xs">
                    {tx("PulseIQ is taking notes.")} {tx("Started by")} {h.notesByName ?? tx("someone")}
                </div>
            )}
            <div data-huddle-body hidden={ui.collapsed}>
                <div data-huddle-stage class="vp:h-48 vp:w-full vp:bg-black" />
                <div class="vp:flex vp:flex-wrap vp:items-center vp:gap-2 vp:px-3 vp:py-2 vp:text-sm">
                    <button type="button" data-huddle-mute onclick={() => api?.executeCommand("toggleAudio")}>
                        {ui.muted ? tx("Unmute") : tx("Mute")}
                    </button>
                    <button type="button" data-huddle-video onclick={() => api?.executeCommand("toggleVideo")}>
                        {ui.camOff ? tx("Camera on") : tx("Camera off")}
                    </button>
                    <label class="vp:ml-auto vp:flex vp:items-center vp:gap-1">
                        <input
                            type="checkbox"
                            data-huddle-take-notes
                            checked={!!h?.notesOn}
                            disabled={ui.notesBusy || notesByOther}
                            onchange={(e: Event) => {
                                const on = (e.target as HTMLInputElement).checked;
                                if (on) {
                                    (e.target as HTMLInputElement).checked = false;
                                    ui.notesAsk = true;
                                } else void stopNotes();
                            }}
                        />
                        {tx("Take notes")}
                    </label>
                    <button
                        type="button"
                        data-huddle-leave
                        class="vp:rounded-lg vp:bg-error vp:px-3 vp:py-1 vp:text-error-content"
                        onclick={leave}
                    >
                        {tx("Leave")}
                    </button>
                </div>
            </div>
            {ui.notesAsk && (
                <div data-huddle-consent role="alertdialog" aria-label={tx("Take notes")} class="vp:border-t vp:border-base-300 vp:p-3 vp:text-sm">
                    <p class="vp:mb-2">
                        {tx(
                            "PulseIQ will record this call's audio to write notes. Everyone in the huddle will see a banner for as long as notes are on, and anyone can leave.",
                        )}
                    </p>
                    <div class="vp:flex vp:justify-end vp:gap-2">
                        <button type="button" data-huddle-consent-no onclick={() => ((ui.notesAsk = false), m.redraw())}>
                            {tx("Not now")}
                        </button>
                        <button
                            type="button"
                            data-huddle-consent-yes
                            class="vp:rounded-lg vp:bg-primary vp:px-3 vp:py-1 vp:text-primary-content"
                            onclick={startNotes}
                        >
                            {tx("Turn notes on")}
                        </button>
                    </div>
                </div>
            )}
        </div>
    );
};

/** mounted once in the chat page: the device check and the docked call window */
export const HuddleHost: m.Component = {
    oninit: listen,
    view: () => (session ? (session.phase == "check" || session.phase == "joining" ? check() : dock()) : null),
};

/** the dock stays while the check dialog is joining, so the stage exists when the call mounts */
export const huddleSession = () => session;
