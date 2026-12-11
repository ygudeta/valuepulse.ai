// PulseIQ pilot: chat answer with the live ontology path and a map, then Work mode (brief + deck), then WorkIQ on your storage.
//   node demo/record-pulseiq.mjs <maya token file> <out dir>
import fs from "fs";
import { open, click, type, glide, zoom, moveTo } from "./harness.mjs";
const [tokFile, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, ctx, page, segments, fast, captions, say, finish } = await open({ base: BASE, tokenFile: tokFile, video: out, width: 1440, height: 810 });
const pause = (ms) => page.waitForTimeout(ms);
const idle = async (timeout = 400000) => {
    // the composer stops saying "Working…" when an answer or a file is done
    await page.waitForFunction(() => !/Working|Writing|Researching/i.test(document.querySelector("textarea")?.placeholder || ""), null, { timeout });
};

/** "@Airline 360 …": type @ and part of the name, pick the product from the suggestions, then the question */
const askAbout = async (product, rest, delay = 38) => {
    await type(page, "textarea", "@" + product.split(" ")[0], 70);
    await page.waitForSelector("[data-chat-mentions] button", { timeout: 15000 });
    await pause(900);
    const hit = page.locator("[data-chat-mentions] button").filter({ hasText: product }).first();
    await (await hit.count() ? hit : page.locator("[data-chat-mentions] button").first()).dispatchEvent("mousedown");
    await pause(700);
    await page.locator("textarea").first().pressSequentially(rest, { delay });
};
const step = (name) => console.log(new Date().toISOString().slice(11, 19), "▸", name);
try {
await page.goto(BASE + "/", { waitUntil: "load" });
await pause(3500);
await pause(1500);
await say("Name a data product with @ and ask in plain English", 1500);

step("chat");
// 1. Chat: airports on a map, with the ontology path shown while it thinks
await askAbout("Airline 360", process.env.Q1 || "show me delayed departures by airport on a map");
await pause(600);
await page.keyboard.press("Enter");
await say("⏩ Routing to the Airline 360 data product (sped up)");
// the ontology path shows while it thinks; a quick (or cached) answer can arrive first
const first = await fast(6, () => Promise.race([
    page.waitForSelector("[data-onto-node]", { timeout: 300000 }).then(() => "graph"),
    page.waitForSelector("[data-ranking], [data-chunk-tabs]", { timeout: 300000 }).then(() => "answer"),
]));
if (first == "graph") {
    await say("Live: the question traced through the Airline 360 ontology");
    await pause(5000);
    await say("⏩ Querying Databricks (sped up)");
    // done when the input is free again (whatever shape the answer takes)
    await fast(8, () => idle(420000));
} else {
    await idle();
}
await pause(800);
await say("The answer, with key figures and the data it is based on", 4500);
// the traced answer opens on the map when the question asks for one; the classic answer has a Map tab
const rankMap = page.locator("[data-ranking-map]").first();
if (!(await rankMap.count())) {
    const mapTab = page.locator("[data-chunk-tabs] nav button", { hasText: "Map" }).first();
    if (await mapTab.count()) await click(page, mapTab);
}
await pause(1000);
// the traced answer already shows the map large; the map's canvas sits over its expand button, so no expand
const mapArea = page.locator("[data-ranking-map], [data-chunk-tabs] [data-tab-active]").first();
if (await mapArea.count()) { await mapArea.scrollIntoViewIfNeeded(); await moveTo(page, 1415, 300); }
await say("Airports plotted on a map from their latitude and longitude", 1200);
if (await mapArea.count()) { await zoom(page, mapArea, 1.35); await pause(4200); await zoom(page, null); }
if (first != "graph") {
    const head = page.locator("button", { hasText: /Ontology path|Reasoning|thought process/i }).first();
    if (await head.count()) {
        await head.scrollIntoViewIfNeeded();
        await click(page, head);
        await pause(1200);
        if (await page.locator("[data-onto-node]").count()) {
            await page.locator("[data-onto-node]").first().scrollIntoViewIfNeeded();
            await say("The question was traced through the Airline 360 ontology", 5500);
        }
    }
}
// how the answer was traced: the entities and counts along the ontology path
const traced = page.getByText("How we traced it", { exact: false }).first();
if (await traced.count()) {
    await traced.scrollIntoViewIfNeeded();
    await moveTo(page, 700, 450);
}

step("work");
// 2. Work mode (a new chat in Work mode): the same data becomes a Word brief, then a deck
await say("Work mode: create documents from the data", 2500);
await click(page, page.locator("a, button").filter({ hasText: /^\s*New chat/ }).first());
await pause(1500);
await click(page, page.locator("button").filter({ hasText: /^\s*Work\s*$/ }).first(), 400, { escape: true });
await pause(1000);
const cards = () => page.locator("button", { hasText: "Save to WorkIQ" }).count();
// a finished document shows its card; if the live connection blinked, the document is still saved in the chat: reload
const waitCard = async (n) => {
    const more = () => page.waitForFunction((k) => [...document.querySelectorAll("button")].filter((x) => /Save to WorkIQ/.test(x.textContent || "")).length > k, n, { timeout: 480000, polling: 2000 });
    try { await more(); } catch { console.log("no live card: reloading the chat"); await page.reload({ waitUntil: "domcontentloaded" }); await page.waitForTimeout(4000); await more(); }
};
const before = await cards();
await askAbout("Airline 360", process.env.Q2 || "write an executive brief on delayed departures by airport", 30);
await page.keyboard.press("Enter");
await say("⏩ Writing the brief from Airline 360 data (sped up)");
await fast(16, () => waitCard(before));
await pause(1500);
await say("Word brief with KPI tiles, charts and sources", 5000);
await glide(page, 1130, 470, 1300);
await pause(1000);

const slides = page.locator("button").filter({ hasText: /^\s*Slides\s*$/ }).first();
if (await slides.count()) await click(page, slides);
const before2 = await cards();
await type(page, "textarea", process.env.Q3 || "Make this a 5-slide deck for the ops leadership team", 30);
await page.keyboard.press("Enter");
await say("⏩ Building the PowerPoint deck (sped up)");
await fast(16, () => waitCard(before2));
await pause(1500);
await say("PowerPoint deck with editable charts", 5000);
await glide(page, 1130, 470, 900);

step("save");
// 3. Save both to WorkIQ: they are stored in your own cloud storage
const saveButtons = page.locator("[data-chat-history] button, main button").filter({ hasText: /^\s*Save to WorkIQ\s*$/ });
for (let i = 0; i < Math.min(2, await saveButtons.count()); i++) {
    await click(page, saveButtons.nth(i));
    await pause(2000);
    const confirm = page.locator("[role=dialog] button, dialog button").filter({ hasText: /^\s*(Save|Save here|Done)\s*$/ }).first();
    if (await confirm.count()) { await click(page, confirm); await pause(1500); }
}
await say("Saved to WorkIQ", 2000);
// the saved brief in WorkIQ: what it was built from (lineage) and where the file lives (the ADLS path)
await page.goto(BASE + "/workiq", { waitUntil: "domcontentloaded" });
await pause(3000);
await click(page, page.locator("a, button, li").filter({ hasText: /^\s*My files\s*$/ }).first());
await pause(1800);
await page.locator("tr [data-workiq-name]").filter({ hasText: /^\s*PulseIQ\s*$/ }).first().dblclick();
await pause(1500);
await page.locator("tr [data-workiq-name]").filter({ hasText: /^\s*Documents\s*$/ }).first().dblclick();
await pause(1800);
await say("The brief in WorkIQ · My files › PulseIQ › Documents", 2500);
// newest first, then select it (a click on its row; Escape would clear the selection)
const sort = page.locator("button").filter({ hasText: /^\s*Modified/ }).first();
const brief = page.locator("tbody tr").filter({ hasText: /\.docx/ }).first();
await click(page, brief.locator("td").nth(3));
await pause(800);
const det = page.locator('button[title="Details"]').first();
if (await det.count() && !(await det.evaluate((x) => x.className.includes("btn-active")))) await click(page, det);
await pause(2500);
const store = page.locator("[data-workiq-details] code").first();
if (await store.count()) {
    await store.evaluate((e) => e.scrollIntoView({ block: "center" }));
    await pause(600);
    await say("Stored in your own Azure Data Lake Storage: the file's path in your storage account", 800);
    await zoom(page, store, 2.1);
    await pause(5200);
    await zoom(page, null);
}
const built = page.locator("[data-workiq-details] h4").filter({ hasText: /Built from/ }).first();
if (await built.count()) {
    await page.locator("[data-workiq-details] [data-built-from]").first().evaluate((e) => e.scrollIntoView({ block: "center" }));
    await pause(600);
    await say("Built from: the Airline 360 data product and the Databricks tables behind its figures", 800);
    // the heading and the list under it
    const list = page.locator("[data-workiq-details] [data-built-from]").first();
    await zoom(page, (await list.count()) ? list : built, 1.7);
    await pause(6000);
}
} catch (e) {
    console.log("FAILED:", String(e.message || e).split("\n")[0]);
    await page.screenshot({ path: `${out}/failed.png` }).catch(() => {});
}
await say("");
fs.writeFileSync(`${out}/segments.json`, JSON.stringify(segments, null, 1));
fs.writeFileSync(`${out}/captions.json`, JSON.stringify(captions, null, 1));
console.log("video", await finish(process.env.FFMPEG));
await ctx.close();
await browser.close();
process.exit(0);
