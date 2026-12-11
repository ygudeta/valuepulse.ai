// Chapter 6 · CollabIQ: Maya's Monday. "Needs your attention" → Mail (catch me up, reply idea, Help me write, turn into a
// meeting) → Calendar (find a time, invites, Prep me) → Chat (#ops-reliability catch up, data product mention, dashboard
// link) → the SFO delay review recording (chapters, action items, ask the recording).
//   FFMPEG=… node demo/record-collab.mjs <maya token file> <out dir>      (REHEARSE=1: screenshots per step, no video)
import fs from "fs";
import { open, click, zoom, moveTo, glide } from "./harness.mjs";
const [tokFile, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const REHEARSE = !!process.env.REHEARSE;
const { browser, ctx, page, segments, fast, captions, say, finish } = await open({ base: BASE, tokenFile: tokFile, video: REHEARSE ? undefined : out, width: 1440, height: 810 });
const pause = (ms) => page.waitForTimeout(ms);
let n = 0;
const step = async (name) => { console.log(new Date().toISOString().slice(11, 19), "▸", name); if (REHEARSE) await page.screenshot({ path: `${out}/${String(++n).padStart(2, "0")}-${name}.png` }); };
const shot = async (name) => { if (REHEARSE) await page.screenshot({ path: `${out}/${String(++n).padStart(2, "0")}-${name}.png` }); };
const CHANNEL = process.env.CHANNEL || "26920564-3493-4d42-a0f8-134b9fcfe6fe";
const RECORDING = process.env.RECORDING || "fbc15461-2661-4b32-bd8a-9be3344dbf81";
const BOARD = process.env.BOARD_URL || "https://azure.valuepulse.ai/bi/3825671";
/** wait for an AI answer: a busy element to go and text to settle */
const settle = async (ms = 60000) => { const t0 = Date.now(); let last = ""; while (Date.now() - t0 < ms) { await pause(2500); const now = await page.evaluate(() => document.body.innerText.length); if (String(now) == last) break; last = String(now); } };
const section = async (name, fn) => {
    try { await fn(); }
    catch (e) { console.log("SKIPPED", name + ":", String(e.message || e).split("\n")[0]); await page.screenshot({ path: `${out}/skipped-${name}.png` }).catch(() => {}); await page.keyboard.press("Escape").catch(() => {}); }
};

try {
    // ---------------------------------------------------------------- 1. home: needs your attention
    await fast(0, async () => { await page.goto(BASE + "/", { waitUntil: "domcontentloaded" }); await pause(9000); });
    await step("home");
    await say("Monday, 3 p.m.: PulseIQ's 'Needs your attention' pulls in mail, calendar, chat and recordings", 300);
    await glide(page, 1300, 500, 420);
    await pause(1500);
    const more = page.getByText(/^Show \d+ more/).first();
    if (await more.count()) { await click(page, more); await pause(1500); }
    await shot("attention");
    await pause(2500);

    // ---------------------------------------------------------------- 2. mail
    await section("mail", async () => {
        await click(page, page.getByText("CollabIQ", { exact: true }).first());
        await pause(2500);
        await click(page, page.getByRole("link", { name: /^Mail/ }).or(page.getByRole("button", { name: /^Mail/ })).first());
        await pause(5000);
        await step("inbox");
        await say("Mail, in ValuePulse: 'Catch me up' briefs the inbox with an action per email", 300);
        await click(page, page.getByText("Catch me up", { exact: false }).first());
        await fast(5, async () => { await pause(2000); await page.getByText(/reading your inbox/i).first().waitFor({ state: "hidden", timeout: 120000 }).catch(() => {}); await pause(1500); });
        await shot("catchup");
        await pause(4500);
        await say("Daniel asks why SFO delays jumped: PulseIQ suggests replies from the conversation", 300);
        await click(page, page.getByText(/SFO delays jumped again/).first());
        await fast(4, () => settle(60000));
        await step("message");
        await pause(2500);
        // a reply idea writes the reply with Help me write
        const idea = page.locator("button").filter({ hasText: /.{12,}/ }).filter({ has: page.locator("[class*='sparkle'], [class*='magic'], i") }).first();
        const chips = await page.evaluate(() => [...document.querySelectorAll("button")].filter((b) => b.offsetParent && b.getBoundingClientRect().top > 300 && b.textContent.trim().length > 14 && b.textContent.trim().length < 90).map((b) => b.textContent.trim()).slice(0, 8));
        console.log("chips", chips.join(" | "));
        await click(page, page.getByRole("button", { name: chips[0] }).first());
        await fast(4, () => settle(90000));
        await step("draft");
        await say("One click: Help me write drafts the reply with the numbers from the dashboard", 300);
        await pause(4000);
        await click(page, page.getByRole("button", { name: /^Send$/ }).last());
        await pause(2500);
        await say("Then 'Turn into a meeting': the invite is pre-filled from the conversation", 300);
        // the dialog: the first click after sending doesn't always register
        for (let i = 0; i < 3; i++) {
            if (await page.getByRole("button", { name: "Send invites" }).last().isVisible().catch(() => false)) break;
            await click(page, page.getByRole("button", { name: /Turn into a meeting/ }).last());
            await pause(2500);
            if (await page.getByRole("button", { name: "Send invites" }).last().isVisible().catch(() => false)) break;
        }
        await pause(1500);
        await step("turn-into-meeting");
    });

    // ---------------------------------------------------------------- 3. calendar
    await section("calendar", async () => {
        await click(page, page.getByRole("button", { name: /Send invites/ }).last());
        await pause(3000);
        await say("Sent: real calendar invites by email, and it's on everyone's calendar", 2500);
        await step("saved");
        await click(page, page.getByText("Calendar", { exact: true }).first());
        await pause(5000);
        await step("calendar");
        await click(page, page.getByText("Network ops sync", { exact: false }).last());
        await pause(2500);
        await say("Before the 6 p.m. sync, 'Prep me' briefs from past notes, the meeting chat and emails with the guests", 300);
        const before = await page.evaluate(() => document.body.innerText.length);
        await click(page, page.getByText("Prep me", { exact: false }).first());
        await fast(5, async () => { for (let i = 0; i < 40; i++) { await pause(2500); if ((await page.evaluate(() => document.body.innerText.length)) > before + 250) break; } await pause(2500); });
        await step("prep-me");
        await pause(6000);
        await page.keyboard.press("Escape").catch(() => {});
    });

    // ---------------------------------------------------------------- 4. chat
    await section("chat", async () => {
        await fast(0, async () => { await page.goto(`${BASE}/collab/chat?c=${CHANNEL}`, { waitUntil: "domcontentloaded" }); await pause(7000); });
        await step("channel");
        await say("Chat: #ops-reliability. 'Catch up' recaps what Maya missed, and what was asked of her", 300);
        await click(page, page.getByText("Catch up", { exact: true }).first());
        await fast(5, () => settle(90000));
        await step("chat-catchup");
        await pause(4500);
        await say("Mention the data product and paste the dashboard: both unfold as cards", 300);
        const box = page.locator("textarea:visible, [contenteditable=true]:visible").last();
        await click(page, box);
        await box.type("Here's the SFO view from ", { delay: 30 });
        await box.type("@Airline", { delay: 90 });
        await pause(2500);
        await shot("mention-picker");
        const opt = page.getByText(/US Airline Operations 360/).last();
        if (await opt.count()) { await click(page, opt); await pause(800); }
        await box.type(" on the COO dashboard: " + BOARD + " ", { delay: 12 });
        await pause(1200);
        await page.keyboard.press("Enter");
        await pause(4000);
        await step("posted");
        await pause(3500);
    });

    // ---------------------------------------------------------------- 5. the SFO delay review recording
    await section("recording", async () => {
        await fast(0, async () => { await page.goto(`${BASE}/collab/recordings?r=${RECORDING}`, { waitUntil: "domcontentloaded" }); await pause(8000); });
        await step("recording");
        await say("The SFO delay review was recorded: transcript, AI chapters and action items with timestamps", 300);
        await pause(3500);
        const action = page.getByText(/^0:52/).first();
        if (await action.count()) { await say("Click an action item: the player jumps to that moment", 300); await click(page, action); await pause(4000); await shot("jump"); }
        await click(page, page.getByText("Ask AI", { exact: true }).first());
        await pause(1500);
        await say("Ask the recording: answers cite the moment they come from", 300);
        const before = await page.evaluate(() => document.body.innerText.length);
        await click(page, page.getByText("What was decided?", { exact: true }).last());
        await fast(5, async () => { for (let i = 0; i < 40; i++) { await pause(2500); if ((await page.evaluate(() => document.body.innerText.length)) > before + 150) break; } await pause(3000); });
        await step("asked");
        await pause(5000);
    });
    await say("Mail, calendar, chat and meetings in one place, with the company's data as context", 4500);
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
