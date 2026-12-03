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
const boardMenu = () => page.evaluate(() => { const b = [...document.querySelectorAll("button")].filter((x) => x.offsetParent && !x.textContent.trim() && x.getBoundingClientRect().top < 90 && x.getBoundingClientRect().left > 1300).pop(); const r = b.getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; });
/** a visible menu entry by its leading text */
const menuItem = (re) => page.evaluate((src) => { const rx = new RegExp(src); const e = [...document.querySelectorAll("*")].filter((e) => rx.test(e.textContent.trim()) && e.offsetParent && e.children.length < 3).pop(); const r = e?.getBoundingClientRect(); return r ? [r.x + r.width / 2, r.y + r.height / 2] : null; }, re.source);
const tab = (name) => page.locator("button, [role=tab]").filter({ hasText: new RegExp("^" + name.replace(/[&]/g, "\\$&") + "\\s*\\d*$") }).first();
/** scroll the board's scroller until a widget title is near the top third */
const scrollTo = async (title) => {
    const el = page.getByText(title, { exact: true }).last();
    await el.waitFor({ timeout: 30000 }).catch(() => {});
    const y = await el.evaluate((e) => e.getBoundingClientRect().y).catch(() => null);
    if (y != null) await glide(page, 1000, 500, y - 230);
};

try {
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
    await click(page, page.getByRole("button", { name: "Save", exact: true }).last());
    await fast(4, async () => { await page.waitForURL(/\/bi\/\d+/, { timeout: 60000 }).catch(() => {}); await pause(9000); });
    const boardUrl = page.url();
    console.log("board", boardUrl);

    // ---------------------------------------------------------------- 3. walk the tabs
    step("tabs");
    await say("Overview: the headline KPIs and the monthly trends", 300);
    await glide(page, 1000, 500, 900);
    await pause(2500);
    await glide(page, 1000, 500, -900);
    await click(page, tab("Airports"));
    await pause(4000);
    await say("Airports: delay by airport on a map, on-time rate by state, the worst ten", 300);
    await glide(page, 1000, 500, 700);
    await pause(3500);
    await glide(page, 1000, 500, 800);
    await pause(3000);
    await glide(page, 1000, 500, -1500);
    await click(page, tab("Network"));
    await pause(5000);
    await say("Network: the 50 busiest routes as arcs, width = flights, colour = average arrival delay", 300);
    await scrollTo("50 Busiest Routes by Arrival Delay").catch(() => glide(page, 1000, 500, 900));
    await pause(1500);
    const mapCard = page.locator("[data-map], .leaflet-container").first();
    await zoom(page, mapCard, 1.35);
    await pause(4500);
    await zoom(page, null);
    await glide(page, 1000, 500, -1200);
    await click(page, tab("Aircraft & Ground Events"));
    await pause(4000);
    await say("Aircraft & ground events: ground stops and delay programs by cause, the fleet by type", 300);
    await glide(page, 1000, 500, 800);
    await pause(3000);
    await glide(page, 1000, 500, -800);
    await click(page, tab("Overview"));
    await pause(3000);

    // ---------------------------------------------------------------- 4. trend, forecast, reference line, what-if
    step("analytics");
    await at(await boardMenu());
    await pause(1200);
    await at(await menuItem(/^Edit$/));
    await fast(3, () => pause(8000));
    const title = "On-Time Performance by Month";
    for (let i = 0; i < 12; i++) {
        const seen = await page.evaluate((t) => [...document.querySelectorAll("*")].some((e) => e.children.length < 3 && e.offsetParent && e.textContent.trim() == t && e.getBoundingClientRect().left > 400 && e.getBoundingClientRect().top > 150 && e.getBoundingClientRect().top < 600), title);
        if (seen) break;
        await moveTo(page, 1100, 600, 200); await page.mouse.wheel(0, 400); await pause(700);
    }
    await say("Tableau-style analytics on any chart: open the widget", 300);
    const more = await page.evaluate((t) => { const h = [...document.querySelectorAll("*")].filter((e) => e.children.length < 3 && e.offsetParent && e.textContent.trim() == t && e.getBoundingClientRect().left > 400).shift(); const hr = h.getBoundingClientRect(); const b = [...document.querySelectorAll("button")].filter((x) => { const r = x.getBoundingClientRect(); return x.offsetParent && Math.abs(r.y - hr.y) < 30 && r.x > hr.x; }).sort((a, b) => a.getBoundingClientRect().x - b.getBoundingClientRect().x)[0]; const r = b.getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; }, title);
    await at(more);
    await pause(1200);
    await at(await menuItem(/^Modify$/));
    await pause(4000);
    const field = (name) => page.locator("[data-field]").filter({ has: page.locator(":scope > span", { hasText: new RegExp("^" + name + "$") }) }).first();
    await field("Trend line").scrollIntoViewIfNeeded();
    await pause(800);
    await say("A linear trend line and a three-month forecast", 300);
    await click(page, field("Trend line").getByText("Linear", { exact: true }));
    await pause(1500);
    await click(page, field("Forecast").locator("select"));
    await field("Forecast").locator("select").selectOption("3");
    await page.keyboard.press("Escape").catch(() => {});
    await pause(2500);
    await say("A target line at 80%", 300);
    const refVal = field("Reference line").locator("input[type=number]");
    await click(page, refVal);
    await refVal.type("0.8", { delay: 90 });
    await refVal.press("Tab");
    await field("Reference line").locator("input[type=text]").type("Target 80%", { delay: 45 });
    await field("Reference line").locator("input[type=text]").press("Tab");
    await pause(2000);
    await say("And a what-if parameter: what if on-time improved 10%?", 300);
    await click(page, field("What-if").locator("select"));
    await field("What-if").locator("select").selectOption("__new");
    await page.keyboard.press("Escape").catch(() => {});
    await pause(2500);
    await click(page, page.getByRole("button", { name: "Apply" }).last());
    await fast(3, () => pause(6000));
    await zoom(page, page.getByText(title, { exact: true }).last(), 1.3);
    await pause(4500);
    await zoom(page, null);
    // save the board (the header Save opens the form; its own Save commits)
    await click(page, page.getByRole("button", { name: "Save", exact: true }).first());
    await pause(1500);
    await click(page, page.getByRole("button", { name: "Save", exact: true }).last());
    await fast(4, () => pause(9000));

    // ---------------------------------------------------------------- 5. PowerPoint
    step("ppt");
    await say("Download it as PowerPoint: built from the dashboard's data, every chart native and editable", 300);
    await at(await boardMenu());
    await pause(1500);
    const dl = page.waitForEvent("download", { timeout: 240000 });
    await at(await menuItem(/^Download PowerPoint/));
    const deck = await fast(3, () => dl.catch(() => null));
    if (deck) await deck.saveAs(`${out}/${deck.suggestedFilename()}`).catch(() => {});
    await pause(1500);
    await say("16 slides: a summary, a stats slide per tab, one chart per slide with its takeaway; Edit data works in PowerPoint", 4200);

    // ---------------------------------------------------------------- 6. subscribe + alert
    step("subscribe");
    await at(await boardMenu());
    await pause(1500);
    await at(await menuItem(/^Alerts & subscriptions/));
    await pause(2500);
    await click(page, page.getByText("New subscription", { exact: true }).first());
    await pause(2000);
    await say("Email it every Monday at 8 with the PowerPoint attached", 300);
    const sel = (label) => page.locator("label").filter({ hasText: label }).locator("select").first();
    await click(page, sel("How often"));
    await sel("How often").selectOption({ label: "Weekly" });
    await page.keyboard.press("Escape").catch(() => {});
    await pause(900);
    await sel("Attach the dashboard deck").selectOption({ label: "PowerPoint (editable charts)" });
    await pause(1500);
    await click(page, page.getByRole("button", { name: "Save", exact: true }).last());
    await pause(2500);
    await click(page, page.locator("button", { hasText: "KPI alerts" }).last());
    await pause(1500);
    await click(page, page.getByText("New alert", { exact: true }).first());
    await pause(3500);
    await say("And an alert: email me when on-time performance drops below 78%, checked every hour", 300);
    await sel("KPI to watch").selectOption({ label: "On-Time Performance" });
    await pause(2500);
    await sel("Alert when it is").selectOption({ label: "below" });
    const thr = page.locator("input[type=number]:visible").last();
    await click(page, thr);
    await thr.fill("");
    await thr.type("0.78", { delay: 90 });
    await sel("Check every").selectOption({ label: "1 h" });
    await pause(1500);
    await click(page, page.getByRole("button", { name: "Save", exact: true }).last());
    await pause(3000);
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
