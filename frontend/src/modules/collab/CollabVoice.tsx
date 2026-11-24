import m from "mithril";
import { canVoice, finish, start, stop, voice } from "@modules/aichats/voice";

const tx = (s: string) => s;

// Dictation in CollabIQ, the same look as PulseIQ's prompt: a plain microphone button, and while it listens a voice bar
// in the field (level bars, the words heard so far, ✓ to insert, ✕ to cancel). One field listens at a time.

/** which field is listening */
let target = "";
const mine = (prefix: string) => target.startsWith(prefix) && voice.mode == "dictate" && voice.phase != "idle";

/** The microphone button for a field: click to talk, click again (or ✓) to insert what you said. */
export const mic = (id: string, onText: (text: string) => void, opts: { title?: string } = {}) => {
    if (!canVoice()) return null;
    const active = target == id && voice.mode == "dictate" && voice.phase == "listening";
    return (
        <button
            type="button"
            data-voice-mic
            data-active={active}
            title={
                active ? tx("Stop and insert what you said") : (opts.title ?? tx("Dictate (speak instead of typing)"))
            }
            onmousedown={(e: Event) => e.preventDefault()}
            onclick={(e: Event) => {
                e.stopPropagation();
                if (target == id && voice.phase == "transcribing") return;
                if (active) return finish();
                if (voice.phase != "idle") stop(true);
                target = id;
                start("dictate", (text) => {
                    target = "";
                    if (text.trim()) onText(text.trim());
                    m.redraw();
                });
            }}
        >
            <i class="vp:i-[solar--microphone-3-linear]" />
        </button>
    );
};

/** The voice bar, shown in the field while any microphone whose id starts with `prefix` is listening. */
export const voiceBar = (prefix: string) =>
    mine(prefix) ? (
        <div data-voice-bar data-phase={voice.phase}>
            <span data-voice-meter aria-hidden="true">
                {[0.55, 0.85, 1, 0.75, 0.5].map((k) => (
                    <i style={`--h:${Math.max(0.14, Math.min(1, voice.level * k * 1.6)).toFixed(2)}`} />
                ))}
            </span>
            <span data-voice-text>
                {voice.phase == "transcribing" ? tx("Writing it down…") : voice.interim || tx("Listening… speak now")}
            </span>
            {voice.phase == "listening" && (
                <button
                    type="button"
                    data-voice-ok
                    title={tx("Insert what you said")}
                    onmousedown={(e: Event) => e.preventDefault()}
                    onclick={() => finish()}
                >
                    <i class="vp:i-[solar--check-read-linear]" />
                </button>
            )}
            <button
                type="button"
                data-voice-x
                title={tx("Cancel")}
                onmousedown={(e: Event) => e.preventDefault()}
                onclick={() => ((target = ""), stop(true))}
            >
                <i class="vp:i-[solar--close-circle-linear]" />
            </button>
        </div>
    ) : null;

/** Put dictated words into a text field at the cursor (with a space when needed). */
export const insertText = (el: HTMLTextAreaElement | HTMLInputElement | null, current: string, text: string) => {
    const at = el?.selectionStart ?? current.length;
    const before = current.slice(0, at),
        after = current.slice(el?.selectionEnd ?? at);
    const glue = before && !/\s$/.test(before) ? " " : "";
    const value = before + glue + text + (after && !/^\s/.test(after) ? " " : "") + after;
    if (el) {
        el.value = value;
        const caret = (before + glue + text).length;
        el.focus();
        el.setSelectionRange(caret, caret);
        el.dispatchEvent(new Event("input", { bubbles: true }));
    }
    m.redraw();
    return value;
};
