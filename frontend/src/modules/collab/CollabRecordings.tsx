import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import type { Collab } from "./collab";
import { collabApi, copyText, duration, hue, initials, shortDate } from "./collab";
import { openThread } from "./CollabMeetings";
import { ActionItemChip, CreateItemsButton, recItems } from "./CollabWorkItems";

const STATUS: Record<Collab.Recording["status"], string> = {
    uploaded: $L.l3314,
    transcribing: $L.l2814,
    summarizing: $L.l3315,
    ready: $L.l3316,
    failed: $L.l3317,
};
const REACTIONS = ["👍", "❤️", "😂", "🎉", "👏", "🔥", "🤔", "👀"];
const SPEEDS = [0.75, 1, 1.25, 1.5, 1.75, 2];
const pick = (types: Array<string>) => types.find((t) => MediaRecorder.isTypeSupported(t)) ?? "";
const myId = () => Number(($V.user.me as any)?.id ?? 0);

// =====================================================================================================================
// Recorder: screen/tab + microphone + camera bubble, pause, countdown, floating controls (Picture-in-Picture window)
// =====================================================================================================================

type Phase = "idle" | "countdown" | "recording" | "paused" | "uploading";
const rec = {
    phase: "idle" as Phase,
    count: 0,
    title: "",
    activeMs: 0,
    since: 0,
    camera: null as MediaStream | null,
    stop: null as null | (() => void),
    pause: null as null | (() => void),
    discard: null as null | (() => void),
};
/** the recorder's state, for the meeting page's notes panel */
export const recorder = rec;
export const recorderElapsed = () => (rec.activeMs + (rec.phase == "recording" ? Date.now() - rec.since : 0)) / 1000;
const elapsed = () => (rec.activeMs + (rec.phase == "recording" ? Date.now() - rec.since : 0)) / 1000;

type Options = {
    camera: boolean;
    mic: boolean;
    title: string;
    /** meeting notes from the CollabIQ meeting page: record this tab (the call's audio), no countdown or bubble */
    meeting?: { id?: string; notesTo: string; language: string };
};

/** Floating controls in an always-on-top window (Chrome's Document Picture-in-Picture), so they stay visible over
 *  the tab being recorded, like Loom's bubble. Without it, the bar on the page is the control. */
let pip: Window | null = null;
const openPip = async () => {
    const dpip = (window as any).documentPictureInPicture;
    if (!dpip) return null;
    try {
        pip = (await dpip.requestWindow({ width: 260, height: rec.camera ? 330 : 120 })) as Window;
    } catch {
        return null;
    }
    const d = pip.document;
    d.body.innerHTML = `<style>
body{margin:0;font:13px system-ui,sans-serif;background:#111827;color:#f9fafb;display:flex;flex-direction:column;align-items:center;gap:10px;padding:12px}
video{width:200px;height:200px;border-radius:50%;object-fit:cover;border:3px solid #6366f1;transform:scaleX(-1)}
.bar{display:flex;align-items:center;gap:8px}.dot{width:10px;height:10px;border-radius:50%;background:#ef4444;animation:b 1s infinite}
@keyframes b{50%{opacity:.3}}button{border:0;border-radius:999px;padding:7px 12px;font:600 12px system-ui;cursor:pointer;background:#374151;color:#fff}
button.stop{background:#ef4444}#t{font-variant-numeric:tabular-nums;font-weight:600;min-width:44px}#c{font-size:64px;font-weight:700}
</style>${rec.camera ? "<video id=v autoplay muted playsinline></video>" : ""}<div id=c></div>
<div class=bar><span class=dot id=dot></span><span id=t>0:00</span><button id=p>Pause</button><button class=stop id=s>Stop</button><button id=x title="Discard">✕</button></div>`;
    if (rec.camera) (d.getElementById("v") as HTMLVideoElement).srcObject = rec.camera;
    d.getElementById("p")!.onclick = () => rec.pause?.();
    d.getElementById("s")!.onclick = () => rec.stop?.();
    d.getElementById("x")!.onclick = () => rec.discard?.();
    pip.addEventListener("pagehide", () => (pip = null));
    return pip;
};
const paintPip = () => {
    if (!pip) return;
    const d = pip.document;
    const c = d.getElementById("c"),
        t = d.getElementById("t"),
        p = d.getElementById("p"),
        dot = d.getElementById("dot");
    if (c) c.textContent = rec.phase == "countdown" ? String(rec.count) : "";
    if (t) t.textContent = duration(elapsed());
    if (p) p.textContent = rec.phase == "paused" ? "Resume" : "Pause";
    if (dot) dot.style.visibility = rec.phase == "recording" ? "visible" : "hidden";
};
setInterval(() => {
    if (rec.phase == "recording" || rec.phase == "paused" || rec.phase == "countdown") (paintPip(), m.redraw());
}, 500);

export const recordHere = async (opts: Options, onDone: (r: Collab.Recording) => void) => {
    if (rec.phase != "idle") return;
    let display: MediaStream;
    try {
        display = await navigator.mediaDevices.getDisplayMedia({
            video: { frameRate: opts.meeting ? 5 : 24 },
            audio: {
                echoCancellation: false,
                noiseSuppression: false,
                suppressLocalAudioPlayback: false,
            } as MediaTrackConstraints,
            ...(opts.meeting
                ? { preferCurrentTab: true, selfBrowserSurface: "include", surfaceSwitching: "exclude" }
                : { selfBrowserSurface: "exclude", systemAudio: "include", surfaceSwitching: "include" }),
        } as DisplayMediaStreamOptions);
    } catch {
        return; // the person closed the picker
    }
    const ctx = new AudioContext();
    const mix = ctx.createMediaStreamDestination();
    if (display.getAudioTracks().length) ctx.createMediaStreamSource(display).connect(mix);
    let mic: MediaStream | null = null;
    if (opts.mic)
        try {
            mic = await navigator.mediaDevices.getUserMedia({
                audio: { echoCancellation: true, noiseSuppression: true },
            });
            ctx.createMediaStreamSource(mic).connect(mix);
        } catch {
            $U.toast.open({ type: "warning", message: $L.l3318 } as any);
        }
    rec.camera = null;
    if (opts.camera)
        try {
            rec.camera = await navigator.mediaDevices.getUserMedia({
                video: { width: 480, height: 480, frameRate: 24, facingMode: "user" },
            });
        } catch {
            $U.toast.open({ type: "warning", message: $L.l3400 } as any);
        }
    const audioTrack = mix.stream.getAudioTracks()[0]!;
    const recorders: Array<{ r: MediaRecorder; parts: Array<Blob>; name: string; type: string }> = [];
    const add = (stream: MediaStream, types: Array<string>, bits: object, name: string, type: string) => {
        const r = new MediaRecorder(stream, { mimeType: pick(types), ...bits });
        const entry = { r, parts: [] as Array<Blob>, name, type };
        r.ondataavailable = (e) => e.data.size && entry.parts.push(e.data);
        recorders.push(entry);
    };
    add(
        new MediaStream([...display.getVideoTracks(), audioTrack]),
        ["video/webm;codecs=vp9,opus", "video/webm;codecs=vp8,opus", "video/webm"],
        { videoBitsPerSecond: opts.meeting ? 300_000 : 1_500_000 },
        "video",
        "video/webm",
    );
    add(
        new MediaStream([audioTrack]),
        ["audio/webm;codecs=opus", "audio/webm"],
        { audioBitsPerSecond: 32000 },
        "audio",
        "audio/webm",
    );
    if (rec.camera)
        add(
            rec.camera,
            ["video/webm;codecs=vp9", "video/webm;codecs=vp8", "video/webm"],
            { videoBitsPerSecond: 350_000 },
            "camera",
            "video/webm",
        );

    // a still frame for the library
    let thumb: Blob | null = null;
    const grab = document.createElement("video");
    grab.muted = true;
    grab.srcObject = new MediaStream(display.getVideoTracks());
    grab.play().catch(() => {});
    setTimeout(() => {
        if (!grab.videoWidth) return;
        const c = document.createElement("canvas");
        c.width = 640;
        c.height = Math.round((640 * grab.videoHeight) / grab.videoWidth);
        c.getContext("2d")!.drawImage(grab, 0, 0, c.width, c.height);
        c.toBlob((b) => (thumb = b), "image/jpeg", 0.8);
        grab.srcObject = null;
    }, 1200);

    const raw = display.getVideoTracks()[0]?.label?.trim() ?? "";
    // a tab's title is useful; browser ids ("screen:-3:0", "window:123", "web-contents-media-stream://…") aren't
    const label = /^(web-contents-media-stream|screen|window)[:/]/i.test(raw) ? "" : raw;
    rec.title = opts.title || label || $L.l3319;
    const startedAt = new Date();
    const cleanup = () => {
        display.getTracks().forEach((t) => t.stop());
        mic?.getTracks().forEach((t) => t.stop());
        rec.camera?.getTracks().forEach((t) => t.stop());
        ctx.close();
        pip?.close();
        pip = null;
    };
    let ended = false;
    rec.discard = () => {
        if (ended || !confirm($L.l3401)) return;
        ended = true;
        recorders.forEach((x) => x.r.state != "inactive" && x.r.stop());
        cleanup();
        rec.phase = "idle";
        m.redraw();
    };
    rec.pause = () => {
        if (rec.phase == "recording") {
            recorders.forEach((x) => x.r.pause());
            rec.activeMs += Date.now() - rec.since;
            rec.phase = "paused";
        } else if (rec.phase == "paused") {
            recorders.forEach((x) => x.r.resume());
            rec.since = Date.now();
            rec.phase = "recording";
        }
        paintPip();
        m.redraw();
    };
    rec.stop = async () => {
        if (ended) return;
        ended = true;
        if (rec.phase == "recording") rec.activeMs += Date.now() - rec.since;
        rec.phase = "uploading";
        m.redraw();
        await Promise.all(
            recorders.map((x) =>
                x.r.state == "inactive" ? null : new Promise((res) => ((x.r.onstop = res), x.r.stop())),
            ),
        );
        cleanup();
        const form = new FormData();
        form.append("title", rec.title);
        form.append("startedAt", startedAt.toISOString());
        form.append("durationSeconds", String(Math.round(rec.activeMs / 1000)));
        for (const x of recorders) form.append(x.name, new Blob(x.parts, { type: x.type }), `${x.name}.webm`);
        if (thumb) form.append("thumb", thumb, "thumb.jpg");
        if (opts.meeting) {
            if (opts.meeting.id) form.append("meetingId", opts.meeting.id);
            form.append("notesTo", opts.meeting.notesTo);
            form.append("language", opts.meeting.language || "auto");
        }
        try {
            const r = await collabApi.upload(form);
            $U.toast.open({ type: "success", message: $L.l3402 });
            onDone(r);
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e?.message ?? $L.l3321 });
        } finally {
            rec.phase = "idle";
            rec.activeMs = 0;
            m.redraw();
        }
    };
    display.getVideoTracks()[0]?.addEventListener("ended", () => rec.stop?.()); // "Stop sharing" in the browser bar

    if (opts.meeting) {
        // notes for a call: start at once, the meeting page shows the controls
        recorders.forEach((x) => x.r.start(4000));
        rec.activeMs = 0;
        rec.since = Date.now();
        rec.phase = "recording";
        m.redraw();
        return;
    }
    // 3-2-1, then record
    await openPip();
    rec.phase = "countdown";
    for (rec.count = 3; rec.count > 0; rec.count--) {
        paintPip();
        m.redraw();
        await new Promise((r) => setTimeout(r, 1000));
        if (ended) return;
    }
    recorders.forEach((x) => x.r.start(4000));
    rec.activeMs = 0;
    rec.since = Date.now();
    rec.phase = "recording";
    paintPip();
    m.redraw();
};

/** "New recording" setup: camera bubble preview, microphone, title. */
interface SetupAttrs extends VPTypeApp.DialogAttributes {
    done: (r: Collab.Recording) => void;
}
const RecordSetup: m.ClosureComponent<SetupAttrs> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "small";
    const o: Options = { camera: true, mic: true, title: "" };
    let preview: MediaStream | null = null,
        camError = "";
    const startPreview = async () => {
        try {
            preview = await navigator.mediaDevices.getUserMedia({
                video: { width: 480, height: 480, facingMode: "user" },
            });
        } catch {
            camError = $L.l3403;
            o.camera = false;
        }
        m.redraw();
    };
    const stopPreview = () => {
        preview?.getTracks().forEach((t) => t.stop());
        preview = null;
    };
    return {
        oninit: startPreview,
        onremove: stopPreview,
        view: () => (
            <article data-collab-new data-rec-setup>
                <h3>{$L.l3404}</h3>
                <div data-rec-preview data-off={!o.camera}>
                    {o.camera && preview ? (
                        <video
                            autoplay
                            muted
                            playsinline
                            oncreate={({ dom }) => ((dom as HTMLVideoElement).srcObject = preview)}
                        />
                    ) : (
                        <i class="vp:i-[solar--monitor-bold-duotone]" />
                    )}
                </div>
                <div data-rec-toggles>
                    <button
                        type="button"
                        data-on={o.camera}
                        disabled={!!camError}
                        onclick={() => {
                            o.camera = !o.camera;
                            if (o.camera && !preview) startPreview();
                            if (!o.camera) stopPreview();
                        }}
                    >
                        <i class={o.camera ? "vp:i-[solar--camera-bold]" : "vp:i-[lucide--camera-off]"} />
                        {camError || (o.camera ? $L.l3405 : $L.l3406)}
                    </button>
                    <button type="button" data-on={o.mic} onclick={() => (o.mic = !o.mic)}>
                        <i class={o.mic ? "vp:i-[solar--microphone-3-bold]" : "vp:i-[lucide--mic-off]"} />
                        {o.mic ? $L.l3407 : $L.l3408}
                    </button>
                </div>
                <label>
                    <span>{$L.l3409}</span>
                    <input
                        type="text"
                        value={o.title}
                        placeholder={$L.l3410}
                        oninput={(e: Event) => (o.title = (e.target as HTMLInputElement).value)}
                    />
                </label>
                <p data-hint>{$L.l3411}</p>
                <div data-ask-actions>
                    <button type="button" onclick={() => $U.dialog.close(attrs)}>
                        {$L.l2733}
                    </button>
                    <button
                        type="button"
                        data-primary
                        onclick={() => {
                            stopPreview();
                            $U.dialog.close(attrs);
                            recordHere(o, attrs.done);
                        }}
                    >
                        <i class="vp:i-[solar--record-circle-bold]" /> {$L.l3412}
                    </button>
                </div>
            </article>
        ),
    };
};
export const newRecording = (done: (r: Collab.Recording) => void) =>
    $U.dialog.open(RecordSetup, { done } as SetupAttrs);

/** The bar on the page while recording (when there's no floating window, it's the control). */
export const RecordingBar: m.Component = {
    view: () =>
        rec.phase == "idle" ? null : rec.phase == "countdown" ? (
            <div data-rec-countdown>
                <b>{rec.count}</b>
                <small>{$L.l3413}</small>
            </div>
        ) : rec.phase == "uploading" ? (
            <div data-rec-bar>
                <span data-spinner /> {$L.l3414}
            </div>
        ) : (
            <div data-rec-bar data-paused={rec.phase == "paused"}>
                <span data-rec-dot />
                <b>{rec.title}</b>
                <time>{duration(elapsed())}</time>
                <button type="button" onclick={() => rec.pause?.()}>
                    <i class={rec.phase == "paused" ? "vp:i-[solar--play-bold]" : "vp:i-[solar--pause-bold]"} />
                    {rec.phase == "paused" ? $L.l3415 : $L.l3416}
                </button>
                <button type="button" data-stop onclick={() => rec.stop?.()}>
                    <i class="vp:i-[solar--stop-bold]" /> {$L.l3417}
                </button>
                <button type="button" data-ghost title={$L.l3265} onclick={() => rec.discard?.()}>
                    <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                </button>
            </div>
        ),
};

// =====================================================================================================================
// Companion setup
// =====================================================================================================================

interface CompanionAttrs extends VPTypeApp.DialogAttributes {}
const CompanionDialog: m.ClosureComponent<CompanionAttrs> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "medium";
    const s = { keys: [] as Awaited<ReturnType<typeof collabApi.keys>>, fresh: "" };
    const load = async () => ((s.keys = await collabApi.keys().catch(() => [])), m.redraw());
    const api = location.origin.includes("localhost") ? "http://localhost:5276" : `${location.origin}/api`;
    return {
        oninit: load,
        view: () => (
            <article data-collab-new data-companion>
                <h3>{$L.l3324}</h3>
                <p>{$L.l3418}</p>
                <ol>
                    <li>
                        <a href="/downloads/collab-companion.zip" download>
                            <i class="vp:i-[solar--download-minimalistic-linear]" /> {$L.l3325}
                        </a>{" "}
                        {$L.l3326}
                    </li>
                    <li>
                        {$L.l3327} <code>chrome://extensions</code>, {$L.l3328}
                    </li>
                    <li>
                        {$L.l3329} <code>{api}</code>
                    </li>
                </ol>
                {s.fresh ? (
                    <div data-key>
                        <code>{s.fresh}</code>
                        <button type="button" onclick={() => copyText(s.fresh, $L.l3330)}>
                            <i class="vp:i-[solar--copy-linear]" /> {$L.l2106}
                        </button>
                        <small>{$L.l3331}</small>
                    </div>
                ) : (
                    <button
                        type="button"
                        data-primary
                        onclick={async () => ((s.fresh = (await collabApi.newKey()).key), load())}
                    >
                        <i class="vp:i-[solar--key-linear]" /> {$L.l3332}
                    </button>
                )}
                {s.keys.length > 0 && (
                    <ul data-keys>
                        {s.keys.map((k) => (
                            <li>
                                <code>{k.prefix}…</code>
                                <small>
                                    {$L.l2537} {shortDate(k.createdDate)}
                                    {k.lastUsedAt ? ` · ${$L.l3333} ${shortDate(k.lastUsedAt)}` : ` · ${$L.l3334}`}
                                </small>
                                <button
                                    type="button"
                                    data-link
                                    onclick={async () => (await collabApi.revokeKey(k.id), load())}
                                >
                                    {$L.l3335}
                                </button>
                            </li>
                        ))}
                    </ul>
                )}
                <div data-ask-actions>
                    <button type="button" onclick={() => $U.dialog.close(attrs)}>
                        {$L.l2049}
                    </button>
                </div>
            </article>
        ),
    };
};

// =====================================================================================================================
// Player: video + camera bubble, chapters and comments on the timeline, speed, keyboard
// =====================================================================================================================

type PlayerApi = {
    seek: (t: number, play?: boolean) => void;
    time: () => number;
    video: () => HTMLVideoElement | null;
};

interface PlayerAttrs {
    r: Collab.Recording;
    chapters: Array<Collab.Chapter>;
    comments: Array<Collab.Comment>;
    /** ranges the owner trimmed out: the player jumps over them (the video file itself is untouched) */
    cuts?: Array<{ start: number; end: number }>;
    onTime: (t: number) => void;
    onReady: (api: PlayerApi) => void;
    onWatched: (seconds: number) => void;
}

const Player: m.ClosureComponent<PlayerAttrs> = ({ attrs }) => {
    const s = {
        playing: false,
        t: 0,
        dur: attrs.r.durationSeconds || 0,
        speed: 1,
        bubble: true,
        hover: -1,
        speedMenu: false,
        help: false,
        watched: 0,
        reported: false,
    };
    let v: HTMLVideoElement | null = null,
        cam: HTMLVideoElement | null = null,
        box: HTMLElement | null = null,
        skipper: number | undefined,
        a = attrs;
    /** playing into a trimmed range jumps to its end (or stops at the end of the recording) */
    const skipCuts = () => {
        if (!v || !a.cuts?.length) return;
        const t = v.currentTime;
        const cut = a.cuts.find((c) => t >= c.start - 0.01 && t < c.end);
        if (!cut) return;
        if (s.dur && cut.end >= s.dur - 0.05) {
            v.pause();
            v.currentTime = Math.max(0, cut.start);
        } else v.currentTime = cut.end;
        sync();
    };
    const faster = (dir: 1 | -1) => {
        const i = Math.max(0, Math.min(SPEEDS.length - 1, SPEEDS.indexOf(s.speed) + dir));
        s.speed = SPEEDS[i]!;
        if (v) v.playbackRate = s.speed;
    };
    const sync = () => {
        if (!cam || !v) return;
        cam.playbackRate = v.playbackRate;
        if (Math.abs(cam.currentTime - v.currentTime) > 0.3) cam.currentTime = v.currentTime;
        if (v.paused) cam.pause();
        else cam.play().catch(() => {});
    };
    /** browser-recorded WebM has no duration in its header: seek to the end once so the player learns it */
    const fixDuration = (el: HTMLVideoElement, after?: () => void) =>
        el.addEventListener("loadedmetadata", () => {
            if (el.duration !== Infinity) return after?.();
            const back = () => {
                el.removeEventListener("durationchange", back);
                el.currentTime = 0;
                after?.();
            };
            el.addEventListener("durationchange", back);
            el.currentTime = 1e101;
        });
    const seek = (t: number, play = true) => {
        if (!v) return;
        v.currentTime = Math.max(0, Math.min(t, s.dur || t));
        if (play) v.play().catch(() => {});
        sync();
    };
    const toggle = () => {
        if (v) v.paused ? v.play().catch(() => {}) : v.pause();
    };
    const key = (e: KeyboardEvent) => {
        const el = e.target as HTMLElement;
        if (el.closest("input, textarea, [contenteditable]")) return;
        if (e.key == " " || e.key == "k") (e.preventDefault(), toggle());
        else if (e.key == "ArrowLeft" || e.key == "j")
            (e.preventDefault(), seek(s.t - (e.key == "j" ? 10 : 5), !v?.paused));
        else if (e.key == "ArrowRight" || e.key == "l")
            (e.preventDefault(), seek(s.t + (e.key == "l" ? 10 : 5), !v?.paused));
        else if (e.key == "f") box?.requestFullscreen?.();
        else if (e.key == ">") faster(1);
        else if (e.key == "<") faster(-1);
        else if (e.key == "?") s.help = !s.help;
        else return;
        m.redraw();
    };
    const at = (e: MouseEvent) => {
        const rect = (e.currentTarget as HTMLElement).getBoundingClientRect();
        return Math.max(0, Math.min(1, (e.clientX - rect.left) / rect.width)) * (s.dur || 0);
    };
    return {
        oncreate: () => {
            document.addEventListener("keydown", key);
            skipper = window.setInterval(skipCuts, 80);
        },
        onremove: () => {
            document.removeEventListener("keydown", key);
            clearInterval(skipper);
        },
        view: ({ attrs: next }) => {
            a = next;
            const r = a.r;
            const pct = (x: number) => `${s.dur ? Math.min(100, (x / s.dur) * 100) : 0}%`;
            const chapterAt = (t: number) => [...a.chapters].reverse().find((c) => c.start <= t);
            return (
                <div data-player oncreate={({ dom }) => (box = dom as HTMLElement)}>
                    <div data-stage onclick={toggle}>
                        <video
                            src={collabApi.videoUrl(r.id)}
                            preload="metadata"
                            playsinline
                            oncreate={({ dom }) => {
                                v = dom as HTMLVideoElement;
                                fixDuration(v, () => {
                                    if (isFinite(v!.duration)) s.dur = v!.duration;
                                    m.redraw();
                                });
                                a.onReady({ seek, time: () => s.t, video: () => v });
                            }}
                            onplay={() => ((s.playing = true), sync())}
                            onpause={() => {
                                s.playing = false;
                                sync();
                                a.onWatched(s.watched);
                            }}
                            onended={() => a.onWatched(s.dur)}
                            onseeked={sync}
                            onratechange={sync}
                            ontimeupdate={(e: Event) => {
                                const t = (e.target as HTMLVideoElement).currentTime;
                                if (s.playing) s.watched = Math.max(s.watched, t);
                                if (!s.reported && s.watched > 3) ((s.reported = true), a.onWatched(s.watched));
                                if (Math.abs(t - s.t) > 0.2) ((s.t = t), a.onTime(t));
                                if (cam && Math.abs(cam.currentTime - t) > 0.5) cam.currentTime = t;
                            }}
                        />
                        {r.hasCamera && s.bubble && (
                            <video
                                data-bubble
                                src={collabApi.cameraUrl(r.id)}
                                muted
                                playsinline
                                preload="metadata"
                                oncreate={({ dom }) => {
                                    cam = dom as HTMLVideoElement;
                                    fixDuration(cam);
                                }}
                                onremove={() => (cam = null)}
                            />
                        )}
                        {!s.playing && (
                            <span data-big-play>
                                <i class="vp:i-[solar--play-bold]" />
                            </span>
                        )}
                    </div>
                    <div data-controls>
                        <div
                            data-timeline
                            onclick={(e: MouseEvent) => seek(at(e), s.playing)}
                            onmousemove={(e: MouseEvent) => (s.hover = at(e))}
                            onmouseleave={() => (s.hover = -1)}
                        >
                            <div data-track>
                                {(a.cuts ?? []).map((c) => (
                                    <i
                                        data-cut
                                        title={`Trimmed out: ${duration(c.start)} – ${duration(c.end)}`}
                                        style={`left:${pct(c.start)};width:${pct(c.end - c.start)}`}
                                    />
                                ))}
                                {a.chapters.slice(1).map((c) => (
                                    <i data-chapter-gap style={`left:${pct(c.start)}`} />
                                ))}
                                <b data-progress style={`width:${pct(s.t)}`} />
                            </div>
                            {a.comments.map((c) => (
                                <span
                                    data-marker
                                    style={`left:${pct(c.at)}`}
                                    title={`${duration(c.at)} · ${c.author}: ${c.emoji ?? ""} ${c.body ?? ""}`}
                                    onclick={(e: Event) => (e.stopPropagation(), seek(c.at))}
                                >
                                    {c.emoji ?? <i class="vp:i-[solar--chat-square-bold]" />}
                                </span>
                            ))}
                            {s.hover >= 0 && (
                                <span data-hover-tip style={`left:${pct(s.hover)}`}>
                                    {duration(s.hover)}
                                    {a.chapters.length > 1 && chapterAt(s.hover) && (
                                        <small>{chapterAt(s.hover)!.title}</small>
                                    )}
                                </span>
                            )}
                        </div>
                        <div data-control-row>
                            <button type="button" aria-label={s.playing ? $L.l3416 : $L.l3419} onclick={toggle}>
                                <i class={s.playing ? "vp:i-[solar--pause-bold]" : "vp:i-[solar--play-bold]"} />
                            </button>
                            <button type="button" title={$L.l3420} onclick={() => seek(s.t - 10, s.playing)}>
                                <i class="vp:i-[solar--rewind-10-seconds-back-linear]" />
                            </button>
                            <button type="button" title={$L.l3421} onclick={() => seek(s.t + 10, s.playing)}>
                                <i class="vp:i-[solar--rewind-10-seconds-forward-linear]" />
                            </button>
                            <time>
                                {duration(s.t)} / {duration(s.dur)}
                            </time>
                            {a.chapters.length > 1 && <small data-chapter-now>{chapterAt(s.t)?.title}</small>}
                            <span data-spacer />
                            <div data-speed>
                                <button type="button" title={$L.l3422} onclick={() => (s.speedMenu = !s.speedMenu)}>
                                    {s.speed}×
                                </button>
                                {s.speedMenu && (
                                    <ul>
                                        {SPEEDS.map((x) => (
                                            <li>
                                                <button
                                                    type="button"
                                                    data-active={x == s.speed}
                                                    onclick={() => {
                                                        s.speed = x;
                                                        s.speedMenu = false;
                                                        if (v) v.playbackRate = x;
                                                    }}
                                                >
                                                    {x}×
                                                </button>
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </div>
                            {r.hasCamera && (
                                <button
                                    type="button"
                                    title={s.bubble ? $L.l3423 : $L.l3424}
                                    onclick={() => (s.bubble = !s.bubble)}
                                >
                                    <i class={s.bubble ? "vp:i-[solar--camera-bold]" : "vp:i-[lucide--camera-off]"} />
                                </button>
                            )}
                            <div data-help>
                                <button
                                    type="button"
                                    title="Keyboard shortcuts"
                                    aria-label="Keyboard shortcuts"
                                    aria-expanded={s.help}
                                    onclick={() => (s.help = !s.help)}
                                >
                                    <i class="vp:i-[solar--keyboard-linear]" />
                                </button>
                                {s.help && (
                                    <dl data-shortcuts role="dialog" aria-label="Keyboard shortcuts">
                                        <dt>Space / K</dt>
                                        <dd>Play or pause</dd>
                                        <dt>← / →</dt>
                                        <dd>Back or forward 5 seconds</dd>
                                        <dt>J / L</dt>
                                        <dd>Back or forward 10 seconds</dd>
                                        <dt>&lt; / &gt;</dt>
                                        <dd>Slower or faster</dd>
                                        <dt>F</dt>
                                        <dd>Full screen</dd>
                                        <dt>?</dt>
                                        <dd>Show or hide this list</dd>
                                    </dl>
                                )}
                            </div>
                            <button type="button" title={$L.l3425} onclick={() => box?.requestFullscreen?.()}>
                                <i class="vp:i-[solar--maximize-square-linear]" />
                            </button>
                        </div>
                    </div>
                </div>
            );
        },
    };
};

// =====================================================================================================================
// Viewer
// =====================================================================================================================

/** "[1:23]" in an answer → a button that jumps there */
const cited = (text: string, seek: (t: number) => void) =>
    text.split(/(\[\d{1,2}:\d{2}(?::\d{2})?\])/g).map((part) => {
        const mm = /^\[(\d{1,2}):(\d{2})(?::(\d{2}))?\]$/.exec(part);
        if (!mm) return part;
        const t = mm[3] ? +mm[1]! * 3600 + +mm[2]! * 60 + +mm[3] : +mm[1]! * 60 + +mm[2]!;
        return (
            <button type="button" data-cite onclick={() => seek(t)}>
                {part.slice(1, -1)}
            </button>
        );
    });

interface ViewerAttrs {
    id: string;
    back: () => void;
    changed: () => void;
}

const Viewer: m.ClosureComponent<ViewerAttrs> = ({ attrs }) => {
    const s = {
        d: null as Collab.RecordingDetail | null,
        // a citation in a PulseIQ answer (?t=<second>) opens the transcript, where the cited line is
        tab: (Number(new URLSearchParams(location.search).get("t")) > 0 ? "transcript" : "summary") as "summary" | "transcript" | "comments" | "ask",
        t: 0,
        q: "",
        comment: "",
        share: false,
        editing: false,
        title: "",
        asks: [] as Array<{ q: string; a?: string }>,
        asking: "",
        jumped: false,
        // trim
        trimOpen: false,
        trimMode: "middle" as "start" | "end" | "middle",
        from: "0:00",
        to: "0:10",
        trimError: "",
        // clip
        picked: new Set<number>(),
        clipOpen: false,
        channels: [] as Array<Collab.Channel>,
        channelId: "",
        audience: null as Collab.ClipAudience | null,
        note: "",
        posting: false,
        clipError: "",
    };
    let player: PlayerApi | null = null,
        poll: number | undefined;
    /** "1:23", "1:02:03" or plain seconds → seconds (NaN when it isn't a time) */
    const parseTime = (x: string) => {
        const parts = x.trim().split(":").map(Number);
        if (!parts.length || parts.length > 3 || parts.some((p) => !isFinite(p) || p < 0)) return NaN;
        return parts.reduce((acc, p) => acc * 60 + p, 0);
    };
    const now = () => player?.time() ?? s.t;
    const setMode = (mode: typeof s.trimMode) => {
        s.trimMode = mode;
        const end = s.d?.recording.durationSeconds ?? 0;
        if (mode == "start") ((s.from = "0:00"), (s.to = duration(now())));
        else if (mode == "end") ((s.from = duration(now())), (s.to = duration(end)));
        else ((s.from = duration(now())), (s.to = duration(Math.min(end, now() + 10))));
    };
    const applyTrim = async () => {
        if (!s.d) return;
        const start = parseTime(s.from),
            end = parseTime(s.to);
        s.trimError = "";
        if (!isFinite(start) || !isFinite(end) || end <= start) {
            s.trimError = "The end must come after the start (use m:ss).";
            return;
        }
        try {
            await collabApi.addTrim(attrs.id, start, end);
            await load();
        } catch (e: any) {
            s.trimError = e?.message ?? "The trim wasn't saved.";
        }
        m.redraw();
    };
    const undoTrim = async () => (await collabApi.undoTrim(attrs.id), await load());
    const restoreTrims = async () => (await collabApi.restoreTrims(attrs.id), await load());
    const pickedRange = () => {
        const lines = [...s.picked].map((i) => s.d!.transcript[i]).filter(Boolean) as Array<Collab.Segment>;
        return lines.length
            ? { start: Math.min(...lines.map((x) => x.start)), end: Math.max(...lines.map((x) => x.end)) }
            : null;
    };
    const openClip = async () => {
        s.clipOpen = true;
        s.clipError = "";
        s.audience = null;
        if (!s.channels.length) s.channels = (await collabApi.channels().catch(() => [])).filter((c) => c.kind != "meeting");
        m.redraw();
    };
    const pickChannel = async (id: string) => {
        s.channelId = id;
        s.audience = null;
        s.clipError = "";
        if (!id) return;
        try {
            const a = await collabApi.clipAudience(attrs.id, id);
            if (s.channelId == id) s.audience = a;
        } catch (e: any) {
            s.clipError = e?.message ?? "Couldn't check who can play it.";
        }
        m.redraw();
    };
    const postClip = async () => {
        const range = pickedRange();
        if (!range || !s.channelId || !s.audience) return;
        s.posting = true;
        s.clipError = "";
        try {
            await collabApi.createClip(attrs.id, { ...range, channelId: s.channelId, note: s.note });
            $U.toast.open({ type: "success", message: `Clip posted in ${s.audience.channelName}` });
            s.clipOpen = false;
            s.picked = new Set();
            s.note = "";
        } catch (e: any) {
            s.clipError = e?.message ?? "The clip wasn't posted.";
        }
        s.posting = false;
        m.redraw();
    };
    const load = async () => {
        try {
            s.d = await collabApi.recording(attrs.id);
        } catch {
            attrs.back();
        }
        void recItems.load(attrs.id);
        m.redraw();
    };
    const seek = (t: number) => player?.seek(t);
    const comment = async (emoji?: string) => {
        if (!s.d || (!emoji && !s.comment.trim())) return;
        const at = player?.time() ?? s.t;
        s.d.comments = await collabApi.comment(attrs.id, at, emoji ? undefined : s.comment.trim(), emoji);
        if (!emoji) s.comment = "";
        else $U.toast.open({ type: "success", message: `${emoji} ${$L.l1681} ${duration(at)}` });
        m.redraw();
    };
    const ask = async () => {
        const question = s.asking.trim();
        if (!question) return;
        const item: { q: string; a?: string } = { q: question };
        s.asks.push(item);
        s.asking = "";
        try {
            item.a = (await collabApi.ask(attrs.id, question)).answer;
        } catch (e: any) {
            item.a = e?.message ?? $L.l3426;
        }
        m.redraw();
    };
    const saveTitle = async () => {
        if (!s.d || !s.editing) return;
        s.editing = false;
        if (!s.title.trim() || s.title.trim() == s.d.recording.title) return;
        s.d.recording = { ...s.d.recording, ...(await collabApi.updateRecording(attrs.id, { title: s.title.trim() })) };
        attrs.changed();
    };
    const setVisibility = async (visibility: string) => {
        if (!s.d) return;
        s.d.recording = { ...s.d.recording, ...(await collabApi.updateRecording(attrs.id, { visibility })) };
        attrs.changed();
    };
    const link = () => `${location.origin}/collab/recordings?r=${attrs.id}`;

    const summaryTab = (d: Collab.RecordingDetail) => {
        const n = d.notes;
        const r = d.recording;
        if (r.status != "ready")
            return (
                <div data-rec-status data-status={r.status}>
                    {r.status == "failed" ? (
                        <>
                            <i class="vp:i-[solar--danger-circle-bold]" /> {r.error ?? $L.l3342}
                            {d.mine && (
                                <button type="button" onclick={async () => (await collabApi.retry(r.id), load())}>
                                    {$L.l3120}
                                </button>
                            )}
                        </>
                    ) : (
                        <>
                            <span data-spinner /> {STATUS[r.status]}
                        </>
                    )}
                </div>
            );
        return (
            <div data-summary>
                <section>
                    <h4>
                        <i class="vp:i-[solar--magic-stick-3-bold-duotone]" /> {$L.l2708}
                    </h4>
                    <p>{n?.summary ?? r.summary}</p>
                </section>
                {(n?.chapters?.length ?? 0) > 1 && (
                    <section>
                        <h4>{$L.l3427}</h4>
                        <ol data-chapters>
                            {n!.chapters!.map((c, i) => {
                                const next = n!.chapters![i + 1]?.start ?? Infinity;
                                return (
                                    <li data-active={s.t >= c.start && s.t < next}>
                                        <button type="button" onclick={() => seek(c.start)}>
                                            <time>{duration(c.start)}</time>
                                            <span>{c.title}</span>
                                        </button>
                                    </li>
                                );
                            })}
                        </ol>
                    </section>
                )}
                {(n?.actionItems?.length ?? 0) > 0 && (
                    <section>
                        <h4>
                            {$L.l3428} {m(CreateItemsButton)}
                        </h4>
                        <ul data-actions>
                            {n!.actionItems!.map((x) => (
                                <li>
                                    <i class="vp:i-[solar--check-square-linear]" />
                                    <span>
                                        {x.task}
                                        {x.owner && <b> · {x.owner}</b>}
                                        {x.due && <small> · {x.due}</small>}{" "}
                                        {m(ActionItemChip, { task: x.task })}
                                    </span>
                                    {x.at != null && (
                                        <button type="button" data-cite onclick={() => seek(x.at!)}>
                                            {duration(x.at)}
                                        </button>
                                    )}
                                </li>
                            ))}
                        </ul>
                    </section>
                )}
                {(n?.decisions?.length ?? 0) > 0 && (
                    <section>
                        <h4>{$L.l3429}</h4>
                        <ul data-bullets>
                            {n!.decisions!.map((x) => (
                                <li>{x}</li>
                            ))}
                        </ul>
                    </section>
                )}
                {(n?.questions?.length ?? 0) > 0 && (
                    <section>
                        <h4>{$L.l3430}</h4>
                        <ul data-bullets>
                            {n!.questions!.map((x) => (
                                <li>{x}</li>
                            ))}
                        </ul>
                    </section>
                )}
            </div>
        );
    };

    const transcriptTab = (d: Collab.RecordingDetail) => {
        const words = s.q.trim().toLowerCase();
        const rows = d.transcript
            .map((x, i) => ({ x, i }))
            .filter(({ x }) => !words || x.text.toLowerCase().includes(words));
        const active = d.transcript.findIndex((x) => s.t >= x.start && s.t < x.end);
        const range = pickedRange();
        return (
            <div data-transcript>
                {range && (
                    <div data-pick-bar>
                        <span>
                            {s.picked.size} line{s.picked.size == 1 ? "" : "s"} · {duration(range.start)}–{duration(range.end)}
                        </span>
                        <button type="button" data-primary data-share-clip onclick={openClip}>
                            <i class="vp:i-[solar--scissors-square-linear]" /> Share clip
                        </button>
                        <button type="button" data-ghost onclick={() => (s.picked = new Set())}>
                            Clear
                        </button>
                    </div>
                )}
                <label data-mail-search>
                    <i class="vp:i-[solar--magnifer-linear]" />
                    <input
                        type="search"
                        placeholder={$L.l3431}
                        value={s.q}
                        oninput={(e: Event) => (s.q = (e.target as HTMLInputElement).value)}
                    />
                </label>
                {d.transcript.length == 0 ? (
                    <p data-none>{d.recording.status == "ready" ? $L.l3344 : $L.l3345}</p>
                ) : (
                    <ol>
                        {rows.map(({ x, i }) => (
                            <li
                                data-active={i == active}
                                onupdate={({ dom }) =>
                                    i == active && !words && (dom as HTMLElement).scrollIntoView({ block: "nearest" })
                                }
                            >
                                <input
                                    type="checkbox"
                                    data-pick
                                    aria-label={`Select the line at ${duration(x.start)} for a clip`}
                                    checked={s.picked.has(i)}
                                    onchange={(e: Event) =>
                                        (e.target as HTMLInputElement).checked ? s.picked.add(i) : s.picked.delete(i)
                                    }
                                />
                                <button type="button" onclick={() => seek(x.start)}>
                                    <time>{duration(x.start)}</time>
                                    <span>{x.text}</span>
                                </button>
                            </li>
                        ))}
                    </ol>
                )}
            </div>
        );
    };

    const trimPanel = (d: Collab.RecordingDetail) => (
        <section data-trim-panel aria-label="Trim recording">
            <header>
                <b>Trim</b>
                <small>
                    The original recording is never changed. Trimmed parts are skipped when it plays and are left out of
                    the transcript, search, Ask and the summary. You can undo.
                </small>
            </header>
            <div data-trim-modes role="radiogroup" aria-label="What to trim">
                {(
                    [
                        ["start", "Cut the start"],
                        ["end", "Cut the end"],
                        ["middle", "Cut a middle part"],
                    ] as const
                ).map(([k, label]) => (
                    <label>
                        <input type="radio" name="trim-mode" checked={s.trimMode == k} onchange={() => setMode(k)} />
                        {label}
                    </label>
                ))}
            </div>
            <div data-trim-fields>
                <label>
                    From
                    <input
                        type="text"
                        data-trim-from
                        value={s.from}
                        disabled={s.trimMode == "start"}
                        oninput={(e: Event) => (s.from = (e.target as HTMLInputElement).value)}
                    />
                </label>
                <button type="button" disabled={s.trimMode == "start"} onclick={() => (s.from = duration(now()))}>
                    Use playhead
                </button>
                <label>
                    To
                    <input
                        type="text"
                        data-trim-to
                        value={s.to}
                        disabled={s.trimMode == "end"}
                        oninput={(e: Event) => (s.to = (e.target as HTMLInputElement).value)}
                    />
                </label>
                <button type="button" disabled={s.trimMode == "end"} onclick={() => (s.to = duration(now()))}>
                    Use playhead
                </button>
                <button type="button" data-primary data-apply-trim onclick={applyTrim}>
                    Trim out
                </button>
            </div>
            {s.trimError && <p data-error role="alert">{s.trimError}</p>}
            <div data-trim-list>
                {(d.trims?.trims.length ?? 0) == 0 ? (
                    <small>Nothing is trimmed.</small>
                ) : (
                    <ul>
                        {d.trims!.trims.map((t) => (
                            <li>
                                Skipping {duration(t.start)} – {duration(t.end)}
                            </li>
                        ))}
                    </ul>
                )}
                <button type="button" data-undo-trim disabled={(d.trims?.trims.length ?? 0) == 0} onclick={undoTrim}>
                    Undo last trim
                </button>
                <button type="button" data-restore-trim disabled={(d.trims?.trims.length ?? 0) == 0} onclick={restoreTrims}>
                    Restore original
                </button>
            </div>
        </section>
    );

    const clipDialog = (d: Collab.RecordingDetail) => {
        const range = pickedRange();
        const a = s.audience;
        const names = (xs: Array<{ name: string }>) => (xs.length > 6 ? `${xs.slice(0, 6).map((x) => x.name).join(", ")} and ${xs.length - 6} more` : xs.map((x) => x.name).join(", "));
        return (
            <div data-clip-dialog role="dialog" aria-modal="true" aria-label="Share clip">
                <div data-clip-card>
                    <h3>Share clip</h3>
                    <p>
                        {duration(range?.start ?? 0)}–{duration(range?.end ?? 0)} of “{d.recording.title}”
                    </p>
                    <label>
                        Channel
                        <select
                            data-clip-channel
                            value={s.channelId}
                            onchange={(e: Event) => pickChannel((e.target as HTMLSelectElement).value)}
                        >
                            <option value="">Choose a channel…</option>
                            {s.channels.map((c) => (
                                <option value={c.id} selected={c.id == s.channelId}>
                                    {c.kind == "dm" ? c.name : `# ${c.name}`}
                                </option>
                            ))}
                        </select>
                    </label>
                    <label>
                        Message (optional)
                        <input type="text" value={s.note} oninput={(e: Event) => (s.note = (e.target as HTMLInputElement).value)} />
                    </label>
                    {a && (
                        <div data-clip-audience aria-live="polite">
                            <p>
                                <b>Who can play it.</b> A clip never gives anyone access to the recording. The recording is{" "}
                                {a.visibility == "company" ? "shared with the whole company" : "private (you and the people of its meeting)"}, so:
                            </p>
                            <p data-can>
                                <i class="vp:i-[solar--check-circle-bold]" />{" "}
                                {a.canPlay.length ? `Can play it: ${names(a.canPlay)}.` : "No one else in this conversation can play it yet."}
                            </p>
                            {a.cannotPlay.length > 0 && (
                                <p data-cannot>
                                    <i class="vp:i-[solar--lock-keyhole-minimalistic-bold]" /> Cannot play it (they will see “No access”): {names(a.cannotPlay)}.
                                </p>
                            )}
                            {a.isPublic && <p><small>This channel is open to everyone in the company; only its current members are listed.</small></p>}
                        </div>
                    )}
                    {s.clipError && <p data-error role="alert">{s.clipError}</p>}
                    <div data-clip-actions>
                        <button type="button" onclick={() => (s.clipOpen = false)}>
                            Cancel
                        </button>
                        <button type="button" data-primary data-post-clip disabled={!a || s.posting || !range} onclick={postClip}>
                            Post clip
                        </button>
                    </div>
                </div>
            </div>
        );
    };

    const commentsTab = (d: Collab.RecordingDetail) => (
        <div data-comments>
            <div data-comment-box>
                <textarea
                    rows={2}
                    placeholder={`${$L.l3432} ${duration(s.t)}…`}
                    value={s.comment}
                    oninput={(e: Event) => (s.comment = (e.target as HTMLTextAreaElement).value)}
                    onkeydown={(e: KeyboardEvent) => void (e.key == "Enter" && !e.shiftKey && (e.preventDefault(), comment()))}
                />
                <button type="button" data-primary disabled={!s.comment.trim()} onclick={() => comment()}>
                    {$L.l2180}
                </button>
            </div>
            {d.comments.length == 0 ? (
                <p data-none>{$L.l3433}</p>
            ) : (
                <ul>
                    {d.comments.map((c) => (
                        <li>
                            <span data-avatar data-small style={`--h:${hue(c.author)}`}>
                                {initials(c.author)}
                            </span>
                            <div>
                                <div>
                                    <b>{c.author}</b>
                                    <button type="button" data-cite onclick={() => seek(c.at)}>
                                        {duration(c.at)}
                                    </button>
                                </div>
                                <p>
                                    {c.emoji && <span data-emoji>{c.emoji}</span>} {c.body}
                                </p>
                            </div>
                            {(d.mine || c.userId == myId()) && (
                                <button
                                    type="button"
                                    data-ghost
                                    title={$L.l2810}
                                    onclick={async () => {
                                        d.comments = await collabApi.deleteComment(attrs.id, c.id);
                                        m.redraw();
                                    }}
                                >
                                    <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                                </button>
                            )}
                        </li>
                    ))}
                </ul>
            )}
        </div>
    );

    const askTab = (d: Collab.RecordingDetail) => (
        <div data-ask>
            {s.asks.length == 0 && (
                <div data-ask-intro>
                    <i class="vp:i-[solar--chat-round-dots-bold-duotone]" />
                    <p>{$L.l3434}</p>
                    <div>
                        {[$L.l3435, $L.l3436, $L.l3437].map((x) => (
                            <button
                                type="button"
                                disabled={!d.transcript.length}
                                onclick={() => ((s.asking = x), ask())}
                            >
                                {x}
                            </button>
                        ))}
                    </div>
                </div>
            )}
            <ul>
                {s.asks.map((x) => (
                    <li>
                        <p data-q>{x.q}</p>
                        <p data-a>{x.a ? cited(x.a, seek) : <span data-spinner />}</p>
                    </li>
                ))}
            </ul>
            <div data-comment-box>
                <textarea
                    rows={1}
                    placeholder={d.transcript.length ? $L.l3438 : $L.l3439}
                    disabled={!d.transcript.length}
                    value={s.asking}
                    oninput={(e: Event) => (s.asking = (e.target as HTMLTextAreaElement).value)}
                    onkeydown={(e: KeyboardEvent) => void (e.key == "Enter" && !e.shiftKey && (e.preventDefault(), ask()))}
                />
                <button type="button" data-primary disabled={!s.asking.trim()} onclick={ask}>
                    <i class="vp:i-[solar--plain-2-bold]" />
                </button>
            </div>
        </div>
    );

    return {
        oninit: () => {
            load();
            poll = window.setInterval(
                () => s.d && (!["ready", "failed"].includes(s.d.recording.status) || s.d.summaryPending) && load(),
                4000,
            );
        },
        onremove: () => clearInterval(poll),
        view: () => {
            const d = s.d;
            if (!d)
                return (
                    <section data-rec-viewer>
                        <p data-collab-empty>{$L.l2811}</p>
                    </section>
                );
            const r = d.recording;
            const tabs: Array<[typeof s.tab, string, number?]> = [
                ["summary", $L.l2708],
                ["transcript", $L.l3343],
                ["comments", $L.l2153, d.comments.length],
                ["ask", $L.l3440],
            ];
            return (
                <section data-rec-viewer>
                    <header data-viewer-head>
                        <button type="button" data-ghost onclick={attrs.back} title={$L.l3441}>
                            <i class="vp:i-[solar--alt-arrow-left-linear]" />
                        </button>
                        <div data-viewer-title>
                            {s.editing ? (
                                <input
                                    type="text"
                                    value={s.title}
                                    oncreate={({ dom }) => (
                                        (dom as HTMLInputElement).focus(),
                                        (dom as HTMLInputElement).select()
                                    )}
                                    oninput={(e: Event) => (s.title = (e.target as HTMLInputElement).value)}
                                    onkeydown={(e: KeyboardEvent) =>
                                        e.key == "Enter" ? saveTitle() : e.key == "Escape" && (s.editing = false)
                                    }
                                    onblur={saveTitle}
                                />
                            ) : (
                                <h2
                                    title={d.mine ? $L.l3442 : ""}
                                    data-editable={d.mine}
                                    onclick={() => {
                                        if (!d.mine) return;
                                        s.editing = true;
                                        s.title = r.title;
                                    }}
                                >
                                    {r.title}
                                </h2>
                            )}
                            <p>
                                <span data-avatar data-small style={`--h:${hue(d.owner ?? "")}`}>
                                    {initials(d.owner)}
                                </span>
                                <span>{d.owner}</span>·
                                <span>
                                    {new Date(r.startedAt).toLocaleString([], {
                                        dateStyle: "medium",
                                        timeStyle: "short",
                                    })}
                                </span>
                                ·<span>{duration(r.durationSeconds)}</span>
                                {d.mine && (
                                    <>
                                        ·
                                        <span>
                                            <i class="vp:i-[solar--eye-linear]" /> {r.viewCount ?? 0} {$L.l3443}
                                        </span>
                                    </>
                                )}
                                {d.meeting && (
                                    <>
                                        ·
                                        <button type="button" data-link onclick={() => openThread(d.meeting!.id)}>
                                            <i class="vp:i-[solar--videocamera-linear]" /> {d.meeting.title}
                                        </button>
                                    </>
                                )}
                            </p>
                        </div>
                        <div data-app-actions>
                            <div data-share-wrap>
                                <button type="button" data-primary onclick={() => (s.share = !s.share)}>
                                    <i class="vp:i-[solar--share-bold]" /> {$L.l1976}
                                </button>
                                {s.share && (
                                    <div data-share>
                                        <b>{$L.l3444}</b>
                                        <div data-share-link>
                                            <input
                                                type="text"
                                                readonly
                                                value={link()}
                                                onclick={(e: Event) => (e.target as HTMLInputElement).select()}
                                            />
                                            <button type="button" onclick={() => copyText(link(), $L.l2001)}>
                                                {$L.l2000}
                                            </button>
                                        </div>
                                        {d.mine && (
                                            <div data-visibility>
                                                {(
                                                    [
                                                        [
                                                            "private",
                                                            $L.l3445,
                                                            "vp:i-[solar--lock-keyhole-minimalistic-linear]",
                                                        ],
                                                        ["company", $L.l2834, "vp:i-[solar--buildings-2-linear]"],
                                                    ] as const
                                                ).map(([v, label, icon]) => (
                                                    <label>
                                                        <input
                                                            type="radio"
                                                            name="vis"
                                                            checked={(r.visibility ?? "private") == v}
                                                            onchange={() => setVisibility(v)}
                                                        />
                                                        <i class={icon} /> {label}
                                                    </label>
                                                ))}
                                            </div>
                                        )}
                                        {d.mine && (
                                            <div data-viewers>
                                                <b>{$L.l3446}</b>
                                                {d.viewers.length == 0 ? (
                                                    <small>{$L.l3447}</small>
                                                ) : (
                                                    <ul>
                                                        {d.viewers.map((x) => (
                                                            <li>
                                                                <span>{x.name}</span>
                                                                <small>
                                                                    {Math.round(x.watched * 100)}% · {shortDate(x.at)}
                                                                </small>
                                                            </li>
                                                        ))}
                                                    </ul>
                                                )}
                                            </div>
                                        )}
                                    </div>
                                )}
                            </div>
                            {r.notesFileId && (
                                <button
                                    type="button"
                                    onclick={() => m.route.set(`/workiq/file/${r.notesFileId}`)}
                                    title={$L.l3448}
                                >
                                    <i class="vp:i-[solar--document-text-bold]" /> {$L.l3449}
                                </button>
                            )}
                            <a
                                data-icon-btn
                                href={collabApi.videoUrl(r.id)}
                                download={`${r.title}.webm`}
                                title={$L.l2036}
                            >
                                <i class="vp:i-[solar--download-minimalistic-linear]" />
                            </a>
                            {d.mine && (
                                <button
                                    type="button"
                                    data-ghost
                                    title={$L.l2810}
                                    onclick={async () => {
                                        if (!confirm(`${$L.l2810} "${r.title}"? ${$L.l3336}`)) return;
                                        await collabApi.deleteRecording(r.id);
                                        attrs.changed();
                                        attrs.back();
                                    }}
                                >
                                    <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                                </button>
                            )}
                        </div>
                    </header>
                    <div data-viewer-body>
                        <div data-viewer-main>
                            {[
                                m(Player, {
                                    key: r.id,
                                    r,
                                    chapters: d.notes?.chapters ?? [],
                                    comments: d.comments,
                                    cuts: d.trims?.trims ?? [],
                                    onTime: (t: number) => (s.t = t),
                                    onReady: (api: PlayerApi) => {
                                        player = api;
                                        // a link from a work item: /collab/recordings?r=<id>&t=<second>
                                        const at = Number(new URLSearchParams(location.search).get("t"));
                                        // from a search hit (&play=1) the person asked for that moment: play it
                                        const play = new URLSearchParams(location.search).get("play") == "1";
                                        if (at >= 0 && !s.jumped && (at > 0 || play)) ((s.jumped = true), api.seek(at, play));
                                    },
                                    onWatched: (w: number) => !d.mine && collabApi.viewed(r.id, w),
                                }),
                            ]}
                            <div data-react-bar>
                                {REACTIONS.map((x) => (
                                    <button
                                        type="button"
                                        title={`${$L.l3450} ${duration(s.t)}`}
                                        onclick={() => comment(x)}
                                    >
                                        {x}
                                    </button>
                                ))}
                                <button
                                    type="button"
                                    data-comment-now
                                    onclick={() => {
                                        s.tab = "comments";
                                        player?.video()?.pause();
                                        requestAnimationFrame(() =>
                                            (
                                                document.querySelector(
                                                    "[data-comments] textarea",
                                                ) as HTMLTextAreaElement
                                            )?.focus(),
                                        );
                                    }}
                                >
                                    <i class="vp:i-[solar--chat-square-linear]" /> {$L.l3432} {duration(s.t)}
                                </button>
                                {d.mine && (
                                    <button
                                        type="button"
                                        data-open-trim
                                        aria-expanded={s.trimOpen}
                                        onclick={() => {
                                            s.trimOpen = !s.trimOpen;
                                            if (s.trimOpen) setMode(s.trimMode);
                                        }}
                                    >
                                        <i class="vp:i-[solar--scissors-linear]" /> Trim
                                    </button>
                                )}
                            </div>
                            {d.mine && s.trimOpen && trimPanel(d)}
                        </div>
                        <aside data-viewer-side>
                            <nav data-viewer-tabs>
                                {tabs.map(([k, label, n]) => (
                                    <button type="button" data-active={s.tab == k} onclick={() => (s.tab = k)}>
                                        {label}
                                        {n ? <b>{n}</b> : null}
                                    </button>
                                ))}
                            </nav>
                            <div data-viewer-panel>
                                {s.tab == "summary"
                                    ? summaryTab(d)
                                    : s.tab == "transcript"
                                      ? transcriptTab(d)
                                      : s.tab == "comments"
                                        ? commentsTab(d)
                                        : askTab(d)}
                            </div>
                        </aside>
                    </div>
                    {s.clipOpen && clipDialog(d)}
                </section>
            );
        },
    };
};

// =====================================================================================================================
// Library
// =====================================================================================================================

export const CollabRecordings: m.ClosureComponent = () => {
    const s = {
        list: null as Array<Collab.RecordingRow> | null,
        current: (m.route.param("r") as string) || "",
        filter: "",
        view: "all" as "all" | "mine" | "shared",
        // search across every recording's titles, transcripts, notes and comments (press Enter)
        found: null as Collab.RecordingSearch | null,
        searching: false,
        searchError: "",
    };
    let poll: number | undefined;
    const runSearch = async () => {
        const query = s.filter.trim();
        if (query.length < 2) {
            s.found = null;
            return;
        }
        s.searching = true;
        s.searchError = "";
        try {
            s.found = await collabApi.searchRecordings(query);
        } catch (e: any) {
            s.searchError = e?.message ?? "The search didn't work. Try again.";
        }
        s.searching = false;
        m.redraw();
    };
    const WHERE = { title: "Title", transcript: "Transcript", notes: "Notes", comment: "Comment" } as const;
    /** a matching line: open the recording at that second and play */
    const openAt = (id: string, at?: number | null) => {
        s.current = id;
        history.pushState(null, "", `/collab/recordings?r=${id}${at != null ? `&t=${Math.floor(at)}&play=1` : ""}`);
    };
    const results = () => {
        const f = s.found!;
        return (
            <div data-rec-results aria-live="polite">
                <p data-results-head>
                    {f.results.length == 0
                        ? `No recording you can see matches “${f.query}”.`
                        : `${f.results.length} recording${f.results.length == 1 ? "" : "s"} match “${f.query}”`}
                    <button type="button" data-link onclick={() => ((s.found = null), (s.filter = ""))}>
                        Clear search
                    </button>
                </p>
                <ul>
                    {f.results.map((r) => (
                        <li key={r.id} data-result>
                            <button type="button" data-result-title onclick={() => openAt(r.id)}>
                                <b>{r.title}</b>
                                <small>
                                    {r.owner} · {shortDate(r.startedAt)} · {duration(r.durationSeconds)}
                                </small>
                            </button>
                            <ul data-hits>
                                {r.hits.map((h) => (
                                    <li data-where={h.where}>
                                        <em>{WHERE[h.where]}</em>
                                        {h.at != null ? (
                                            <button type="button" data-hit-time onclick={() => openAt(r.id, h.at)}>
                                                {duration(h.at)}
                                            </button>
                                        ) : (
                                            <span data-hit-time-none />
                                        )}
                                        <span data-hit-text>{h.text}</span>
                                    </li>
                                ))}
                            </ul>
                        </li>
                    ))}
                </ul>
            </div>
        );
    };
    const load = async () => {
        try {
            s.list = await collabApi.recordings();
        } catch {
            s.list = [];
        }
        m.redraw();
    };
    const open = (id: string) => {
        s.current = id;
        history.pushState(null, "", `/collab/recordings?r=${id}`);
    };
    const back = () => {
        s.current = "";
        history.pushState(null, "", `/collab/recordings`);
        load();
    };
    const onPop = () => {
        s.current = new URLSearchParams(location.search).get("r") ?? "";
        m.redraw();
    };
    const record = () => newRecording((r) => (load(), open(r.id)));

    const card = (row: Collab.RecordingRow) => {
        const r = row.recording;
        return (
            <li key={r.id}>
                <button type="button" data-rec-card onclick={() => open(r.id)}>
                    <span data-thumb style={`--h:${hue(r.title)}`}>
                        {r.hasThumb ? (
                            <img src={collabApi.thumbUrl(r.id)} alt="" loading="lazy" />
                        ) : (
                            <b>{initials(r.title)}</b>
                        )}
                        <em data-duration>{duration(r.durationSeconds)}</em>
                        {r.status != "ready" && <em data-status={r.status}>{STATUS[r.status]}</em>}
                        {r.hasCamera && <i data-has-cam class="vp:i-[solar--camera-bold]" title={$L.l3451} />}
                        <span data-play>
                            <i class="vp:i-[solar--play-bold]" />
                        </span>
                    </span>
                    <span data-card-body>
                        <b>{r.title}</b>
                        <small>
                            {row.mine ? $L.l3398 : row.owner} · {shortDate(r.startedAt)}
                        </small>
                        <span data-card-stats>
                            {r.visibility == "company" && (
                                <span title={$L.l3452}>
                                    <i class="vp:i-[solar--buildings-2-linear]" />
                                </span>
                            )}
                            <span title={$L.l3453}>
                                <i class="vp:i-[solar--eye-linear]" /> {r.viewCount ?? 0}
                            </span>
                            <span title={$L.l2153}>
                                <i class="vp:i-[solar--chat-square-linear]" /> {row.comments}
                            </span>
                            {r.meetingId && (
                                <span title={$L.l3454}>
                                    <i class="vp:i-[solar--videocamera-linear]" />
                                </span>
                            )}
                        </span>
                    </span>
                </button>
            </li>
        );
    };

    return {
        oninit: () => {
            load();
            addEventListener("popstate", onPop);
            poll = window.setInterval(
                () => !s.current && s.list?.some((x) => !["ready", "failed"].includes(x.recording.status)) && load(),
                4000,
            );
        },
        onremove: () => (removeEventListener("popstate", onPop), clearInterval(poll)),
        view: () => {
            if (s.current)
                return (
                    <div data-collab-app="recordings">
                        {[m(Viewer, { key: s.current, id: s.current, back, changed: load })]}
                    </div>
                );
            const words = s.filter.toLowerCase();
            const items = (s.list ?? []).filter(
                (x) =>
                    (s.view == "all" || (s.view == "mine" ? x.mine : !x.mine)) &&
                    (!words || x.recording.title.toLowerCase().includes(words)),
            );
            return (
                <div data-collab-app="recordings">
                    <section data-rec-library>
                        <header data-library-head>
                            <div>
                                <h2>{$L.l3236}</h2>
                                <p>{$L.l3455}</p>
                            </div>
                            <div data-app-actions>
                                <button
                                    type="button"
                                    onclick={() => $U.dialog.open(CompanionDialog, {} as CompanionAttrs)}
                                >
                                    <i class="vp:i-[solar--plug-circle-linear]" /> {$L.l3338}
                                </button>
                                <button
                                    type="button"
                                    data-primary
                                    data-big
                                    onclick={record}
                                    disabled={rec.phase != "idle"}
                                >
                                    <i class="vp:i-[solar--record-circle-bold]" /> {$L.l3404}
                                </button>
                            </div>
                        </header>
                        <nav data-library-tools>
                            <div data-collab-tabs>
                                {(
                                    [
                                        ["all", $L.l2675],
                                        ["mine", $L.l1273],
                                        ["shared", $L.l1959],
                                    ] as const
                                ).map(([k, label]) => (
                                    <button type="button" data-active={s.view == k} onclick={() => (s.view = k)}>
                                        {label}
                                    </button>
                                ))}
                            </div>
                            <label data-mail-search>
                                <i class="vp:i-[solar--magnifer-linear]" />
                                <input
                                    type="search"
                                    placeholder="Search titles, transcripts, notes and comments (Enter)"
                                    value={s.filter}
                                    oninput={(e: Event) => {
                                        s.filter = (e.target as HTMLInputElement).value;
                                        if (!s.filter.trim()) s.found = null;
                                    }}
                                    onkeydown={(e: KeyboardEvent) => e.key == "Enter" && (e.preventDefault(), runSearch())}
                                    aria-label="Search every recording (press Enter)"
                                />
                            </label>
                        </nav>
                        {s.searchError && <p data-error role="alert">{s.searchError}</p>}
                        {s.searching ? (
                            <p data-collab-empty>Searching…</p>
                        ) : s.found ? (
                            results()
                        ) : s.list == null ? (
                            <p data-collab-empty>{$L.l2811}</p>
                        ) : items.length == 0 ? (
                            <div data-rec-empty>
                                <span>
                                    <i class="vp:i-[solar--videocamera-record-bold-duotone]" />
                                </span>
                                <h3>{s.filter || s.view != "all" ? $L.l3456 : $L.l3457}</h3>
                                <p>{$L.l3458}</p>
                                <button type="button" data-primary data-big onclick={record}>
                                    <i class="vp:i-[solar--record-circle-bold]" /> {$L.l3404}
                                </button>
                            </div>
                        ) : (
                            <ul data-rec-grid>{items.map(card)}</ul>
                        )}
                    </section>
                </div>
            );
        },
    };
};
