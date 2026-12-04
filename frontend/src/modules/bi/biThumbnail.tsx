import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import * as htmlToImage from "html-to-image";

/**
 * Dashboard thumbnails (the pictures on the PulseBI list): captured in the browser from the board on screen, light
 * and dark, and stored with PUT /bi/{id}/thumbnail (nothing else on the board changes).
 */
export const captureThumbnail = async (id: string, element: HTMLElement) => {
    const images = await $U.export.image(element, true, 0.25);
    if (!images?.light && !images?.dark) throw new Error("capture");
    await $U.http.query<any>({
        url: $V.api.endpoints.bi.thumbnail,
        params: { id },
        method: "PUT",
        body: images,
        background: true,
    } as any);
};

const tried = new Set<string>();

/**
 * Self-healing thumbnails: a board opened by someone who may edit it, with no picture for the theme they use, gets
 * one captured quietly in the background (that theme only, so the screen never flickers). Once per board per visit.
 */
export const backgroundThumbnail = async (board: any, element: () => HTMLElement | undefined) => {
    const id = String(board?.id ?? "");
    if (!id || tried.has(id) || capturingThumbnail()) return;
    const theme = $V.storage.theme_dark ? "dark" : "light";
    if (board?.images?.[theme]) return;
    if (!$U.auth.can($A.permissions.biBoardUpdate, $A.scopes.bi, board)) return;
    if (!(board?.widgets ?? []).length) return;
    tried.add(id);
    try {
        await $U.wait(4000); // charts animate in, maps load their tiles
        const el = element();
        if (!el || !el.isConnected || document.hidden) return;
        const url = await htmlToImage.toPng(el, {
            pixelRatio: 0.25,
            filter: (dom: any) =>
                dom.tagName !== "BUTTON" && !("widgetMove" in (dom?.dataset || {})) && dom.className != "vp:i-[ooui--info]",
        });
        await $U.http.query<any>({
            url: $V.api.endpoints.bi.thumbnail,
            params: { id },
            method: "PUT",
            body: { [theme]: url },
            background: true,
        } as any);
    } catch (e) {
        console.warn("thumbnail", e);
    }
};

/** Message a board opened with ?capture=thumbnail sends its opener when done */
export type ThumbnailDone = { vpThumbnail: string; ok: boolean; message?: string };

/** Opened with ?capture=thumbnail (inside the "Update all thumbnails" window)? */
export const capturingThumbnail = () => m.route.param("capture") == "thumbnail";

/** In the board view: once the board has drawn, capture it, store it and tell the opener. */
export const autoCaptureThumbnail = async (id: string, element: () => HTMLElement | undefined) => {
    const done = (ok: boolean, message?: string) =>
        window.parent?.postMessage({ vpThumbnail: id, ok, message } as ThumbnailDone, location.origin);
    try {
        for (let i = 0; i < 40 && !element(); i++) await $U.wait(250);
        const el = element();
        if (!el) return done(false, "no board");
        // charts animate in, maps load their tiles
        await $U.wait(3500);
        await captureThumbnail(id, el);
        done(true);
    } catch (e: any) {
        done(false, e?.response?.message || e?.message || "failed");
    }
};

type Board = { id: string; name: string };

/**
 * "Update all thumbnails": each dashboard opens in turn in a small live window (it must be on screen for the charts
 * to draw), captures itself and reports back. Runs in the reader's own session, one board at a time.
 */
export const ThumbnailsRefresh: m.ClosureComponent<{ boards: Array<Board>; onclose: (changed: number) => void }> = ({
    attrs,
}) => {
    const boards = attrs.boards;
    let index = 0,
        ok = 0,
        failed: Array<{ name: string; message?: string }> = [],
        running = true,
        timer: any;
    const next = () => {
        clearTimeout(timer);
        index++;
        if (index >= boards.length || !running) running = false;
        else timer = setTimeout(() => skip("timed out"), 90000);
        m.redraw();
    };
    const skip = (message: string) => {
        failed.push({ name: boards[index]?.name ?? "", message });
        next();
    };
    const listen = (e: MessageEvent) => {
        if (e.origin != location.origin || !e.data || typeof e.data != "object" || !("vpThumbnail" in e.data)) return;
        const d = e.data as ThumbnailDone;
        if (d.vpThumbnail != boards[index]?.id) return;
        if (d.ok) ok++;
        else failed.push({ name: boards[index].name, message: d.message });
        next();
    };
    window.addEventListener("message", listen);
    timer = setTimeout(() => skip("timed out"), 90000);
    return {
        onremove: () => {
            running = false;
            clearTimeout(timer);
            window.removeEventListener("message", listen);
        },
        view: () => {
            const current = running ? boards[index] : null;
            return (
                <div
                    class="vp:fixed vp:inset-0 vp:z-[1000] vp:grid vp:place-items-center vp:bg-black/50"
                    data-thumbnails-refresh
                >
                    <div class="vp:grid vp:w-[min(46rem,94vw)] vp:gap-3 vp:rounded-2xl vp:bg-base-100 vp:p-5 vp:shadow-2xl">
                        <header class="vp:flex vp:items-center vp:gap-2">
                            <i class="vp:i-[hugeicons--image-02] vp:text-primary" />
                            <b>{$L.l5992}</b>
                            <span class="vp:grow" />
                            <small class="vp:opacity-70" data-progress>
                                {Math.min(index + (running ? 1 : 0), boards.length)} / {boards.length}
                            </small>
                        </header>
                        <progress class="vp:progress vp:w-full vp:progress-primary" value={index} max={boards.length} />
                        {current ? (
                            <>
                                <small class="vp:truncate">
                                    <i class="vp:i-[svg-spinners--ring-resize] vp:align-middle" /> {current.name}
                                </small>
                                {/* a live window: the board has to be on screen for its charts to draw */}
                                <div class="vp:h-[315px] vp:overflow-hidden vp:rounded-lg vp:border vp:border-base-content/10">
                                    <iframe
                                        key={current.id}
                                        src={`/bi/${encodeURIComponent(current.id)}?capture=thumbnail`}
                                        title={current.name}
                                        style="width:1440px;height:900px;border:0;transform:scale(0.35);transform-origin:0 0"
                                    />
                                </div>
                            </>
                        ) : (
                            <p>
                                {$L.l5993.replace("%n%", String(ok))}
                                {failed.length > 0 && (
                                    <small class="vp:mt-2 vp:block vp:text-error">
                                        {$L.l5994.replace("%n%", String(failed.length))}:{" "}
                                        {failed.map((f) => f.name).join(", ")}
                                    </small>
                                )}
                            </p>
                        )}
                        <footer class="vp:flex vp:justify-end">
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm"
                                onclick={() => ((running = false), attrs.onclose(ok))}
                            >
                                {running ? $L.l4312 : $L.l5995}
                            </button>
                        </footer>
                    </div>
                </div>
            );
        },
    };
};
