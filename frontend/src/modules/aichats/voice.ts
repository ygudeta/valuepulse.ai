import m from "mithril";
import { $V } from "@core/values";
import { $U } from "@core/utilities";

/**
 * Spoken questions for PulseIQ.
 *
 * - dictate: records until the user clicks again; the words go into the input to edit before sending.
 * - talk: hands-free voice chat; stops by itself after a pause, sends the question, reads the answer aloud and
 *   listens again, until the user ends it.
 *
 * The clip is transcribed on the server (accurate, knows the company's product names). Where the browser has its
 * own speech recognition (Chrome, Edge, Safari) the words also appear live while speaking. Without a server key the
 * browser's recognition is used on its own.
 */
export type VoiceMode = "dictate" | "talk";

export const voice = {
    /** recording / transcribing / speaking */
    mode: null as VoiceMode | null,
    phase: "idle" as "idle" | "listening" | "transcribing" | "speaking",
    /** 0..1 input level, for the meter */
    level: 0,
    /** live words while speaking (browser recognition) */
    interim: "",
    error: "" as string,
    /** true while a voice chat (talk) is on, across turns */
    talking: false,
};

const Recognition: any = (window as any).SpeechRecognition || (window as any).webkitSpeechRecognition;
export const canRecord = () => !!navigator.mediaDevices?.getUserMedia && typeof (window as any).MediaRecorder != "undefined";
export const canVoice = () => canRecord() || !!Recognition;
export const canSpeak = () => typeof window.speechSynthesis != "undefined";

let stream: MediaStream | null = null,
    recorder: MediaRecorder | null = null,
    chunks: Array<Blob> = [],
    audio: AudioContext | null = null,
    raf = 0,
    recognition: any = null,
    finalWords = "",
    serverDown = false,
    onDone: ((text: string) => void) | null = null,
    cancelled = false;

const redraw = () => m.redraw();

const cleanup = () => {
    cancelAnimationFrame(raf);
    stream?.getTracks().forEach((t) => t.stop());
    stream = null;
    audio?.close().catch(() => {});
    audio = null;
    try {
        recognition?.stop();
    } catch {}
    recognition = null;
    voice.level = 0;
};

/** browser recognition: live words (and the whole transcript when the server can't transcribe) */
const startRecognition = (alone: boolean) => {
    if (!Recognition) return;
    try {
        recognition = new Recognition();
        recognition.lang = navigator.language || "en-US";
        recognition.interimResults = true;
        recognition.continuous = true;
        finalWords = "";
        recognition.onresult = (e: any) => {
            let interim = "";
            for (let i = e.resultIndex; i < e.results.length; i++) {
                const r = e.results[i];
                r.isFinal ? (finalWords += r[0].transcript + " ") : (interim += r[0].transcript);
            }
            voice.interim = (finalWords + interim).trim();
            redraw();
        };
        recognition.onerror = () => {};
        recognition.onend = () => {
            // recognition alone (no recorder): its end is the end of the question
            if (alone && voice.phase == "listening") finish();
        };
        recognition.start();
    } catch {
        recognition = null;
    }
};

/** the level meter, and the pause that ends a spoken question in talk mode */
const watch = (source: MediaStream) => {
    audio = new AudioContext();
    const analyser = audio.createAnalyser();
    analyser.fftSize = 1024;
    audio.createMediaStreamSource(source).connect(analyser);
    const data = new Uint8Array(analyser.fftSize);
    let spoke = false,
        quietSince = 0,
        last = 0;
    const started = performance.now();
    const tick = (t: number) => {
        analyser.getByteTimeDomainData(data);
        let sum = 0;
        for (let i = 0; i < data.length; i++) {
            const v = (data[i] - 128) / 128;
            sum += v * v;
        }
        const rms = Math.sqrt(sum / data.length);
        voice.level = Math.min(1, rms * 6);
        if (rms > 0.035) (spoke = true), (quietSince = 0);
        else if (spoke && !quietSince) quietSince = t;
        // talk: 1.3 s of quiet after speech ends the question; nothing said for 8 s ends the voice chat turn
        if (voice.mode == "talk") {
            if (spoke && quietSince && t - quietSince > 1300) return finish();
            if (!spoke && t - started > 8000) return stop(true);
        }
        // a question longer than two minutes is cut there
        if (t - started > 120000) return finish();
        if (t - last > 60) (last = t), redraw();
        raf = requestAnimationFrame(tick);
    };
    raf = requestAnimationFrame(tick);
};

/** Starts listening. `done` receives the transcript (empty when nothing was understood). */
export const start = async (mode: VoiceMode, done: (text: string) => void) => {
    if (voice.phase == "listening") return;
    speakStop();
    voice.mode = mode;
    voice.error = voice.interim = "";
    cancelled = false;
    onDone = done;
    mode == "talk" && (voice.talking = true);
    // no recorder (or no server key): the browser's recognition does it all
    if (!canRecord() || serverDown) {
        if (!Recognition) return fail("Voice input isn't supported in this browser.");
        voice.phase = "listening";
        startRecognition(true);
        return redraw();
    }
    try {
        stream = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true } });
    } catch {
        return fail("Microphone access was blocked. Allow it in the browser's site settings.");
    }
    const type = ["audio/webm;codecs=opus", "audio/webm", "audio/mp4", "audio/ogg"].find((t) =>
        (window as any).MediaRecorder.isTypeSupported?.(t),
    );
    recorder = new MediaRecorder(stream, type ? { mimeType: type } : undefined);
    chunks = [];
    recorder.ondataavailable = (e) => e.data.size && chunks.push(e.data);
    recorder.onstop = () => transcribe(new Blob(chunks, { type: recorder?.mimeType || type || "audio/webm" }));
    recorder.start(250);
    voice.phase = "listening";
    watch(stream);
    startRecognition(false);
    redraw();
};

const fail = (message: string) => {
    cleanup();
    voice.error = message;
    $U.toast.open({ type: "error", message });
    voice.phase = "idle";
    voice.mode = null;
    voice.talking = false;
    redraw();
};

/** Ends the question and transcribes it. */
export const finish = () => {
    if (voice.phase != "listening") return;
    cancelAnimationFrame(raf);
    if (recorder && recorder.state != "inactive") {
        voice.phase = "transcribing";
        recorder.stop();
        stream?.getTracks().forEach((t) => t.stop());
        try {
            recognition?.stop();
        } catch {}
        redraw();
    } else {
        // recognition alone
        const text = (finalWords || voice.interim).trim();
        cleanup();
        deliver(text);
    }
};

/** Stops without sending anything (and ends a voice chat). */
export const stop = (quiet = false) => {
    cancelled = true;
    speakStop();
    if (recorder && recorder.state != "inactive") recorder.stop();
    cleanup();
    voice.phase = "idle";
    voice.mode = null;
    voice.talking = false;
    voice.interim = "";
    quiet || redraw();
    redraw();
};

const deliver = (text: string) => {
    const done = onDone,
        mode = voice.mode;
    voice.phase = "idle";
    voice.interim = "";
    mode == "dictate" && (voice.mode = null);
    if (!text && mode == "talk") voice.talking = false;
    if (!text) {
        voice.error = "I didn't catch that. Try again a little closer to the microphone.";
        mode == "dictate" && $U.toast.open({ type: "warning", message: voice.error });
    }
    redraw();
    text && done?.(text);
};

const transcribe = async (blob: Blob) => {
    const live = (finalWords || voice.interim).trim();
    cleanup();
    if (cancelled) return;
    if (blob.size < 1200) return deliver(live);
    try {
        const form = new FormData();
        form.append("audio", blob, "question.webm");
        form.append("language", navigator.language || "en");
        const res = await fetch(`${$V.api.endpoints.root}/ai/transcribe`, { method: "POST", credentials: "include", body: form });
        const body = await res.json().catch(() => null);
        if (!res.ok) {
            // no key on the server: use the browser from now on (what it heard this time is used now)
            body?.fallback && Recognition && (serverDown = true);
            if (live) return deliver(live);
            if (serverDown) return fail("The voice service is unavailable, so PulseIQ switched to your browser's speech recognition. Please ask again.");
            throw new Error(body?.message || res.statusText);
        }
        deliver((body?.text || live || "").trim());
    } catch (e) {
        live ? deliver(live) : fail(String((e as Error).message || e));
    }
};

// ------------------------------------------------------------------ reading answers aloud (talk mode)

/** The part of an answer worth hearing: its summary, without markdown, tables or links. */
export const spokenText = (response: any) => {
    const chunks: Array<any> = response?.chunks ?? [];
    const md = chunks.find((c) => c?.type == "markdown" && typeof c.data == "string" && c.data.trim().length > 20) ??
        chunks.find((c) => c?.type == "html" && typeof c.data == "string");
    let text = String(md?.data ?? "");
    text = text
        .replace(/<[^>]+>/g, " ")
        .replace(/```[\s\S]*?```/g, " ")
        .replace(/\|.*\|/g, " ")
        .replace(/\[([^\]]+)\]\([^)]+\)/g, "$1")
        .replace(/[*_#>`~]/g, "")
        .replace(/\s+/g, " ")
        .trim();
    if (text.length > 700) {
        const cut = text.slice(0, 700);
        text = cut.slice(0, Math.max(cut.lastIndexOf(". "), 300) + 1);
    }
    return text;
};

/**
 * Caption for every spoken agent line: an "AI voice" label plus the words being said, so a listener (or a recording
 * of the screen) always knows the voice is synthetic and can read it. Plain DOM, text only, announced politely.
 */
export const AI_VOICE_CAPTION_ID = "ai-voice-caption";
export const showAiVoiceCaption = (text: string) => {
    hideAiVoiceCaption();
    if (typeof document == "undefined" || !text) return;
    const box = document.createElement("div");
    box.id = AI_VOICE_CAPTION_ID;
    box.setAttribute("role", "status");
    box.setAttribute("aria-live", "polite");
    const tag = document.createElement("strong");
    tag.textContent = "AI voice";
    const words = document.createElement("span");
    words.textContent = text.length > 240 ? text.slice(0, 240) + "…" : text;
    box.append(tag, words);
    document.body.appendChild(box);
};
export const hideAiVoiceCaption = () => {
    if (typeof document != "undefined") document.getElementById(AI_VOICE_CAPTION_ID)?.remove();
};

/** The same label and caption for engine audio: attach to an <audio> element (or an Audio object) playing `text`. */
export const aiVoiceAudio = (text: string) => ({
    onplay: () => showAiVoiceCaption(text),
    onpause: hideAiVoiceCaption,
    onended: hideAiVoiceCaption,
});

/** The browser-voice line spoken last. */
let utterance: SpeechSynthesisUtterance | null = null;

/** localOnly: use only voices that run on this device, so the text is not sent to a browser vendor. */
export const speak = (text: string, then?: () => void, localOnly = false) => {
    if (!canSpeak() || !text) return then?.();
    speechSynthesis.cancel();
    showAiVoiceCaption(text);
    const u = new SpeechSynthesisUtterance(text);
    u.lang = navigator.language || "en-US";
    u.rate = 1.04;
    const voices = speechSynthesis.getVoices().filter((v) => (!localOnly || v.localService) && v.lang.startsWith(u.lang.split("-")[0]));
    u.voice = voices.find((v) => /natural|neural|premium|enhanced|samantha|google/i.test(v.name)) ?? voices[0] ?? null;
    // no voice on this device: stay silent (the caption still shows the words) rather than use a network voice
    if (localOnly && !u.voice) return then?.();
    voice.phase = "speaking";
    u.onend = u.onerror = () => {
        // a line cancelled by the next one reports its end late: the caption on screen then belongs to that next line
        if (utterance === u) {
            hideAiVoiceCaption();
            if (voice.phase == "speaking") voice.phase = "idle";
        }
        redraw();
        then?.();
    };
    utterance = u;
    speechSynthesis.speak(u);
    redraw();
};

export const speakStop = () => {
    hideAiVoiceCaption();
    if (canSpeak() && (speechSynthesis.speaking || speechSynthesis.pending)) speechSynthesis.cancel();
    if (voice.phase == "speaking") voice.phase = "idle";
};
