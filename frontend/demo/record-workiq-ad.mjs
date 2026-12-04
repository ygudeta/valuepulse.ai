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
    if (process.env.ONLY && !process.env.ONLY.split(",").includes(name)) return;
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
    // the menu item, not a folder named "Documents" or a hidden copy
    const item = page.getByText(kind, { exact: true }).locator("visible=true").first();
    await moveTo(page, ...(await item.boundingBox().then((r) => [r.x + r.width / 2, r.y + r.height / 2])));
    await item.hover();
    await pause(1200);
    const blank = page.getByText(new RegExp("^Blank " + kind.toLowerCase())).locator("visible=true").first();
    if (await blank.count()) await click(page, blank); else await click(page, item);
    await pause(8000);
};
let deckUrl = "";
const askPanel = async (text, product = true) => {
    const box = page.getByPlaceholder(/Ask PulseIQ/).last();
    await click(page, box);
    if (product) {
        await box.type("@US Airline", { delay: 70 });
        await pause(2200);
        const opt = page.getByText(/^US Airline Operations 360$/).last();
        if (await opt.isVisible().catch(() => false)) { await click(page, opt); await pause(800); } else console.log("no product picker");
        await box.type(" ", { delay: 30 });
    }
    await box.type(text, { delay: 22 });
    await pause(500);
    await page.keyboard.press("Enter");
    await fast(10, async () => {
        await pause(5000);
        const busy = () => page.evaluate(() => /Researching your data|Writing|Planning|Thinking|Reading/i.test([...document.querySelectorAll("[data-ai-panel], aside, [class*='assistant'], [class*='Assistant']")].map((e) => e.innerText).join(" ")) || [...document.querySelectorAll("button")].some((b) => b.offsetParent && /^Stop/.test(b.textContent.trim())));
        for (let i = 0; i < 160 && (await busy()); i++) await pause(2500);
        await settle(120000);
    });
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
        await askPanel("Write a one-page brief for the COO on SFO departure delays: KPI tiles, a chart, a short table and what to do next.");
        await step("doc-written");
        await pause(3000);
        // give it a real name (the title in the editor header)
        const name = page.getByText(/^Untitled document/).first();
        if (await name.isVisible().catch(() => false)) {
            await click(page, name);
            await pause(600);
            await page.keyboard.press("Meta+A");
            await page.keyboard.type("SFO delay brief for the COO", { delay: 35 });
            await page.keyboard.press("Enter");
            await pause(1500);
        }
        await glide(page, 1000, 500, 600);
        await pause(2500);
        await step("doc-body");
        await glide(page, 1000, 500, -600);
    });

    // ---------------------------------------------------------------- 3. lineage and where it is stored
    await section("details", async () => {
        await fast(0, async () => { await page.goto(BASE + "/workiq", { waitUntil: "domcontentloaded" }); await pause(6000); });
        const row = page.getByText(/^SFO delay brief for the COO/).first();
        await click(page, row);
        await pause(1200);
        await click(page, page.locator("button[title='Details']").first());
        await pause(3500);
        await say("Details: built from US Airline Operations 360, stored in the company's own Azure Data Lake", 300);
        await step("details");
        await pause(5000);
        // the row menu: download and save elsewhere
        await row.click({ button: "right" }).catch(() => {});
        await pause(1500);
        await step("row-menu");
        const dl = page.getByText("Download", { exact: true }).locator("visible=true").first();
        if (await dl.count()) {
            await dl.hover();
            await pause(1500);
            await say("Download as Word or PDF, or save to Google Drive or SharePoint", 300);
            await step("download-menu");
            await pause(3500);
        }
        await page.keyboard.press("Escape");
    });

    // ---------------------------------------------------------------- 4. a spreadsheet
    await section("sheet", async () => {
        await newFile("Spreadsheet");
        await step("blank-sheet");
        await say("Spreadsheets: PulseIQ fills the sheet from the data and suggests formulas, a pivot and a chart", 300);
        await askPanel("Build a sheet of flights, average departure delay and cancellation rate by airline, then add a chart.");
        await step("sheet-written");
        await pause(4000);
    });

    // ---------------------------------------------------------------- 5. a presentation (the COO deck PulseIQ built)
    await section("deck", async () => {
        await fast(0, async () => { await page.goto(BASE + "/workiq", { waitUntil: "domcontentloaded" }); await pause(6000); });
        const deck = page.getByText(/(SFO|COO).*\.pptx$/i).first();
        await say("Presentations: the COO deck PulseIQ built from the same data, every chart editable", 300);
        await deck.dblclick();
        await pause(10000);
        await step("deck-open");
        deckUrl = page.url();
        await pause(4000);
    });

    // ---------------------------------------------------------------- 6. the wiki
    await section("wiki", async () => {
        // straight into the team's space (the wiki home also lists test spaces)
        await fast(0, async () => {
            await page.goto(BASE + "/workiq/wiki", { waitUntil: "domcontentloaded", timeout: 90000 });
            await pause(6000);
            await page.getByText("Network Operations", { exact: true }).first().click();
            await pause(5000);
        });
        await say("Wiki: the team's runbooks and how-tos, with PulseIQ as co-author", 300);
        await step("space");
        await click(page, page.getByRole("button", { name: /New page/ }).first());
        await pause(2500);
        await step("new-page");
        await say("Start from a template: Runbook", 300);
        await click(page, page.getByText("Runbook", { exact: true }).last());
        await pause(4000);
        await step("runbook");
        const title = page.locator("[data-wiki-main] input:visible, article input:visible").first();
        await click(page, title);
        await page.keyboard.press("Meta+A");
        await title.type("SFO turn buffer runbook", { delay: 40 });
        console.log("title now", await title.inputValue().catch(() => "?"));
        await pause(800);
        await click(page, page.getByRole("button", { name: /Ask PulseIQ/ }).first());
        await pause(2500);
        await step("wiki-ai");
        // select the template's body so the draft fills it in (instead of landing above it)
        await click(page, page.locator("[contenteditable=true]").first());
        await page.keyboard.press("Meta+A");
        await pause(800);
        // co-author with the facts the page needs (Draft this page alone fills placeholders)
        const coBox = page.locator("[data-wiki-ai] textarea").first();
        await click(page, coBox);
        await coBox.type("Draft this runbook: from the next schedule change, A320 evening turns at SFO (17:00-20:00) get a 10-minute buffer, 35 to 45 minutes. Owner: Liam Patel, Network Planning. Check it weekly in the COO dashboard, on-time = arrived within 15 minutes (US Airline Operations 360). Escalate to Daniel Okafor if SFO evening on-time stays under 75% for two weeks.", { delay: 8 });
        await pause(600);
        await page.keyboard.press("Enter");
        // done when the draft is in the page (it names the owner), not when the panel goes quiet
        await fast(8, async () => {
            await page.waitForFunction(() => /Liam Patel/.test(document.querySelector("[contenteditable=true]")?.textContent || ""), null, { timeout: 300000, polling: 2000 }).catch(() => console.log("no draft in the page"));
            await pause(3000);
        });
        await say("PulseIQ drafts the runbook from the facts you give it, in the team's template", 300);
        await glide(page, 900, 450, 500);
        await pause(3000);
        await step("wiki-drafted");
        await pause(4000);
        await click(page, page.getByRole("button", { name: /^Save/ }).first());
        await pause(3000);
        await step("wiki-saved");
    });

    // ---------------------------------------------------------------- 6b. storage, from the WorkIQ home
    await fast(0, async () => { await page.goto(BASE + "/workiq", { waitUntil: "domcontentloaded" }); await pause(6000); });
    // ---------------------------------------------------------------- 7. storage
    await section("storage", async () => {
        await click(page, page.getByText("Manage storage", { exact: true }).first());
        await pause(3500);
        await say("Files stay in your company's cloud: Azure Data Lake, Amazon S3 or Google Cloud Storage", 300);
        await step("storage");
        await pause(5000);
        await page.keyboard.press("Escape");
    });
    // ---------------------------------------------------------------- 8. present the deck
    await section("present", async () => {
        if (!deckUrl) throw new Error("no deck");
        await fast(0, async () => { await page.goto(deckUrl, { waitUntil: "domcontentloaded" }); await pause(9000); });
        await say("And present it: the deck, full screen", 300);
        await click(page, page.getByText("Slideshow", { exact: true }).first());
        await pause(4000);
        await step("present");
        for (let i = 0; i < 4; i++) { await page.keyboard.press("ArrowRight"); await pause(3500); }
        await step("present-end");
        await page.keyboard.press("Escape");
        await pause(1000);
    });
    await say("WorkIQ. From blank page to boardroom, on your company's data and in your company's cloud", 4500);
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
