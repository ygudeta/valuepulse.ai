import { describe, it, expect, afterEach, vi } from "vitest";
import { speak, speakStop, AI_VOICE_CAPTION_ID } from "@modules/aichats/voice";

describe("AI voice caption when one browser-voice line replaces another (A16)", () => {
    afterEach(() => {
        speakStop();
        vi.unstubAllGlobals();
    });

    it("keeps the new line's caption when the cancelled line reports its end late", () => {
        const spoken: Array<any> = [];
        vi.stubGlobal("SpeechSynthesisUtterance", class {});
        vi.stubGlobal("speechSynthesis", { speaking: false, pending: false, cancel: () => {}, getVoices: () => [], speak: (u: any) => spoken.push(u) });
        const done = vi.fn();

        speak("first line", done);
        speak("second line");
        spoken[0].onerror(); // browsers fire this after cancel(), once the next line has started

        expect(document.getElementById(AI_VOICE_CAPTION_ID)?.textContent).toContain("second line");
        expect(done).toHaveBeenCalledOnce();

        spoken[1].onend();
        expect(document.getElementById(AI_VOICE_CAPTION_ID)).toBeNull();
    });
});
