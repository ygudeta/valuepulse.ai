import { describe, it, expect, afterEach } from "vitest";
import { showAiVoiceCaption, hideAiVoiceCaption, aiVoiceAudio, AI_VOICE_CAPTION_ID } from "@modules/aichats/voice";

describe("AI voice caption (A16)", () => {
    afterEach(() => hideAiVoiceCaption());

    it("shows the AI voice label and the spoken words, announced politely", () => {
        showAiVoiceCaption("Sure, I can help with that.");
        const box = document.getElementById(AI_VOICE_CAPTION_ID)!;
        expect(box).toBeTruthy();
        expect(box.getAttribute("role")).toBe("status");
        expect(box.textContent).toContain("AI voice");
        expect(box.textContent).toContain("Sure, I can help with that.");
    });

    it("renders text only (no markup injection) and keeps a single caption", () => {
        showAiVoiceCaption("<img src=x onerror=alert(1)>");
        showAiVoiceCaption("second <b>line</b>");
        expect(document.querySelectorAll(`#${AI_VOICE_CAPTION_ID}`).length).toBe(1);
        expect(document.querySelector(`#${AI_VOICE_CAPTION_ID} img`)).toBeNull();
        expect(document.querySelector(`#${AI_VOICE_CAPTION_ID} b`)).toBeNull();
    });

    it("captions engine audio while it plays", () => {
        const on = aiVoiceAudio("status line");
        on.onplay();
        expect(document.getElementById(AI_VOICE_CAPTION_ID)!.textContent).toContain("status line");
        on.onended();
        expect(document.getElementById(AI_VOICE_CAPTION_ID)).toBeNull();
    });

    it("is removed when the line ends", () => {
        showAiVoiceCaption("hello");
        hideAiVoiceCaption();
        expect(document.getElementById(AI_VOICE_CAPTION_ID)).toBeNull();
    });
});
