// Journey (W10): switch an integration to AI agent, turn on triggers, ask it in chat, pause and resume.
// NOT YET RUN: it needs the AgentTriggers migration (see ruling-W10-migration.md).
// Needs an active integration whose name starts "factory-test"; create it in Access > Integrations first.
export default async ({ page, step, shot, web }) => {
    const name = "factory-test";
    await step("Open Access management → Integrations and the agent's page");
    await page.goto(web + "/access/integrations");
    await page.locator("tr[data-integration]", { hasText: name }).first().click();
    await page.locator("[data-agent-open]").click();
    await page.waitForSelector("[data-agent-page]");
    await shot("agent-page-off");

    await step("Switch on AI agent");
    const agentSwitch = page.locator("[data-agent-switch]");
    if (!(await agentSwitch.isChecked())) await agentSwitch.click();
    await page.getByRole("tab", { name: "Triggers" }).click();

    await step("Turn on mentions and direct messages");
    const mention = page.locator("[data-trigger=mention] input[type=checkbox]");
    if (!(await mention.isChecked())) await mention.click();
    await page.waitForFunction(() => document.querySelector("[data-trigger=mention] input")?.checked);
    await shot("triggers");

    await step("Pause the agent");
    await page.getByRole("button", { name: "Pause agent" }).click();
    await page.getByText("Paused by an admin. New requests are kept").waitFor();
    await shot("paused");

    await step("Send the agent a direct message");
    await page.goto(web + "/collab/chat");
    await page.getByTitle(/direct message/i).first().click();
    await page.locator("[data-people-pick] li", { hasText: name }).locator("input").check();
    await page.locator("[data-ask-actions] button").last().click();
    const box = page.locator("[data-chat-compose] textarea").first();
    await box.fill("factory-test: please summarise the week");
    await box.press("Enter");
    await page.locator("[data-agent-receipts]", { hasText: "Paused by an admin" }).waitFor({ timeout: 20000 });
    await shot("receipt-paused");

    await step("Resume and keep the request");
    await page.goBack();
    await page.goto(web + "/access/integrations");
    await page.locator("tr[data-integration]", { hasText: name }).first().click();
    await page.locator("[data-agent-open]").click();
    await page.getByRole("button", { name: "Resume…" }).click();
    await shot("resume-choice");
    await page.getByRole("button", { name: "Resume agent" }).click();
    await page.locator("[data-agent-row]").first().waitFor();
    await page.locator("[data-agent-row] button").first().click();
    await page.waitForSelector("[data-agent-event]");
    await shot("queue-and-event");
};
