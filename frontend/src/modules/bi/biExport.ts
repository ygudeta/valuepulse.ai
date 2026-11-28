import { $U } from "@core/utilities";
import { toFilterBody } from "@modules/bi/BIWidgetsFilter";

/**
 * Board export as a WorkIQ deck (the data-rich-work rules): the server turns the board into slides from its own query
 * results — a cover, the summary and cautions, each page's KPI tiles, one native chart slide per chart (titled with its
 * finding, with a "Based on" line), tables, definitions. The same deck becomes:
 * - PowerPoint: WorkFiles.Pptx on the server (native, editable charts and text)
 * - PDF and PNG: WorkIQ's slide view, drawn off screen and captured (exactly what the WorkIQ preview shows)
 */

export type ExportKind = "pdf" | "pptx" | "png";

const fileName = (name: string, ext: string) =>
    `${(name || "dashboard").replace(/[\\/:*?"<>|]+/g, " ").trim().slice(0, 80)}.${ext}`;

const save = (blob: Blob, name: string) => {
    const a = document.createElement("a");
    a.href = URL.createObjectURL(blob);
    a.download = name;
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 2000);
};

const blobOf = async (dataUrl: string) => (await fetch(dataUrl)).blob();

/** "Region = West, Year = 2025": the filters the reader has on, in words, for the summary slide. */
export const filterNote = (board: VPTypeBI.BoardFull, payload: Record<string, any>) => {
    const parts: Array<string> = [];
    for (const f of ((board as any).filters ?? []) as Array<any>) {
        const v = payload[f.id];
        if (Array.isArray(v) && v.length) {
            const labels = v.map((x) => (f.options ?? []).find((o: any) => String(o.id) == String(x))?.label ?? String(x));
            parts.push(`${f.label} = ${labels.slice(0, 4).join(", ")}${labels.length > 4 ? "…" : ""}`);
        } else if (v && typeof v == "object" && (v.min != null || v.max != null) && (v.min !== "" || v.max !== "")) {
            parts.push(`${f.label} ${v.min ?? "…"}–${v.max ?? "…"}`);
        }
    }
    return parts.join("; ") || undefined;
};

/** The board as a deck: its queries run now, with the filters on screen. */
export const boardDeck = async (boardId: string, payload: Record<string, any>, note?: string) => {
    const r: any = await $U.http.query({
        url: `/bi/${boardId}/deck`,
        method: "POST",
        body: { filters: toFilterBody(payload), filterNote: note ?? null },
        background: true,
    } as any);
    return r?.data ?? r;
};

/**
 * Downloads the board as PowerPoint, PDF or PNG slides (one PNG, or a .zip of them). Resolves to the number of
 * slides.
 */
export const exportBoard = async (opts: {
    kind: ExportKind;
    board: VPTypeBI.BoardFull;
    filters: Record<string, any>;
    onStage?: (stage: "data" | "file") => void;
}) => {
    const { kind, board } = opts;
    opts.onStage?.("data");
    const deck = await boardDeck(String(board.id), opts.filters, filterNote(board, opts.filters));
    const name = board.name || deck?.title || "Dashboard";
    opts.onStage?.("file");
    const { deckFile, deckPdf, deckImages } = await import("@modules/home/WorkPreview");
    if (kind == "pptx") {
        save(await deckFile(deck, "pptx"), fileName(name, "pptx"));
    } else if (kind == "pdf") {
        save(await deckPdf(deck), fileName(name, "pdf"));
    } else {
        const { urls } = await deckImages(deck, "png");
        if (urls.length == 1) save(await blobOf(urls[0]), fileName(name, "png"));
        else {
            const { default: JSZip } = await import("jszip");
            const zip = new JSZip();
            for (let i = 0; i < urls.length; i++)
                zip.file(`${String(i + 1).padStart(2, "0")} ${fileName(deck.slides[i]?.title || name, "png")}`, await blobOf(urls[i]));
            save(await zip.generateAsync({ type: "blob" }), fileName(name, "zip"));
        }
    }
    return (deck?.slides ?? []).length as number;
};
