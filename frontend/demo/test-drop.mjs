// Ask PulseIQ a question, drop the network mid-answer, and check the saved answer opens anyway.
import { open } from "./harness.mjs";
const [tok, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, ctx, page } = await open({ base: BASE, tokenFile: tok, width: 1440, height: 810 });
const log = (...a) => console.log(new Date().toISOString().slice(11, 19), ...a);
await page.goto(BASE + "/", { waitUntil: "domcontentloaded" });
await page.waitForTimeout(5000);
await page.locator("textarea").first().fill("How many Airline 360 flights were delayed by more than 2 hours, and at which 3 airports most often?");
await page.keyboard.press("Enter");
log("asked");
await page.waitForTimeout(6000);
await ctx.setOffline(true);
log("offline");
await page.waitForTimeout(8000);
await ctx.setOffline(false);
log("online again");
const ok = await page.waitForFunction(() => {
    const t = document.querySelector(".ConversationList")?.textContent || "";
    return /ANSWER|Based on|Answer/.test(t) && t.length > 600;
}, null, { timeout: 300000, polling: 2000 }).then(() => true).catch(() => false);
log(ok ? "ANSWER SHOWN after the drop" : "no answer within 5 min");
console.log("url", page.url());
await page.screenshot({ path: out + "/drop.png" });
await ctx.close(); await browser.close(); process.exit(0);
