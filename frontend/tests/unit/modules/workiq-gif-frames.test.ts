import { afterEach, describe, expect, it, vi } from "vitest";
import { followGifs } from "@modules/workiq/WorkIqGif";

/** a saved .docx holding one stored (uncompressed) GIF */
function docx() {
    const name = Buffer.from("word/media/image1.gif"),
        data = Buffer.from("GIF89a-factory-test");
    const local = Buffer.alloc(30);
    local.writeUInt32LE(0x04034b50, 0);
    local.writeUInt32LE(data.length, 18);
    local.writeUInt16LE(name.length, 26);
    const central = Buffer.alloc(46);
    central.writeUInt32LE(0x02014b50, 0);
    central.writeUInt32LE(data.length, 20);
    central.writeUInt16LE(name.length, 28);
    const end = Buffer.alloc(22);
    end.writeUInt32LE(0x06054b50, 0);
    end.writeUInt16LE(1, 10);
    end.writeUInt32LE(30 + name.length + data.length, 16);
    const all = Buffer.concat([local, name, data, central, name, end]);
    return all.buffer.slice(all.byteOffset, all.byteOffset + all.length) as ArrayBuffer;
}

describe("decoded GIF frames", () => {
    afterEach(() => {
        vi.useRealTimers();
        vi.unstubAllGlobals();
    });

    const setup = () => {
        vi.useFakeTimers();
        const frames: Array<{ close: ReturnType<typeof vi.fn> }> = [];
        class ImageDecoder {
            tracks = { ready: Promise.resolve(), selectedTrack: { frameCount: 2 } };
            completed = Promise.resolve();
            async decode() {
                const image = { displayWidth: 8, displayHeight: 8, duration: 100_000, close: vi.fn() };
                frames.push(image);
                return { image };
            }
            close() {}
        }
        vi.stubGlobal("ImageDecoder", ImageDecoder);
        vi.stubGlobal("document", { hidden: false, createElement: () => ({}) });
        let open = "doc-1";
        const follow = followGifs({
            editor: () => ({ docInspect: async () => ({ blocks: [{ type: "image", media: "image1.gif", w: 8, h: 8 }] }) }),
            doc: () => open,
            content: async () => docx(),
        });
        return { frames, follow, switchTo: (id: string) => (open = id) };
    };

    it("are closed when another document is opened", async () => {
        const { frames, follow, switchTo } = setup();
        await vi.advanceTimersByTimeAsync(1100);
        expect(frames).toHaveLength(2);
        switchTo("doc-2");
        await vi.advanceTimersByTimeAsync(1100);
        expect(frames).toHaveLength(4);
        expect(frames.slice(0, 2).map((f) => f.close.mock.calls.length)).toEqual([1, 1]);
        expect(frames.slice(2).map((f) => f.close.mock.calls.length)).toEqual([0, 0]);
        follow.stop();
    });

    it("are closed when the editor goes away", async () => {
        const { frames, follow } = setup();
        await vi.advanceTimersByTimeAsync(1100);
        follow.stop();
        expect(frames.map((f) => f.close.mock.calls.length)).toEqual([1, 1]);
    });
});
