import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { voice, canVoice, start, finish, stop, speakStop } from "@modules/aichats/voice";

/**
 * Voice for PulseIQ composers outside the main chat (the in-context assistants: semantics, wiki, WorkIQ, …). It is
 * the same engine as the main composer (modules/aichats/voice.ts: recording + server transcription, with the
 * browser's speech recognition for live words or as the fallback); this file only adds who owns the running
 * dictation, so that with two composers on a page only the one that started it shows the listening bar.
 */
let owner: object | null = null;

/** this composer started the dictation / voice chat that is running */
export const ownsVoice = (key: object) => owner === key && (voice.phase != "idle" || voice.talking);
/** a host-driven voice chat (talk mode) belongs to this composer */
export const claimVoice = (key: object) => void (owner = key);

/** Click to dictate, click again to stop: the words go to onText (the composer appends them to what is typed). */
export const dictate = (key: object, onText: (text: string) => void) => {
    if (voice.phase == "listening" && owner === key) return finish();
    owner = key;
    start("dictate", (text) => {
        text.trim() && onText(text.trim());
        m.redraw();
    });
};

/** stops this composer's dictation or voice chat (closing the panel) */
export const releaseVoice = (key: object) => {
    if (owner !== key) return;
    if (voice.phase != "idle" || voice.talking) stop(true);
    speakStop();
    owner = null;
};

/** The listening bar: level meter, the words heard so far, ✓ (done) and ✕ (cancel). Same as the main composer's. */
export const VoiceBar: m.Component<{ owner: object }> = {
    view: ({ attrs: { owner: key } }) =>
        !ownsVoice(key) || voice.phase == "idle" ? null : (
            <div data-voice-bar data-phase={voice.phase} role="status" aria-live="polite">
                <span data-voice-meter aria-hidden="true">
                    {[0.55, 0.85, 1, 0.75, 0.5].map((k) => (
                        <i style={`--h:${Math.max(0.14, Math.min(1, voice.level * k * 1.6)).toFixed(2)}`} />
                    ))}
                </span>
                <span data-voice-text>
                    {voice.phase == "transcribing"
                        ? $L.l2814
                        : voice.phase == "speaking"
                          ? $L.l2815
                          : voice.interim || (voice.mode == "talk" ? $L.l2816 : $L.l2817)}
                </span>
                {voice.phase == "listening" && voice.mode == "dictate" && (
                    <button
                        type="button"
                        class="vp:btn vp:btn-circle vp:btn-primary vp:btn-xs"
                        title={$L.l2049}
                        aria-label={$L.l2049}
                        onclick={() => finish()}
                    >
                        <i class="vp:i-[solar--check-read-linear]" />
                    </button>
                )}
                <button
                    type="button"
                    class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-xs"
                    title={voice.talking ? $L.l2818 : $L.l2733}
                    aria-label={voice.talking ? $L.l2818 : $L.l2733}
                    onclick={() => (stop(), speakStop())}
                >
                    <i class={$A.icons.ui.cancelX} />
                </button>
            </div>
        ),
};

/** The microphone: dictation into the composer. aria-pressed and data-active while it listens. */
export const VoiceMicButton: m.Component<{ owner: object; onText: (text: string) => void; disabled?: boolean }> = {
    view: ({ attrs: { owner: key, onText, disabled } }) => {
        if (!canVoice()) return null;
        const listening = owner === key && voice.phase == "listening" && voice.mode == "dictate",
            transcribing = owner === key && voice.phase == "transcribing" && voice.mode == "dictate";
        return (
            <button
                type="button"
                data-voice-mic
                data-active={listening || transcribing ? "" : undefined}
                aria-pressed={listening ? "true" : "false"}
                aria-label={listening ? $L.l2820 : $L.l2821}
                title={listening ? $L.l2820 : $L.l2821}
                disabled={disabled || voice.talking || (owner !== key && voice.phase != "idle")}
                class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm"
                onmousedown={(e: Event) => e.preventDefault()}
                onclick={() => dictate(key, onText)}
            >
                <i
                    class={
                        transcribing
                            ? $A.icons.ui.spinnerRing
                            : listening
                              ? "vp:i-[solar--stop-circle-bold]"
                              : "vp:i-[solar--microphone-3-linear]"
                    }
                />
            </button>
        );
    },
};

/** Hands-free voice chat (the host reads answers aloud and listens again): shown where the host supports it. */
export const VoiceTalkButton: m.Component<{ owner: object; onTalk: () => void; disabled?: boolean }> = {
    view: ({ attrs: { owner: key, onTalk, disabled } }) => {
        if (!canVoice()) return null;
        const on = owner === key && voice.talking;
        return (
            <button
                type="button"
                data-voice-talk
                data-active={on ? "" : undefined}
                aria-pressed={on ? "true" : "false"}
                aria-label={on ? $L.l2818 : $L.l2822}
                title={on ? $L.l2818 : $L.l2822}
                disabled={disabled && !on}
                class="vp:btn vp:btn-circle vp:btn-sm"
                onclick={() => (on ? (stop(), speakStop()) : (claimVoice(key), onTalk()))}
            >
                <i class={on ? "vp:i-[solar--stop-circle-linear]" : "vp:i-[solar--soundwave-linear]"} />
            </button>
        );
    },
};
