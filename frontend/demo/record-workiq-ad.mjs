// Chapter · WorkIQ ("docs that write with you"): New menu (doc, sheet, deck, PDF, wiki), a document written from the
// US Airline Operations 360 data product, its lineage and storage path (ADLS), a sheet, a deck, the wiki, download and
// save options, storage settings, then the deck in Present mode.
//   FFMPEG=… node demo/record-workiq-ad.mjs <maya token file> <out dir>     (REHEARSE=1: screenshots + controls, no video)
import fs from "fs";
import { open, click, zoom, moveTo, glide } from "./harness.mjs";
const [tokFile, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const REHEARSE = !!process.env.REHEARSE;
const { browser, ctx, page, segments, fast, captions, say, finish } = await open({ base: BASE, tokenFile: tokFile, video: REHEARSE ? undefined : out, width: 1440, height: 810 });
const pause = (ms) => page.waitForTimeout(ms);
let n = 0;
const step = async (name) => {
    console.log(new Date().toISOString().slice(11, 19), "▸", name);
    if (!REHEARSE) return;
    await page.screenshot({ path: `${out}/${String(++n).padStart(2, "0")}-${name}.png` });
    const ctl = await page.evaluate(() => [...new Set([...document.querySelectorAll("button, a, [role=menuitem], [role=tab], [placeholder]")].filter((b) => b.offsetParent && b.getBoundingClientRect().top > 70 && (b.textContent.trim() || b.placeholder)).map((b) => (b.textContent.trim() || "[" + b.placeholder + "]").replace(/\s+/g, " ").slice(0, 36)))].slice(0, 70).join(" | "));
    console.log("   controls:", ctl);
};
const section = async (name, fn) => {
    try { await fn(); }
    catch (e) { console.log("SKIPPED", name + ":", String(e.message || e).split("\n")[0]); await page.screenshot({ path: `${out}/skipped-${name}.png` }).catch(() => {}); await page.keyboard.press("Escape").catch(() => {}); }
};
/** wait for the AI: the page text grows, then settles */
const settle = async (max = 240000) => {
    const t0 = Date.now(); let last = -1, still = 0;
    await pause(4000);
    while (Date.now() - t0 < max) {
        await pause(2500);
        const len = await page.evaluate(() => document.body.innerText.length);
        if (len == last) { if (++still >= 3) break; } else still = 0;
        last = len;
    }
};
const newFile = async (kind) => {
    await fast(0, async () => { await page.goto(BASE + "/workiq", { waitUntil: "domcontentloaded" }); await pause(7000); });
    await click(page, page.getByRole("button", { name: /^New/ }).first());
    await pause(1000);
    await page.getByText(kind, { exact: true }).first().hover();
    await pause(900);
    const blank = page.getByText(new RegExp("^Blank " + kind.toLowerCase())).first();
    if (await blank.count()) await click(page, blank); else await click(page, page.getByText(kind, { exact: true }).first());
    await pause(8000);
};
const askPanel = async (text) => {
    const box = page.getByPlaceholder(/Ask PulseIQ/).last();
    await click(page, box);
    await box.type(text, { delay: 22 });
    await pause(500);
    await page.keyboard.press("Enter");
    await fast(8, () => settle(300000));
};

try {
    // ---------------------------------------------------------------- 1. the New menu
    await fast(0, async () => { await page.goto(BASE + "/workiq", { waitUntil: "domcontentloaded" }); await pause(8000); });
    await step("home");
    await say("WorkIQ: documents, spreadsheets, presentations, PDFs and a team wiki, with PulseIQ built in", 300);
    await click(page, page.getByRole("button", { name: /^New/ }).first());
    await pause(1500);
    await page.getByText("Document", { exact: true }).first().hover();
    await pause(1500);
    await step("new-menu");
    await pause(1500);
    await page.keyboard.press("Escape");

    // ---------------------------------------------------------------- 2. a document from the data product
    await section("doc", async () => {
        await newFile("Document");
        await step("blank-doc");
        await say("A blank page and a deadline: ask PulseIQ to write it from the data product", 300);
        await askPanel("Write a one-page brief for the COO on SFO departure delays, using our US Airline Operations 360 data: KPI tiles, a chart, a short table and what to do next.");
        await step("doc-written");
        await pause(4000);
        await glide(page, 1000, 500, 600);
        await pause(2500);
        await step("doc-body");
        await glide(page, 1000, 500, -600);
    });

    // ---------------------------------------------------------------- 3. lineage and where it is stored
    await section("details", async () => {
        await click(page, page.getByRole("button", { name: /^File$/ }).first());
        await pause(1000);
        await click(page, page.getByText("Details", { exact: true }).first());
        await pause(3500);
        await say("Details: built from US Airline Operations 360, and stored in the company's own Azure Data Lake", 300);
        await step("details");
        await pause(5000);
        await page.keyboard.press("Escape");
        await pause(800);
        await click(page, page.getByRole("button", { name: /^File$/ }).first());
        await pause(1000);
        await page.getByText("Download", { exact: true }).first().hover();
        await pause(1500);
        await say("Download as Word, PDF or more, or save to Google Drive or SharePoint", 300);
        await step("download-menu");
        await pause(3500);
        await page.keyboard.press("Escape");
    });

    // ---------------------------------------------------------------- 4. a spreadsheet
    await section("sheet", async () => {
        await newFile("Spreadsheet");
        await step("blank-sheet");
        await say("Spreadsheets: PulseIQ fills the sheet from the data and suggests formulas, a pivot and a chart", 300);
        await askPanel("Build a sheet of flights, average departure delay and cancellation rate by airline from US Airline Operations 360, then add a chart.");
        await step("sheet-written");
        await pause(4000);
    });

    // ---------------------------------------------------------------- 5. a presentation
    await section("deck", async () => {
        await newFile("Presentation");
        await step("blank-deck");
        await say("Presentations: a deck for Thursday's COO review, charts native and editable", 300);
        await askPanel("Make a 5-slide COO review deck on SFO departure delays from US Airline Operations 360, with charts.");
        await step("deck-written");
        await pause(4000);
    });

    // ---------------------------------------------------------------- 6. the wiki
    await section("wiki", async () => {
        await fast(0, async () => { await page.goto(BASE + "/workiq", { waitUntil: "domcontentloaded" }); await pause(6000); });
        await click(page, page.getByText("Wiki", { exact: true }).first());
        await pause(4000);
        await step("wiki");
        await say("And a team wiki for how the network runs", 2500);
    });

    // ---------------------------------------------------------------- 7. storage
    await section("storage", async () => {
        await click(page, page.getByText("Manage storage", { exact: true }).first());
        await pause(3500);
        await say("Files stay in your company's cloud: Azure Data Lake, Amazon S3 or Google Cloud Storage", 300);
        await step("storage");
        await pause(5000);
        await page.keyboard.press("Escape");
    });
} catch (e) {
    console.log("FAILED:", String(e.message || e).split("\n")[0]);
    await page.screenshot({ path: `${out}/failed.png` }).catch(() => {});
}
await say("");
if (!REHEARSE) {
    fs.writeFileSync(`${out}/segments.json`, JSON.stringify(segments, null, 1));
    fs.writeFileSync(`${out}/captions.json`, JSON.stringify(captions, null, 1));
    console.log("video", await finish(process.env.FFMPEG));
}
await ctx.close().catch(() => {});
await browser.close();
process.exit(0);
