import { canSpeak, speak } from "../aichats/voice";

/**
 * Spoken updates from AI agents in a meeting, one line at a time. The voice service is used when it is configured
 * (`POST /voice/speak`), otherwise the browser's built-in speech. With neither nothing is said: the same words are
 * already in the meeting chat.
 */
export const agentVoice = (root: () => string) => {
    const queue: Array<{ agentId: number; text: string }> = [];
    let busy = false,
        round = 0, // bumped by hush(): a cancelled sentence still calls back, and must not start the next one
        noService = false,
        player: HTMLAudioElement | null = null;

    /** the service's audio for a line, or null when it is not configured or cannot say it */
    const fromService = async (agentId: number, text: string) => {
        if (noService) return null;
        try {
            const r = await fetch(root() + "/voice/speak", {
                method: "POST",
                credentials: "include",
                headers: { "content-type": "application/json" },
                body: JSON.stringify({ agentId, text, fallback: true }),
            });
            if (r.status == 404) noService = true; // no voice service in this deployment: don't ask again
            return r.ok && r.headers.get("content-type")?.startsWith("audio/") ? await r.blob() : null;
        } catch {
            return null;
        }
    };

    const next = async (mine: number) => {
        if (mine != round) return;
        const line = queue.shift();
        if (!line) return void (busy = false);
        busy = true;
        const audio = await fromService(line.agentId, line.text);
        if (mine != round) return; // muted or left while the audio was being made
        const then = () => void next(mine);
        const inBrowser = () => (canSpeak() ? speak(line.text, then) : then());
        if (!audio) return inBrowser();
        const url = URL.createObjectURL(audio);
        const done = () => URL.revokeObjectURL(url);
        player = new Audio(url);
        player.onended = () => (done(), then());
        player.play().catch(() => {
            done();
            mine == round && inBrowser();
        });
    };

    return {
        say(agentId: number, text: string) {
            text = spokenText(text);
            if (!text) return;
            queue.push({ agentId, text });
            if (!busy) void next(round);
        },
        /** stop speaking now and forget what was waiting to be said */
        hush() {
            round++;
            queue.length = 0;
            busy = false;
            player?.pause();
            player = null;
            if (canSpeak()) window.speechSynthesis.cancel();
        },
    };
};

/**
 * Which of the agents' new messages to read out. On the first read after joining: each agent's status (its first
 * message since the meeting opened, even if posted before you did) and anything said since you opened the page.
 * After that, everything new.
 */
/** what is read aloud: no emoji (a voice reads them by name, "robot face") and no markdown marks; the chat keeps both */
export const spokenText = (text: string) =>
    text
        .replace(/[\p{Extended_Pictographic}\u200D\uFE0E\uFE0F\u20E3]|\p{Emoji_Modifier}/gu, " ")
        .replace(/\*\*|__|`+|^#+\s*/gm, "")
        .replace(/[ \t]{2,}/g, " ")
        .replace(/\s+([.,!?;:])/g, "$1")
        .trim();

export const linesToSpeak = <T extends { userId: number; createdAt: string | Date }>(
    fresh: T[],
    firstRead: boolean,
    meetingStart: number,
    openedAt: number,
) => {
    if (!firstRead) return fresh;
    const heard = new Set<number>();
    return fresh.filter((x) => {
        const at = new Date(x.createdAt).getTime();
        const status = !heard.has(x.userId) && at >= meetingStart - 3 * 60000; // agents may join 2 minutes early
        heard.add(x.userId);
        return status || at >= openedAt;
    });
};
