import m from "mithril";
import { $L } from "@core/locales";
import { voice, canVoice, start, finish } from "@modules/aichats/voice";

interface VoiceMic {
    /** the spoken words, once dictation ends (the caller adds them to its field) */
    onText: (text: string) => void;
    disabled?: boolean;
    className?: string;
}

/**
 * A microphone for any text field: click to dictate, click again (or pause) to stop; the words go to onText. Uses
 * the same voice engine as PulseIQ's composer (browser recognition, or recording + transcription), one at a time.
 */
export const VoiceMic: m.ClosureComponent<VoiceMic> = () => {
    /** this mic started the dictation that is running (another field's mic may own it) */
    let mine = false;
    return {
        onremove: () => mine && voice.phase == "listening" && finish(),
        view: ({ attrs: { onText, disabled, className = "" } }) => {
            if (!canVoice()) return null;
            const listening = mine && voice.phase == "listening",
                busy = mine && voice.phase == "transcribing";
            if (mine && voice.phase == "idle") mine = false;
            return (
                <button
                    type="button"
                    data-voice-mic-inline
                    data-active={listening || busy}
                    class={`vp:btn vp:btn-square vp:btn-ghost vp:btn-sm ${className}`.trim()}
                    disabled={disabled || (!mine && voice.phase != "idle")}
                    title={listening ? voice.interim || $L.l3125 : busy ? $L.l2814 : $L.l3024}
                    aria-pressed={listening ? "true" : "false"}
                    onmousedown={(e: Event) => e.preventDefault()}
                    onclick={() => {
                        if (listening) return finish();
                        mine = true;
                        start("dictate", (text) => {
                            mine = false;
                            text.trim() && onText(text.trim());
                            m.redraw();
                        });
                    }}
                >
                    <i
                        class={
                            busy
                                ? "vp:i-[svg-spinners--90-ring-with-bg]"
                                : listening
                                  ? "vp:i-[solar--stop-circle-bold]"
                                  : "vp:i-[solar--microphone-3-linear]"
                        }
                    />
                </button>
            );
        },
    };
};
