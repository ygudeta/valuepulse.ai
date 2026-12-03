// Chapter 5 · PulseBI: one prompt builds a four-tab COO dashboard on US Airline Operations 360 (BigQuery / BigLake
// Iceberg), a walk through the tabs and maps, trend + forecast + what-if on a chart, the PowerPoint deck, a weekly
// subscription with the deck attached and a KPI alert.
//   FFMPEG=… node demo/record-bi.mjs <maya token file> <out dir>
import fs from "fs";
import { open, click, zoom, moveTo, glide } from "./harness.mjs";
const [tokFile, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, ctx, page, segments, fast, captions, say, finish } = await open({ base: BASE, tokenFile: tokFile, video: out, width: 1440, height: 810 });
const pause = (ms) => page.waitForTimeout(ms);
const step = (name) => console.log(new Date().toISOString().slice(11, 19), "▸", name);
const at = async (xy, ms = 650) => { await moveTo(page, xy[0], xy[1], ms); await page.mouse.down(); await page.mouse.up(); };
const PROMPT =
    "An operations dashboard for the COO. An Overview tab with flights, on-time rate (arrived within 15 minutes), cancellation rate and average departure delay, and on-time rate by month. " +
    "Then detail tabs: Airports (a map of airports by average departure delay, on-time rate by state, the worst 10 airports), " +
    "Network (a map of the 50 busiest routes drawn as arcs from origin to destination, coloured by average arrival delay, and flights by airline), " +
    "and Aircraft & ground events (ground stops and delay programs by airport and cause, aircraft by type).";
/** the board header's ⋯ button (no text, top right) */
const boardMenu = () => page.evaluate(() => { const b = [...document.querySelectorAll("button")].filter((x) => x.offsetParent && x.querySelector("i[class*='tabler--dots']") && x.getBoundingClientRect().top < 90 && x.getBoundingClientRect().left > 1300).pop(); if (!b) throw new Error("no board menu (editor open?)"); const r = b.getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; });
/** open the board ⋯ menu: after a tab click the first click doesn't register, so click again until its entries show */
const openBoardMenu = async () => {
    for (let i = 0; i < 3; i++) {
        await at(await boardMenu());
        await pause(1200);
        if (await page.evaluate(() => [...document.querySelectorAll("*")].some((e) => /^Download PowerPoint/.test(e.textContent.trim()) && e.offsetParent && e.children.length < 3))) return;
    }
};
/** a visible menu entry by its leading text */
const menuItem = (re) => page.evaluate((src) => { const rx = new RegExp(src); const e = [...document.querySelectorAll("*")].filter((e) => rx.test(e.textContent.trim()) && e.offsetParent && e.children.length < 3).pop(); const r = e?.getBoundingClientRect(); return r ? [r.x + r.width / 2, r.y + r.height / 2] : null; }, re.source);
// a board tab by the start of its name, any case (builds name them "Aircraft & Ground Events" or "Aircraft & ground events")
const tab = (name) => page.locator("button, [role=tab]").filter({ hasText: new RegExp("^\\s*" + name, "i") }).first();
/** scroll the board's scroller until a widget title is near the top third */
const scrollTo = async (title) => {
    const el = page.getByText(title, { exact: true }).last();
    await el.waitFor({ timeout: 30000 }).catch(() => {});
    const y = await el.evaluate((e) => e.getBoundingClientRect().y).catch(() => null);
    if (y != null) await glide(page, 1000, 500, y - 230);
};

try {
    // rehearsal: BOARD=<url> skips the build, save and tab walk
    if (process.env.BOARD) { await page.goto(process.env.BOARD, { waitUntil: "domcontentloaded" }); await pause(10000); }
    if (!process.env.BOARD) {
    // ---------------------------------------------------------------- 1. one prompt → a four-tab dashboard
    step("build");
    await fast(0, async () => {
        await page.goto(BASE + "/", { waitUntil: "domcontentloaded" });
        await pause(5000);
    });
    await say("PulseBI: a business user describes the dashboard; the AI builds it on a certified data product", 300);
    await click(page, page.getByText("PulseBI", { exact: true }).first());
    await pause(3500);
    await click(page, page.getByRole("button", { name: /New (dashboard|board)/i }).first());
    await pause(2500);
    await click(page, page.getByRole("button", { name: /Add source/ }).first());
    await pause(1500);
    await click(page, page.getByText("Product", { exact: true }).last());
    await pause(2000);
    await say("Source: US Airline Operations 360, 2.7 million flights in BigQuery (BigLake Iceberg)", 300);
    await click(page, page.locator("li, [role=option], button, a").filter({ hasText: /US Airline Operations 360\s*Network & Sched/ }).last());
    await pause(3000);
    const box = page.getByPlaceholder(/Describe the dashboard/).first();
    await click(page, box);
    await say("One prompt: an Overview tab, then Airports, Network and Aircraft & ground events", 300);
    await box.type(PROMPT.slice(0, 160), { delay: 18 });
    await fast(6, () => box.type(PROMPT.slice(160), { delay: 6 }));
    await pause(1200);
    await click(page, page.getByRole("button", { name: /Generate Agentic BI/ }).first());
    await say("It finds the data, applies the business definitions, plans each tab, writes and runs every query", 300);
    // ~3½ minutes of building, sped up
    await fast(14, async () => {
        // done when the progress list shows its last step ("Built your dashboard") and the button is enabled again
        await page.getByText("Built your dashboard", { exact: true }).first().waitFor({ timeout: 420000 }); // a stalled build fails the take
        for (let i = 0; i < 30; i++) {
            const busy = await page.getByRole("button", { name: /Generate Agentic BI/ }).first().isDisabled().catch(() => true);
            if (!busy) break;
            await pause(3000);
        }
        await pause(5000);
    });
    await say("Built in about 3½ minutes: four tabs, every number from live queries, and what to check before relying on it", 4500);

    // ---------------------------------------------------------------- 2. save
    step("save");
    await click(page, page.getByRole("button", { name: "Save", exact: true }).first());
    await pause(2000);
    await say("Save it: a schedule and live data, queried when opened", 2200);
    const saved = page.waitForResponse((r) => /\/api\/bi(\/\d+)?$/.test(new URL(r.url()).pathname) && ["POST", "PUT"].includes(r.request().method()), { timeout: 180000 });
    await click(page, page.getByRole("button", { name: "Save", exact: true }).last());
    const res = await fast(4, async () => { const r = await saved.catch(() => null); await pause(2000); return r; });
    console.log("saved", res?.status());
    // the saved board, opened from the PulseBI list (the editor stays at /bi)
    await fast(0, async () => { await page.goto(BASE + "/bi", { waitUntil: "domcontentloaded" }); await pause(6000); });
    await say("Saved: it's in the PulseBI list for everyone with access", 300);
    await click(page, page.getByText(/^COO /).first());
    await fast(3, async () => { await page.waitForURL(/\/bi\/\d+/, { timeout: 60000 }).catch(() => {}); await pause(9000); });
    console.log("board", page.url());

    }
    const boardUrlAll = page.url();
    // ---------------------------------------------------------------- 3. walk the tabs
    step("tabs");
    await say("Overview: the headline KPIs and the monthly trends", 300);
    await glide(page, 1000, 500, 900);
    await pause(2500);
    await glide(page, 1000, 500, -900);
    // the detail tabs, whatever this build named and grouped them
    const tabNames = await page.evaluate(() => [...document.querySelectorAll("button, [role=tab]")].filter((b) => b.offsetParent && b.getBoundingClientRect().top > 90 && b.getBoundingClientRect().top < 160).map((b) => b.textContent.trim().replace(/\s*\d+$/, "")).filter((t) => t && !/^overview$/i.test(t)));
    console.log("tabs", tabNames.join(" | "));
    for (const name of tabNames) {
        const parts = [];
        if (/airport/i.test(name)) parts.push("airports: delay on a map, the worst ten");
        if (/network|route/i.test(name)) parts.push("routes: the 50 busiest as arcs, width = flights, colour = arrival delay");
        if (/aircraft|ground|fleet/i.test(name)) parts.push("ground stops and delay programs by cause, the fleet by type");
        await say(name + (parts.length ? ": " + parts.join("; ") : ""), 300);
        await click(page, tab(name.slice(0, 8)));
        await pause(4500);
        // each map on the tab, then the rest
        const nMaps = await page.evaluate(() => document.querySelectorAll(".leaflet-container").length);
        let moved = 0;
        for (let k = 0; k < Math.min(2, nMaps); k++) {
            const y = await page.evaluate((k) => document.querySelectorAll(".leaflet-container")[k]?.getBoundingClientRect().y ?? null, k);
            if (y == null) break;
            await glide(page, 300, 500, y - 170);  // x 300: beside the maps, so the scroll never lands on one
            moved += y - 170;
            await pause(4000);
        }
        if (!nMaps) { await glide(page, 300, 500, 800); await pause(3000); moved = 800; }
        await glide(page, 300, 500, -moved);
    }
    await click(page, tab("Overview"));
    await pause(3000);
    try {
    // ---------------------------------------------------------------- 4. trend, forecast, reference line, what-if
    step("analytics");
    const boardUrl = boardUrlAll;
    await openBoardMenu();
    await pause(1200);
    await at(await menuItem(/^Edit$/));
    await fast(3, () => pause(8000));
    // the first monthly chart in the editor, whatever this build titled it
    const monthly = () => page.evaluate(() => [...document.querySelectorAll("span, div, h3, b, strong")].filter((e) => e.children.length == 0 && e.offsetParent && (/by month$/i.test(e.textContent.trim()) || (/^monthly /i.test(e.textContent.trim()) && !/(fell|rose|shift|drop|jump|spike|changed)/i.test(e.textContent))) && e.textContent.trim().length < 70 && !e.closest("[role=alert], .vp\\:alert") && e.getBoundingClientRect().left > 400).map((e) => ({ t: e.textContent.trim(), y: e.getBoundingClientRect().top }))[0] || null);
    let found = await monthly();
    if (found) {
        await page.evaluate((t) => { const e = [...document.querySelectorAll("span, div, h3, b, strong")].find((e) => e.children.length == 0 && e.offsetParent && e.textContent.trim() == t && e.getBoundingClientRect().left > 400); e?.scrollIntoView({ block: "center", behavior: "smooth" }); }, found.t);
        await pause(1800);
        found = await monthly();
    }
    const title = found?.t;
    console.log("chart", title);
    await say("Tableau-style analytics on any chart: open the widget", 300);
    const more = await page.evaluate((t) => { const h = [...document.querySelectorAll("*")].filter((e) => e.children.length == 0 && e.offsetParent && e.textContent.trim() == t && e.getBoundingClientRect().left > 400).shift(); const hr = h.getBoundingClientRect(); const b = [...document.querySelectorAll("button")].filter((x) => { const r = x.getBoundingClientRect(); return x.offsetParent && Math.abs(r.y - hr.y) < 30 && r.x > hr.x; }).sort((a, b) => a.getBoundingClientRect().x - b.getBoundingClientRect().x)[0]; const r = b.getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; }, title);
    let modify = null;
    for (let i = 0; i < 3 && !modify; i++) { await at(more); await pause(1200); modify = await menuItem(/^Modify$/); }
    await at(modify);
    await pause(4000);
    const field = (name) => page.locator("[data-field]").filter({ has: page.locator(":scope > span", { hasText: new RegExp("^" + name + "$") }) }).first();
    await field("Trend line").scrollIntoViewIfNeeded();
    await pause(800);
    await say("A linear trend line and a three-month forecast", 300);
    await click(page, field("Trend line").getByText("Linear", { exact: true }));
    await pause(1500);
    await click(page, field("Forecast").locator("select"));
    await field("Forecast").locator("select").selectOption("3");
    await pause(2500);
    await say("And a what-if parameter: what if it moved 10%?", 300);
    await click(page, field("What-if").locator("select"));
    await field("What-if").locator("select").selectOption("__new");
    await pause(2500);
    await click(page, page.getByRole("button", { name: "Apply" }).last());
    await fast(3, () => pause(6000));
    await zoom(page, page.getByText(title, { exact: true }).last(), 1.3);
    await pause(4500);
    await zoom(page, null);
    // save the board (the header Save opens the form; its own Save commits)
    await click(page, page.getByRole("button", { name: "Save", exact: true }).first());
    await pause(1500);
    const saved2 = page.waitForResponse((r) => /\/api\/bi(\/\d+)?$/.test(new URL(r.url()).pathname) && ["POST", "PUT"].includes(r.request().method()), { timeout: 180000 });
    await click(page, page.getByRole("button", { name: "Save", exact: true }).last());
    await fast(4, async () => { await saved2.catch(() => null); await pause(2000); });
    await fast(0, async () => { await page.goto(boardUrl, { waitUntil: "domcontentloaded" }); await pause(9000); });

    } catch (e) {
        console.log("SKIPPED analytics:", String(e.message || e).split("\n")[0]);
        await page.screenshot({ path: `${out}/skipped-analytics.png` }).catch(() => {});
        await page.keyboard.press("Escape").catch(() => {});
        await fast(0, async () => { await page.goto(boardUrlAll, { waitUntil: "domcontentloaded" }); await pause(9000); });
    }
    try {
    // ---------------------------------------------------------------- 5. PowerPoint
    step("ppt");
    await say("Download it as PowerPoint: built from the dashboard's data, every chart native and editable", 300);
    await openBoardMenu();
    await pause(1500);
    const dl = page.waitForEvent("download", { timeout: 240000 });
    await at(await menuItem(/^Download PowerPoint/));
    const deck = await fast(3, () => dl.catch(() => null));
    if (deck) await deck.saveAs(`${out}/${deck.suggestedFilename()}`).catch(() => {});
    await pause(1500);
    await say("16 slides: a summary, a stats slide per tab, one chart per slide with its takeaway; Edit data works in PowerPoint", 4200);

    } catch (e) {
        console.log("SKIPPED ppt:", String(e.message || e).split("\n")[0]);
        await page.screenshot({ path: `${out}/skipped-ppt.png` }).catch(() => {});
        await page.keyboard.press("Escape").catch(() => {});
        await fast(0, async () => { await page.goto(boardUrlAll, { waitUntil: "domcontentloaded" }); await pause(9000); });
    }
    try {
    // ---------------------------------------------------------------- 6. subscribe + alert
    step("subscribe");
    await openBoardMenu();
    await pause(1500);
    await at(await menuItem(/^Alerts & subscriptions/));
    await pause(2500);
    await click(page, page.getByText("New subscription", { exact: true }).first());
    await pause(2000);
    await say("Email it every Monday at 8 with the PowerPoint attached", 300);
    const sel = (label) => page.locator("label").filter({ hasText: label }).locator("select").first();
    await click(page, sel("How often"));
    await sel("How often").selectOption({ label: "Weekly" });
    await pause(900);
    await sel("Attach the dashboard deck").selectOption({ label: "PowerPoint (editable charts)" });
    await pause(1500);
    await click(page, page.getByRole("button", { name: "Save", exact: true }).last());
    await pause(2500);
    await click(page, page.locator("button", { hasText: "KPI alerts" }).last());
    await pause(1500);
    await click(page, page.getByText("New alert", { exact: true }).first());
    await pause(3500);
    await say("And an alert: email me if the cancellation rate goes above 2%, checked every hour", 300);
    const kpiSel = sel("KPI to watch");
    const cancel = await kpiSel.evaluate((el) => [...el.options].find((o) => /cancel/i.test(o.text))?.value ?? null);
    if (!cancel) throw new Error("no cancellation KPI");
    await kpiSel.selectOption(cancel);
    await pause(2500);
    await sel("Alert when it is").selectOption({ label: "above" });
    const thr = page.locator("input[type=number]:visible").last();
    await click(page, thr);
    await thr.fill("");
    await thr.type("2", { delay: 90 });
    await sel("Check every").selectOption({ label: "1 h" });
    await pause(1500);
    await click(page, page.getByRole("button", { name: "Save", exact: true }).last());
    await pause(3000);
    } catch (e) {
        console.log("SKIPPED subscribe:", String(e.message || e).split("\n")[0]);
        await page.screenshot({ path: `${out}/skipped-subscribe.png` }).catch(() => {});
        await page.keyboard.press("Escape").catch(() => {});
        await fast(0, async () => { await page.goto(boardUrlAll, { waitUntil: "domcontentloaded" }); await pause(9000); });
    }
    await say("One prompt to a dashboard, analytics, a deck and a schedule, on governed data", 4500);
} catch (e) {
    console.log("FAILED:", String(e.message || e).split("\n")[0]);
    await page.screenshot({ path: `${out}/failed.png` }).catch(() => {});
}
await say("");
fs.writeFileSync(`${out}/segments.json`, JSON.stringify(segments, null, 1));
fs.writeFileSync(`${out}/captions.json`, JSON.stringify(captions, null, 1));
console.log("video", await finish(process.env.FFMPEG));
await ctx.close().catch(() => {});
await browser.close();
process.exit(0);
