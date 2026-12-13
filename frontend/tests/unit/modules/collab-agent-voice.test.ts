import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { agentVoice } from "@modules/collab/agentVoice";

const settle = () => new Promise((r) => setTimeout(r, 20));

describe("agent voices in a meeting", () => {
    let spoken: Array<string>, played: number;

    beforeEach(() => {
        spoken = [];
        played = 0;
        vi.stubGlobal("SpeechSynthesisUtterance", class {
            text: string;
            constructor(text: string) {
                this.text = text;
            }
        });
        vi.stubGlobal("speechSynthesis", {
            speaking: false,
            pending: false,
            cancel: () => {},
            getVoices: () => [],
            speak: (u: any) => (spoken.push(u.text), setTimeout(() => u.onend(), 0)),
        });
        vi.stubGlobal("Audio", class {
            onended: (() => void) | null = null;
            play() {
                played++;
                setTimeout(() => this.onended?.(), 0);
                return Promise.resolve();
            }
            pause() {}
        });
        URL.createObjectURL = () => "blob:line";
        URL.revokeObjectURL = () => {};
    });
    afterEach(() => vi.unstubAllGlobals());

    it("uses the voice service when it is configured", async () => {
        const fetch = vi.fn().mockResolvedValue(new Response("wav", { headers: { "content-type": "audio/wav" } }));
        vi.stubGlobal("fetch", fetch);
        agentVoice(() => "/api").say(7, "Relay here.");
        await settle();
        expect(fetch.mock.calls[0]![0]).toBe("/api/voice/speak");
        expect(JSON.parse(fetch.mock.calls[0]![1].body)).toEqual({ agentId: 7, text: "Relay here.", fallback: true });
        expect(played).toBe(1);
        expect(spoken).toEqual([]);
    });

    it("falls back to the browser's speech when there is no voice service, and stops asking", async () => {
        const fetch = vi.fn().mockResolvedValue(new Response("", { status: 404 }));
        vi.stubGlobal("fetch", fetch);
        const voice = agentVoice(() => "/api");
        voice.say(7, "one");
        voice.say(8, "two");
        await settle();
        expect(spoken).toEqual(["one", "two"]);
        expect(fetch).toHaveBeenCalledTimes(1);
    });

    it("says nothing, without failing, when there is neither", async () => {
        vi.stubGlobal("speechSynthesis", undefined);
        vi.stubGlobal("fetch", vi.fn().mockRejectedValue(new Error("offline")));
        const voice = agentVoice(() => "/api");
        voice.say(7, "one");
        voice.say(7, "two");
        await settle();
        voice.hush();
        expect(played).toBe(0);
        expect(spoken).toEqual([]);
    });

    it("says nothing more after hush, even if audio was still being made", async () => {
        let answer!: (r: Response) => void;
        vi.stubGlobal("fetch", () => new Promise<Response>((r) => (answer = r)));
        const voice = agentVoice(() => "/api");
        voice.say(7, "one");
        voice.hush();
        answer(new Response("wav", { headers: { "content-type": "audio/wav" } }));
        await settle();
        expect(played).toBe(0);
        expect(spoken).toEqual([]);
    });
});
