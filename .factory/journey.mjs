// W2 agent audit: an admin creates an agent, the agent acts with its own /oauth/token credentials, and the admin reads
// what it did in the Audit log and on the agent's profile. Secrets are blurred on screen. Test data is "factory-test".
import fs from "fs";

const API = process.env.SLOT_API || "http://localhost:5530";
const CHANNEL = { id: "92bc12c1-c406-4ed7-96ae-cf9d180ebc3c", name: "factory-test-channel-qa2" };
const TABLE = "yD-4wg59oo1NmEyrbrO2tnLcBpXh4zgCkHC6-6ohOw8"; // superhero.superhero, a PostgreSQL demo connection
const ROLE = "26"; // Agent · Engineering
// a name per run: an agent left by a stopped run must never be picked instead of this one
const NAME = `factory-test Scribe ${Date.now().toString(36)} (AI agent)`;
const DOC = "factory-test Scribe notes";
const MARKER = "factory-test-querytext";

const check = (ok, what) => { if (!ok) throw new Error("check failed: " + what); };

export default async ({ page, step, shot, web }) => {
    const hideSecrets = () => page.addStyleTag({ content: "[data-secret-value],[data-secret-once] pre{filter:blur(7px)!important}" });
    const rows = () => page.locator("[data-audit-row]");
    const settle = () => page.waitForTimeout(1500);

    await step("The admin creates an AI agent with an agent role");
    await page.goto(web + "/access/integrations");
    await page.locator("[data-integrations] tbody tr").first().waitFor();
    await hideSecrets();
    await page.getByRole("button", { name: "New integration" }).click();
    const form = page.locator("[data-integration-form]");
    await form.locator("input").nth(0).fill(NAME);
    await form.locator("input").nth(1).fill("factory-test agent for the audit journey");
    await form.locator("select").selectOption(ROLE);
    await form.locator("button[type=submit]").click();
    const once = page.locator("[data-secret-once]");
    await once.waitFor();
    const clientId = (await once.locator("dd code").first().innerText()).trim();
    const secret = (await once.locator("[data-secret-value]").innerText()).trim();
    await shot("agent-created");

    await step("The agent signs in with its own credentials and works: two messages, a document, a query, one refused change");
    const tokenRes = await fetch(API + "/oauth/token", { method: "POST", body: new URLSearchParams({ grant_type: "client_credentials", client_id: clientId, client_secret: secret }) });
    check(tokenRes.ok, "agent token " + tokenRes.status);
    const token = (await tokenRes.json()).access_token;
    const agent = async (method, url, body, headers = {}) => {
        const r = await fetch(API + url, { method, headers: { authorization: "Bearer " + token, ...(body ? { "content-type": "application/json" } : {}), ...headers }, body: body ? JSON.stringify(body) : undefined });
        const text = await r.text();
        console.error("agent", method, url.slice(0, 60), r.status, r.ok ? "" : text.slice(0, 200));
        let json; try { json = JSON.parse(text); } catch {}
        return { status: r.status, json };
    };
    const messages = [];
    for (const n of [1, 2]) {
        // the second one sends headers too long for the log's columns, against the real database: it must still be recorded
        const hostile = n === 2 ? { "x-forwarded-for": "not-an-address-".repeat(20), "user-agent": "factory-test ".repeat(60) } : {};
        const r = await agent("POST", `/collab/chat/channels/${CHANNEL.id}/messages`, { body: `factory-test note ${n} from Scribe` }, hostile);
        check(r.status === 200, "message " + n);
        messages.push(r.json?.id);
    }
    const doc = await agent("POST", "/workiq/files/new", { kind: "document", name: DOC });
    check(doc.status === 200, "document");
    const query = await agent("POST", `/repository/${TABLE}/query`, { input: `select '${MARKER}' as marker` });
    check(query.status === 200, "query");
    console.error("QUERY RESPONSE", JSON.stringify(query.json).slice(0, 300));
    const refused = await agent("POST", "/access/integrations", { name: "factory-test must-not-exist", roleId: Number(ROLE) });
    check(refused.status === 403, "refusal " + refused.status);
    check((await agent("GET", "/audit/log")).status === 403, "an agent cannot read the audit log");

    await step("Audit log: one click on Agents");
    await page.goto(web + "/access/audit");
    await rows().first().waitFor();
    await page.locator("[data-audit-agents]").click();
    await settle();
    check((await rows().count()) > 0 && (await page.locator('[data-audit-row]:not([data-actor-type="agent"])').count()) === 0, "only agent rows");
    await shot("agents-only");

    await step("Pick the agent: what it did, on what, the result and when");
    const select = page.locator("[data-audit-person]");
    const agentId = await select.locator("option", { hasText: NAME }).last().getAttribute("value");
    await select.selectOption(agentId);
    await settle();
    const texts = await rows().allInnerTexts();
    const count = (re) => texts.filter((t) => re.test(t)).length;
    check(count(new RegExp("Posted a message in #" + CHANNEL.name)) === 2, "two message rows: " + texts.join(" | "));
    check(count(new RegExp("Created the file “" + DOC)) === 1, "one document row");
    check(count(/query\.run/) === 1 && count(/Ran a query/) === 1, "one row for the query: " + texts.join(" | "));
    check(count(/repositoryQuery/) === 0, "no second row for the table check");
    check(count(/Denied/) === 1, "one denied row");
    check(texts.every((t) => t.includes(NAME) && t.includes("Agent")), "name and badge on every row");
    check(!(await page.content()).includes(MARKER), "no query text on the page");
    await shot("agent-rows");
    await rows().filter({ hasText: "query.run" }).click();
    await page.waitForTimeout(800);
    const detail = await page.locator("[data-audit-detail]").innerText();
    check(!detail.includes("select"), "no query text in the detail");
    check(detail.includes("table " + TABLE), "the query row names the table it read: " + detail);
    await shot("query-detail");

    await step("The address keeps both filters: reload");
    await page.reload();
    await rows().first().waitFor();
    await settle();
    check(page.url().includes("actor=agent") && page.url().includes("who=" + agentId), "filters in the address " + page.url());
    check((await rows().count()) === texts.length, "same rows after reload");
    check((await page.locator("[data-audit-person]").inputValue()) === agentId, "agent still picked");
    await shot("after-reload");

    await step("A mistyped actor in the address is ignored; the API refuses it");
    const unknown = await page.evaluate(async () => (await fetch("/local-api/audit/log?Actor=agents")).status);
    check(unknown === 400, "unknown actor " + unknown);
    await page.goto(web + "/access/audit?actor=agents&who=" + agentId);
    await rows().first().waitFor();
    await settle();
    check((await rows().count()) === texts.length, "the agent's rows, no error");
    await shot("mistyped-address");
    await page.goto(web + "/access/audit?actor=agent&who=" + agentId);
    await rows().first().waitFor();
    await settle();

    await step("Refused attempts can be filtered");
    const outcome = page.locator('[data-audit-filters] select').filter({ has: page.locator('option[value="denied"]') });
    await outcome.selectOption("denied");
    await settle();
    check((await rows().count()) === 1, "one denied");
    await shot("denied");
    await outcome.selectOption("");
    await settle();

    await step("Export CSV follows the agent filter");
    const [download] = await Promise.all([page.waitForEvent("download"), page.locator("[data-audit-csv]").click()]);
    const csv = fs.readFileSync(await download.path(), "utf8").trim().split("\n").slice(1);
    check(csv.length === texts.length && csv.every((l) => l.includes(NAME) && l.includes('"agent"') && /,(allowed|denied|failed),/.test(l)), "CSV rows: " + csv.length);
    check(!csv.join().includes(MARKER), "no query text in CSV");

    await step("The agent's profile has its activity timeline");
    await page.goto(web + "/access/integrations");
    const row = page.locator(`[data-integration="${agentId}"]`);
    await row.waitFor();
    await row.click();
    const activity = page.locator("[data-agent-activity]");
    await activity.locator("li").first().waitFor();
    const lines = await activity.locator("li").allInnerTexts();
    for (const want of ["Posted a message", "Created the file", "Ran a query"]) check(lines.some((l) => l.includes(want) && l.includes("Allowed")), "activity: " + want);
    await activity.scrollIntoViewIfNeeded();
    await shot("activity");

    await step("Open in Audit log lands on the log filtered to this agent");
    await activity.getByRole("button", { name: "Open in Audit log" }).click();
    await rows().first().waitFor();
    await settle();
    check(page.url().includes("who=" + agentId), "linked view");
    check((await page.locator("[data-audit-person]").inputValue()) === agentId, "agent picked");
    await shot("from-profile");

    await step("The agent saves two queries and deletes both at once: the log names each one");
    const saved = [];
    for (const letter of ["A", "B"]) {
        const r = await agent("POST", "/explorer", { name: `factory-test saved query ${letter}`, input: `select '${MARKER}' as marker`, source: { from: "connection", entity: "0" } }); // no source to inspect: this slot has no catalog graph
        check(r.status === 200, "saved query " + letter);
        saved.push(String(r.json.data.id));
    }
    const removed = await agent("DELETE", "/explorer", { queries: saved });
    check(removed.status === 204, "delete both " + removed.status);
    await page.reload();
    await rows().first().waitFor();
    await settle();
    const after = await rows().allInnerTexts();
    for (const letter of ["A", "B"])
        check(after.filter((t) => t.includes(`Deleted the saved query “factory-test saved query ${letter}”`)).length === 1, "one named delete row " + letter + ": " + after.slice(0, 8).join(" | "));
    check(!(await page.content()).includes(MARKER), "no query text after saving queries");
    await rows().filter({ hasText: "Deleted the saved query" }).first().scrollIntoViewIfNeeded();
    await shot("named-deletes");

    await step("Clean up: the agent removes its test data, the admin removes the agent");
    for (const id of messages) if (id) await agent("DELETE", `/collab/chat/messages/${id}`);
    if (doc.json?.id) {
        await agent("PATCH", `/workiq/files/${doc.json.id}`, { trashed: true });
        check((await agent("DELETE", `/workiq/files/${doc.json.id}`)).status === 200, "document removed");
    }
    await page.goto(web + "/access/integrations");
    await page.locator(`[data-integration="${agentId}"]`).click();
    page.once("dialog", (d) => d.accept());
    await page.locator("[data-integration-actions] .vp\\:btn-error").click();
    await page.locator(`[data-integration="${agentId}"]`).waitFor({ state: "detached" });
    await shot("cleaned-up");
};
