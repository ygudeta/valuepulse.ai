// Journey (F14): owner sets a picture on an AI agent integration (Bridge), then sees it in CollabIQ.
import fs from "fs";
import path from "path";
import os from "os";
import zlib from "zlib";

// 128x128 PNG, bright orange background with a dark-blue diamond: unmistakable next to initials.
function makePng(size = 128) {
    const crcTable = Array.from({ length: 256 }, (_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
    const crc = (buf) => { let c = 0xffffffff; for (const b of buf) c = crcTable[(c ^ b) & 255] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
    const chunk = (type, data) => { const len = Buffer.alloc(4); len.writeUInt32BE(data.length); const td = Buffer.concat([Buffer.from(type), data]); const c = Buffer.alloc(4); c.writeUInt32BE(crc(td)); return Buffer.concat([len, td, c]); };
    const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(size, 0); ihdr.writeUInt32BE(size, 4); ihdr[8] = 8; ihdr[9] = 2;
    const raw = Buffer.alloc((size * 3 + 1) * size);
    const mid = size / 2;
    for (let y = 0; y < size; y++) {
        raw[y * (size * 3 + 1)] = 0;
        for (let x = 0; x < size; x++) {
            const diamond = Math.abs(x - mid) + Math.abs(y - mid) < size * 0.32;
            const o = y * (size * 3 + 1) + 1 + x * 3;
            const [r, g, b] = diamond ? [20, 40, 140] : [255, 120, 0];
            raw[o] = r; raw[o + 1] = g; raw[o + 2] = b;
        }
    }
    return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk("IHDR", ihdr), chunk("IDAT", zlib.deflateSync(raw)), chunk("IEND", Buffer.alloc(0))]);
}

const row = (page) => page.locator("tr[data-integration]", { hasText: "Bridge" }).first();
const rendered = (loc) => loc.evaluate((img) => img.complete && img.naturalWidth > 0);

export default async ({ page, step, shot, web }) => {
    const file = path.join(os.tmpdir(), "factory-test-agent.png");
    fs.writeFileSync(file, makePng());

    await step("Open Access management → Integrations");
    await page.goto(web + "/access/integrations");
    await page.waitForSelector("tr[data-integration]");
    await shot("integrations");

    await step("Open the Bridge AI agent integration");
    await row(page).click();
    await shot("detail");

    await step("Add a picture (PNG under 256 KB)");
    await page.locator("[data-picture-add] input[type=file]").setInputFiles(file);
    const face = row(page).locator("[data-integration-face] img");
    await face.waitFor({ timeout: 20000 });
    await page.waitForFunction(() => { const i = document.querySelector("tr[data-integration] [data-integration-face] img"); return i && i.complete && i.naturalWidth > 0; }, null, { timeout: 20000 });
    if (!(await rendered(face))) throw new Error("the picture did not load on the Integrations row");
    await shot("picture-on-row");

    await step("Open CollabIQ #ai-factory");
    await page.goto(web + "/collab/chat");
    await page.locator("a, button, li", { hasText: "ai-factory" }).first().click();
    await page.waitForSelector("[data-msg]");
    await shot("channel");

    await step("Open Bridge's conversation: the picture shows next to its messages");
    await page.locator("a, button, li", { hasText: "Bridge ·" }).first().click();
    const img = page.locator("[data-msg] [data-avatar] img").first();
    await img.waitFor({ timeout: 20000 });
    await page.waitForFunction(() => { const i = document.querySelector("[data-msg] [data-avatar] img"); return i && i.complete && i.naturalWidth > 0; }, null, { timeout: 20000 });
    await img.scrollIntoViewIfNeeded();
    await shot("picture-in-collabiq");

    await step("Remove the picture (cleanup)");
    await page.goto(web + "/access/integrations");
    await page.waitForSelector("tr[data-integration]");
    await row(page).click();
    await page.locator("[data-picture-remove]").click();
    await row(page).locator("[data-integration-face] img").waitFor({ state: "detached", timeout: 20000 });
    await shot("removed");
};
