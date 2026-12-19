import m from "mithril";
import type { Collab } from "./collab";
import { collabApi, duration } from "./collab";

interface ClipAttrs {
    id: string;
}

/**
 * A clip card in a conversation. The message holds only the clip's id; the title, transcript and video are fetched here
 * through the recording's own access check, so someone who may not see the recording gets "No access" and nothing else.
 */
export const ClipCard: m.ClosureComponent<ClipAttrs> = ({ attrs }) => {
    const s = {
        clip: null as Collab.Clip | null,
        state: "loading" as "loading" | "ok" | "denied",
        playing: false,
        t: 0,
    };
    let v: HTMLVideoElement | null = null;
    const inCut = (t: number) => s.clip?.cuts.find((c) => t >= c.start - 0.01 && t < c.end);
    const toStart = () => {
        if (!v || !s.clip) return;
        v.currentTime = s.clip.start;
        s.t = s.clip.start;
    };
    const tick = () => {
        if (!v || !s.clip) return;
        const t = v.currentTime;
        s.t = t;
        if (t >= s.clip.end - 0.05) {
            v.pause();
            toStart();
            return m.redraw();
        }
        const cut = inCut(t);
        if (cut) v.currentTime = Math.min(cut.end, s.clip.end);
        m.redraw();
    };
    const toggle = () => {
        if (!v || !s.clip) return;
        if (!v.paused) return v.pause();
        if (v.currentTime < s.clip.start - 0.3 || v.currentTime >= s.clip.end - 0.05) toStart();
        v.play().catch(() => {});
    };
    return {
        oninit: async () => {
            try {
                s.clip = await collabApi.clip(attrs.id);
                s.state = "ok";
                s.t = s.clip.start;
            } catch {
                s.state = "denied";
            }
            m.redraw();
        },
        view: () => {
            if (s.state == "loading")
                return (
                    <div data-clip-chat data-state="loading" aria-busy="true">
                        <small>Loading clip…</small>
                    </div>
                );
            if (s.state == "denied" || !s.clip)
                return (
                    <div data-clip-chat data-state="denied" role="note">
                        <i class="vp:i-[solar--lock-keyhole-minimalistic-bold]" />
                        <b>No access</b>
                        <small>You can't see the recording this clip is from.</small>
                    </div>
                );
            const c = s.clip;
            const span = Math.max(0.1, c.end - c.start);
            const pct = Math.max(0, Math.min(100, ((s.t - c.start) / span) * 100));
            return (
                <div data-clip-chat data-state="ok">
                    <div data-clip-stage>
                        <video
                            data-clip-video
                            src={collabApi.videoUrl(c.recordingId)}
                            preload="metadata"
                            playsinline
                            oncreate={({ dom }) => {
                                v = dom as HTMLVideoElement;
                                v.addEventListener("loadedmetadata", () => {
                                    // browser-recorded WebM has no duration in its header: seek to the end once so it can seek
                                    if (v!.duration === Infinity) {
                                        const back = () => {
                                            v!.removeEventListener("durationchange", back);
                                            toStart();
                                        };
                                        v!.addEventListener("durationchange", back);
                                        v!.currentTime = 1e101;
                                    } else toStart();
                                });
                            }}
                            onplay={() => ((s.playing = true), m.redraw())}
                            onpause={() => ((s.playing = false), m.redraw())}
                            ontimeupdate={tick}
                            onclick={toggle}
                        />
                    </div>
                    <div data-clip-bar>
                        <button
                            type="button"
                            data-clip-play
                            aria-label={s.playing ? "Pause clip" : "Play clip"}
                            onclick={toggle}
                        >
                            <i class={s.playing ? "vp:i-[solar--pause-bold]" : "vp:i-[solar--play-bold]"} />
                        </button>
                        <span data-clip-progress aria-hidden="true">
                            <b style={`width:${pct}%`} />
                        </span>
                        <time data-clip-range>
                            {duration(c.start)}–{duration(c.end)}
                        </time>
                    </div>
                    <p data-clip-title>
                        <b>{c.title}</b>
                        {c.sharedBy && <small> · clip by {c.sharedBy}</small>}
                    </p>
                    {c.transcript.length > 0 && (
                        <p data-clip-text>{c.transcript.map((x) => x.text).join(" ")}</p>
                    )}
                </div>
            );
        },
    };
};
