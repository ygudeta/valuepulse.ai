import m from "mithril";
import { $L } from "@core/locales";
import { $V } from "@core/values";
import type { WorkIq } from "@modules/workiq/workiq";

/** Which media a file is, by its name: pictures, video and audio open in a player in WorkIQ. */
const MIME: Record<string, string> = {
    png: "image/png",
    jpg: "image/jpeg",
    jpeg: "image/jpeg",
    gif: "image/gif",
    webp: "image/webp",
    svg: "image/svg+xml",
    mp4: "video/mp4",
    m4v: "video/mp4",
    webm: "video/webm",
    mov: "video/quicktime",
    mkv: "video/x-matroska",
    mp3: "audio/mpeg",
    wav: "audio/wav",
    m4a: "audio/mp4",
    ogg: "audio/ogg",
    oga: "audio/ogg",
};

const ext = (name: string) => (/\.([a-z0-9]+)$/i.exec(name)?.[1] ?? "").toLowerCase();

export const WorkIqMedia = {
    mime: (name: string) => MIME[ext(name)] ?? "",
    kind: (name: string): "image" | "video" | "audio" | null => {
        const t = MIME[ext(name)]?.split("/")[0];
        return t == "image" || t == "video" || t == "audio" ? t : null;
    },
    /** Whether a document takes this file. The viewer still tries an MKV, but browsers do not reliably play one. */
    insertable: (name: string, kind: "video" | "audio") => ext(name) != "mkv" && WorkIqMedia.kind(name) == kind,
    /** What a file picker offers for a document: only the types that get a player. */
    accept: (kind: "video" | "audio") =>
        Object.keys(MIME)
            .filter((e) => WorkIqMedia.insertable("a." + e, kind))
            .map((e) => "." + e)
            .join(","),
    /**
     * Where an upload from a document goes: the document's folder when this person can add files there, otherwise My
     * files (someone given the document alone may edit it but not its folder).
     */
    uploadFolder: async (parentId: string | null | undefined, canAdd: (folderId: string) => Promise<boolean>) =>
        parentId && (await canAdd(parentId).catch(() => false)) ? parentId : null,
    /** The bytes of a file: the same URL (and the same access check) as a download; the server answers byte ranges. */
    url: (id: string) => `${$V.api.endpoints.root}/workiq/files/${id}/content`,
    /**
     * Why a player failed, from the media element's error code. A refused or broken request gives the same code as a
     * format the browser can't play, so the file's address is asked: only a file that does arrive has a format problem.
     * Null when the load was only stopped.
     */
    failure: async (code: number | undefined, url: string): Promise<"format" | "load" | null> => {
        if (code == 1) return null;
        if (code == 2) return "load";
        const stop = new AbortController();
        try {
            const res = await fetch(url, { credentials: "include", signal: stop.signal });
            return res.ok ? "format" : "load";
        } catch {
            return "load";
        } finally {
            // only the status is wanted, never the bytes
            stop.abort();
        }
    },
    /** Where the viewer for a file lives: the link a reader follows from a document. */
    pageUrl: (origin: string, id: string) => `${origin}/workiq/file/${id}`,
    /**
     * What goes into a document for a media file, in order. The bytes are never copied into the document: a poster
     * picture (video only, when one could be made) and a "Watch: name" link to the file in WorkIQ, so access follows
     * the file and a Word export keeps both the picture and the hyperlink.
     */
    docPlan: (kind: "video" | "audio", name: string, fileId: string, poster: string, origin: string, label: string) => [
        ...(kind == "video" && poster ? [{ command: "picture" as const, data: poster, alt: name }] : []),
        { command: "link" as const, url: WorkIqMedia.pageUrl(origin, fileId), text: label.replace("%name%", name) },
    ],
    /**
     * Writes the embed into a Word document: the link (the embed itself) first, then a video's still picture, so a picture
     * the editor leaves selected can never be overwritten by the link. Throws when the link is refused; a picture that is
     * missing or refused only reports `poster: false`.
     */
    insertInto: async (
        editor: { execute: (command: string, params?: unknown) => Promise<unknown> },
        o: {
            kind: "video" | "audio";
            name: string;
            fileId: string;
            poster: string;
            caption: string;
            origin: string;
            label: string;
        },
    ) => {
        const plan = WorkIqMedia.docPlan(o.kind, o.name, o.fileId, o.poster, o.origin, o.label);
        for (const step of plan) {
            if (step.command != "link") continue;
            const text = o.caption ? `${step.text} — ${o.caption}` : step.text;
            await editor.execute("insert.link", { url: step.url, text });
            // the link is in the document now: a refused space must not count as a failed insert
            await editor.execute("text.insert", { text: " " }).catch(() => undefined);
        }
        let poster = false;
        for (const step of plan) {
            if (step.command != "picture") continue;
            poster = await editor.execute("insert.picture", { data: step.data, alt: step.alt }).then(
                () => true,
                () => false,
            );
        }
        return { poster };
    },
    /**
     * The document editor leaves an inserted picture selected, and whatever is inserted next replaces or re-links it.
     * Collapsing the selection keeps it and moves on past it. Nothing selected, or no editor, is not an error.
     */
    collapse: (editor: { execute: (command: string, params?: unknown) => Promise<unknown> } | undefined) =>
        Promise.resolve(editor?.execute("select.collapse")).catch(() => undefined),
    /** Presentations embed the media itself with the editor's own command; a document (null) gets the WorkIQ embed. */
    nativeCommand: (app: string | null, kind: "video" | "audio") => (app == "wordcraft" ? null : `insert.${kind}`),
    /**
     * Adds an embed to the open document and waits until the saved document holds it, so a player is never promised on
     * the strength of an edit that was not saved. `insert` must throw when the editor refuses; `held` reads the saved
     * document. The save is not awaited: the editor hands its bytes over separately, and `held` is what proves it.
     * `show` puts the players on screen, and runs only once that is proven.
     */
    embed: async (o: {
        insert: () => Promise<unknown>;
        save: () => unknown;
        held: () => Promise<boolean>;
        show?: () => unknown;
        waits?: number[];
    }): Promise<"saved" | "unsaved" | "failed"> => {
        try {
            await o.insert();
        } catch {
            return "failed";
        }
        void Promise.resolve()
            .then(o.save)
            .catch(() => undefined);
        for (const wait of o.waits ?? [500, 1000, 2000, 4000, 8000]) {
            await new Promise((ok) => setTimeout(ok, wait));
            if (await o.held().catch(() => false)) {
                await o.show?.();
                return "saved";
            }
        }
        return "unsaved";
    },
    /**
     * Insert › Upload: the file is stored only when the editor is there to take it, and is discarded again if the editor
     * then refuses it, so a failed insert leaves no stray copy. Once the document holds the link ("saved" or "unsaved")
     * the file stays. "left" means the insert failed and the stored file could not be discarded.
     */
    upload: async <T,>(o: {
        ready: () => boolean;
        store: () => Promise<T>;
        insert: (file: T) => Promise<"saved" | "unsaved" | "failed">;
        discard: (file: T) => Promise<unknown>;
    }): Promise<"not-ready" | "saved" | "unsaved" | "failed" | "left"> => {
        if (!o.ready()) return "not-ready";
        const file = await o.store();
        const result = await o.insert(file);
        if (result != "failed") return result;
        return o.discard(file).then(
            () => "failed" as const,
            () => "left" as const,
        );
    },
    /**
     * A picture of the video's first moment (a PNG, base64), for the document and for Word exports. Empty if it can't be made.
     * Read from the file's own URL, so the browser fetches only the byte ranges it needs (never the whole file into memory).
     */
    posterOf: (url: string): Promise<string> =>
        new Promise((ok) => {
            const v = document.createElement("video");
            const done = (b64: string) => (v.removeAttribute("src"), v.load(), ok(b64));
            v.muted = true;
            v.preload = "metadata";
            // the API may be on another origin: without this the canvas is tainted and the frame cannot be read
            v.crossOrigin = "use-credentials";
            v.onerror = () => done("");
            setTimeout(() => done(""), 15000);
            v.onloadedmetadata = () => (v.currentTime = Math.min(0.5, (v.duration || 1) / 2));
            v.onseeked = () => {
                try {
                    const c = document.createElement("canvas");
                    c.width = Math.min(v.videoWidth || 640, 960);
                    c.height = Math.round((c.width * (v.videoHeight || 360)) / (v.videoWidth || 640));
                    c.getContext("2d")!.drawImage(v, 0, 0, c.width, c.height);
                    done(c.toDataURL("image/png").split(",")[1] ?? "");
                } catch {
                    done("");
                }
            };
            v.src = url;
        }),
};

/**
 * The notices an insert puts up. A progress notice goes when its work ends, and the next attempt takes down whatever is
 * left, so an old error never sits beside a later success.
 */
export const mediaNotices = (list: Map<string, unknown>, open: (a: VPTypeApp.ToastAttributes) => void) => {
    let shown: Array<{ toast: VPTypeApp.ToastAttributes; progress: boolean }> = [];
    const drop = (all: boolean) => {
        const gone = shown.filter((x) => all || x.progress);
        gone.forEach((x) => list.delete(x.toast.key || ""));
        shown = shown.filter((x) => !gone.includes(x));
    };
    return {
        say(toast: VPTypeApp.ToastAttributes, progress = false) {
            open(toast); // gives the toast its key
            shown.push({ toast, progress });
        },
        done: () => drop(false),
        clear: () => drop(true),
    };
};

const clock = (s: number) => {
    if (!isFinite(s) || s < 0) s = 0;
    const h = Math.floor(s / 3600),
        mi = Math.floor((s % 3600) / 60),
        se = Math.floor(s % 60);
    return (h ? `${h}:${String(mi).padStart(2, "0")}` : String(mi)) + `:${String(se).padStart(2, "0")}`;
};

const SPEEDS = [0.5, 0.75, 1, 1.25, 1.5, 2];

export type DocMedia = {
    id: string;
    kind: "video" | "audio";
    access: boolean;
    name?: string | null;
    caption?: string | null;
};

/**
 * The players for the videos and audio a document links to, shown with the document. The document holds only a link to
 * the WorkIQ file, so what plays is decided per person by the file's own access check: without access there is a
 * placeholder and the bytes are never requested.
 */
export const DocMediaStrip: m.Component<{ items: DocMedia[] }> = {
    view: ({ attrs }) =>
        attrs.items.length == 0 ? null : (
            <section data-doc-media aria-label={$L.l12823}>
                {attrs.items.map((x) =>
                    x.access ? (
                        <figure data-doc-media-item data-kind={x.kind} key={x.id}>
                            {x.kind == "video" ? (
                                <video
                                    controls
                                    preload="metadata"
                                    playsinline
                                    src={WorkIqMedia.url(x.id)}
                                    aria-label={x.name ?? ""}
                                />
                            ) : (
                                <audio
                                    controls
                                    preload="metadata"
                                    src={WorkIqMedia.url(x.id)}
                                    aria-label={x.name ?? ""}
                                />
                            )}
                            <figcaption>
                                {x.caption && <span data-doc-media-caption>{x.caption} · </span>}
                                <a href={WorkIqMedia.pageUrl(location.origin, x.id)} target="_blank" rel="noopener">
                                    {x.name}
                                </a>
                            </figcaption>
                        </figure>
                    ) : (
                        <figure data-doc-media-item data-no-access role="note" key={x.id}>
                            <i class="vp:i-[solar--lock-keyhole-linear] vp:text-2xl" />
                            <b>{$L.l12821}</b>
                            <p>{$L.l12822}</p>
                        </figure>
                    ),
                )}
            </section>
        ),
};

/** A thumbnail for a video in the file list: its first frame, or the generic icon when it can't be read. */
export const VideoPoster: m.ClosureComponent<{ file: WorkIq.File; icon: string }> = () => {
    // by file id: a list row's component is reused for another file when the list is re-sorted
    let failed = "";
    const fail = (id: string) => ((failed = id), m.redraw());
    return {
        view: ({ attrs }) =>
            failed == attrs.file.id ? (
                <i class={attrs.icon} />
            ) : (
                <video
                    data-workiq-poster
                    preload="metadata"
                    muted
                    playsinline
                    tabindex={-1}
                    aria-hidden="true"
                    src={`${WorkIqMedia.url(attrs.file.id)}?thumb=true#t=0.5`}
                    onerror={() => fail(attrs.file.id)}
                    // a file with no picture to show (audio only, or a video track the browser can't decode) loads
                    // without an error
                    onloadedmetadata={(e: Event) => !(e.target as HTMLVideoElement).videoWidth && fail(attrs.file.id)}
                    onclick={(e: Event) => e.preventDefault()}
                />
            ),
    };
};

/** The viewer for a picture, video or audio file: standard controls, keyboard shortcuts, a clear message when it can't play. */
export const WorkIqMediaViewer: m.ClosureComponent<{ file: WorkIq.File }> = () => {
    let el: HTMLMediaElement | null = null;
    let box: HTMLElement | null = null;
    let shown = "";
    let time = 0,
        length = 0,
        playing = false,
        volume = 1,
        rate = 1,
        muted = false,
        failed: "format" | "load" | null = null,
        resume = 0,
        full = false,
        help = false;
    const sync = () => {
        if (!el) return;
        time = el.currentTime;
        length = el.duration;
        playing = !el.paused;
        volume = el.volume;
        muted = el.muted;
        rate = el.playbackRate;
        m.redraw();
    };
    const onFull = () => ((full = !!document.fullscreenElement), m.redraw());
    // a refused play() (interrupted, or not allowed yet) says nothing about the file: real failures reach onerror
    const toggle = () => (el?.paused ? void el.play().catch(() => undefined) : el?.pause());
    const onError = async (media: HTMLMediaElement, url: string) => {
        const id = shown,
            at = media.currentTime;
        const why = await WorkIqMedia.failure(media.error?.code, url);
        if (!why || id != shown) return;
        ((failed = why), (resume = at));
        m.redraw();
    };
    const retry = () => ((failed = null), (playing = false));
    const seekBy = (d: number) => el && (el.currentTime = Math.max(0, Math.min(el.duration || 0, el.currentTime + d)));
    const setRate = (r: number) => el && ((el.playbackRate = r), (rate = r));
    const fullscreen = () => {
        if (document.fullscreenElement) void document.exitFullscreen();
        else void box?.requestFullscreen?.();
    };
    const key = (e: KeyboardEvent) => {
        // Ctrl, Cmd and Alt combinations belong to the browser (find, back, address bar)
        if (e.ctrlKey || e.metaKey || e.altKey) return;
        const t = e.target as HTMLElement;
        const own = ["INPUT", "SELECT", "BUTTON", "A"].includes(t.tagName);
        // controls keep their own keys (a slider's arrows, a button's Space and Enter)
        if (own && (e.key == " " || e.key == "Enter" || e.key.startsWith("Arrow"))) return;
        const k = e.key;
        if (k == " " || k == "k") toggle();
        else if (k == "ArrowRight") seekBy(5);
        else if (k == "ArrowLeft") seekBy(-5);
        else if (k == "ArrowUp") el && (el.volume = Math.min(1, el.volume + 0.1));
        else if (k == "ArrowDown") el && (el.volume = Math.max(0, el.volume - 0.1));
        else if (k == "f" || k == "F") fullscreen();
        else if (k == "m" || k == "M") el && (el.muted = !el.muted);
        else if (k == ">") setRate(SPEEDS[Math.min(SPEEDS.length - 1, SPEEDS.indexOf(rate) + 1)] ?? 1);
        else if (k == "<") setRate(SPEEDS[Math.max(0, SPEEDS.indexOf(rate) - 1)] ?? 1);
        else if (k == "?") help = !help;
        else return;
        e.preventDefault();
        sync();
    };
    const btn = (label: string, icon: string, run: () => void, extra: Record<string, unknown> = {}) => (
        <button type="button" title={label} aria-label={label} onclick={run} {...extra}>
            <i class={icon} />
        </button>
    );
    return {
        view: ({ attrs }) => {
            const f = attrs.file;
            // another file in the same viewer: nothing (a failure, the time, the speed) carries over from the last one
            if (shown != f.id) {
                if (shown)
                    ((failed = null),
                        (resume = 0),
                        (time = 0),
                        (length = 0),
                        (playing = false),
                        (rate = 1),
                        (help = false));
                shown = f.id;
            }
            const kind = WorkIqMedia.kind(f.name)!;
            const src = WorkIqMedia.url(f.id);
            const mime = WorkIqMedia.mime(f.name);
            const download = (
                <a data-media-download class="vp:btn" href={src} download={f.name} aria-label={$L.l12806}>
                    <i class="vp:i-[solar--download-minimalistic-linear]" /> {$L.l12806}
                </a>
            );
            if (kind == "image")
                return (
                    <div data-media-viewer data-kind="image">
                        {failed ? (
                            <p role="alert">{$L.l12812}</p>
                        ) : (
                            // an <img> never runs scripts, so an SVG with a script in it is only a picture
                            <img src={src} alt={f.name} onerror={() => ((failed = "format"), m.redraw())} />
                        )}
                        <footer>
                            <b>{f.name}</b>
                            {download}
                        </footer>
                    </div>
                );
            if (failed == "load")
                return (
                    <div data-media-viewer data-kind={kind} data-load-error role="alert">
                        <i class="vp:i-[solar--danger-triangle-bold-duotone] vp:text-3xl" />
                        <b>{$L.l12834}</b>
                        <p>{$L.l12835}</p>
                        <button type="button" data-media-retry class="vp:btn vp:btn-primary" onclick={retry}>
                            {$L.l12836}
                        </button>
                        {download}
                    </div>
                );
            // canPlayType may answer "" for files a browser can in fact play, so it never blocks playback:
            // the unsupported message appears only when the media element reports an error and the file does arrive.
            if (failed)
                return (
                    <div data-media-viewer data-kind={kind} data-unsupported role="alert">
                        <i class="vp:i-[solar--danger-triangle-bold-duotone] vp:text-3xl" />
                        <b>{$L.l12809.replace("%type%", (ext(f.name) || kind).toUpperCase())}</b>
                        <p>{$L.l12810.replace("%name%", mime || ext(f.name))}</p>
                        <p>{$L.l12811}</p>
                        {download}
                    </div>
                );
            const Tag = kind;
            return (
                <div
                    data-media-viewer
                    data-kind={kind}
                    tabindex={0}
                    role="group"
                    aria-label={`${$L.l12819}: ${f.name}`}
                    onkeydown={key}
                    oncreate={({ dom }: m.VnodeDOM) => {
                        box = dom as HTMLElement;
                        document.addEventListener("fullscreenchange", onFull);
                    }}
                    onremove={() => document.removeEventListener("fullscreenchange", onFull)}
                >
                    <Tag
                        data-media-el
                        src={src}
                        preload="metadata"
                        playsinline
                        aria-label={f.name}
                        onclick={toggle}
                        oncreate={({ dom }: m.VnodeDOM) => (el = dom as HTMLMediaElement)}
                        onerror={(e: Event) => void onError(e.target as HTMLMediaElement, src)}
                        ontimeupdate={sync}
                        onloadedmetadata={() => {
                            if (el && resume) ((el.currentTime = resume), (resume = 0));
                            sync();
                        }}
                        onplay={sync}
                        onpause={sync}
                        onvolumechange={sync}
                        onratechange={sync}
                        onended={sync}
                    />
                    <div data-media-controls>
                        {btn(
                            playing ? $L.l12801 : $L.l12800,
                            playing ? "vp:i-[solar--pause-bold]" : "vp:i-[solar--play-bold]",
                            toggle,
                            {
                                "data-media-play": true,
                            },
                        )}
                        <span data-media-time aria-hidden="true">
                            {clock(time)}
                        </span>
                        <input
                            type="range"
                            data-media-seek
                            class="vp:range vp:range-primary vp:range-xs"
                            aria-label={$L.l12802}
                            min={0}
                            max={isFinite(length) ? length : 0}
                            step="any"
                            value={time}
                            aria-valuetext={`${clock(time)} / ${clock(length)}`}
                            oninput={(e: Event) =>
                                el && (el.currentTime = Number((e.target as HTMLInputElement).value))
                            }
                        />
                        <span data-media-time aria-hidden="true">
                            {clock(length)}
                        </span>
                        <span data-media-sound>
                            {btn(
                                $L.l12820,
                                muted || volume == 0
                                    ? "vp:i-[solar--volume-cross-linear]"
                                    : "vp:i-[solar--volume-loud-linear]",
                                () => el && (el.muted = !el.muted),
                                { "aria-pressed": String(muted) },
                            )}
                            <input
                                type="range"
                                data-media-volume
                                class="vp:range vp:range-primary vp:range-xs"
                                aria-label={$L.l12803}
                                min={0}
                                max={1}
                                step="0.05"
                                value={muted ? 0 : volume}
                                oninput={(e: Event) =>
                                    el &&
                                    ((el.muted = false), (el.volume = Number((e.target as HTMLInputElement).value)))
                                }
                            />
                        </span>
                        <select
                            data-media-speed
                            class="vp:select vp:w-auto vp:select-sm"
                            aria-label={$L.l12804}
                            title={$L.l12804}
                            onchange={(e: Event) => setRate(Number((e.target as HTMLSelectElement).value))}
                        >
                            {SPEEDS.map((s) => (
                                <option value={s} selected={s == rate}>
                                    {s}x
                                </option>
                            ))}
                        </select>
                        {kind == "video" &&
                            btn(
                                $L.l12805,
                                full ? "vp:i-[solar--minimize-square-linear]" : "vp:i-[solar--maximize-square-linear]",
                                fullscreen,
                                { "data-media-full": true },
                            )}
                        {btn($L.l12807, "vp:i-[solar--keyboard-linear]", () => (help = !help), {
                            "aria-expanded": String(help),
                        })}
                        {download}
                    </div>
                    {help && <p data-media-help>{$L.l12808}</p>}
                    <footer>
                        <b>{f.name}</b>
                    </footer>
                </div>
            );
        },
    };
};
