import m from "mithril";
import { $U } from "@core/utilities";
import { PageWrapper } from "@elements/PageWrapper";

type Schema = { properties?: Record<string, { type?: string | string[]; description?: string }>; required?: string[] };
type Tool = { name: string; description: string; inputSchema: Schema; module: string; access: "read" | "write"; new: boolean };
type Reference = {
    endpoint: string;
    rest: string;
    caps: { maxRows: number; maxKilobytes: number; maxDocumentKilobytes: number; maxMessageCharacters: number; callsPerMinute: number };
    errorCodes: Array<{ code: string; status: number }>;
    tools: Tool[];
};

const MEANING: Record<string, string> = {
    not_permitted: "The agent's role, or its access to that product, dashboard or file, does not allow this.",
    not_a_member: "Posting needs membership of the channel.",
    write_not_allowed: "Only one read-only SELECT is allowed; nothing was run.",
    not_found: "It does not exist, or it belongs to another company.",
    cap_exceeded: "The input is larger than the tool accepts.",
    rate_limited: "More than the calls-per-minute limit from this agent.",
    invalid_input: "A required argument is missing or malformed.",
    invalid_query: "The query uses something this tool does not allow.",
    unavailable: "The tool is not available on this server.",
};

const params = (t: Tool) => Object.entries(t.inputSchema?.properties ?? {}).map(([name, p]) => ({ name, type: [p.type].flat().join(" | "), text: p.description ?? "", required: !!t.inputSchema?.required?.includes(name) }));
const sample = (t: Tool) =>
    JSON.stringify(Object.fromEntries(params(t).filter((p) => p.required).map((p) => [p.name, p.type.startsWith("integer") ? 1 : `<${p.name}>`])));

/**
 * Developers → Agent tools: a short reference of the tool set an AI agent gets over MCP (POST /mcp) and REST
 * (/api/agent-tools), generated from the same catalogue the endpoint serves, so it cannot drift from what runs.
 */
export const AgentToolsReferencePage: m.ClosureComponent = () => {
    let ref: Reference | null = null,
        error = "";
    $U.http
        .query<any>({ url: "/api/agent-tools", background: true } as any)
        .then((r: any) => (ref = r?.data ?? r))
        .catch((e: any) => (error = e?.response?.message || "Could not load the reference."))
        .finally(() => m.redraw());
    return {
        view: () =>
            m(
                PageWrapper,
                { className: "AgentToolsReferencePage" },
                <article class="vp:mx-auto vp:grid vp:max-w-4xl vp:gap-6 vp:p-4" data-agent-tools-reference>
                    <header>
                        <h1 class="vp:text-2xl vp:font-semibold">Agent tools</h1>
                        <p>One set of tools for an AI agent, over MCP and REST. Every tool uses the same permission checks as the screens, with the agent's own role; every call is audited.</p>
                    </header>
                    {error && <p role="alert">{error}</p>}
                    {!error && !ref && <p>Loading…</p>}
                    {ref && [
                        <section aria-labelledby="ref-connect">
                            <h2 id="ref-connect" class="vp:text-xl vp:font-semibold">Connect</h2>
                            <ul class="vp:list-disc vp:pl-6">
                                <li>
                                    MCP: <code>POST {ref.endpoint}</code> (Streamable HTTP, JSON-RPC: <code>initialize</code>, <code>tools/list</code>, <code>tools/call</code>).
                                </li>
                                <li>
                                    REST: <code>GET /api/agent-tools</code> lists the tools; <code>POST /api/agent-tools/{"{name}"}</code> with the arguments as JSON calls one.
                                </li>
                                <li>
                                    Auth: <code>Authorization: Bearer &lt;agent API token&gt;</code>. Create the token for the agent under Access management → Agents.
                                </li>
                                <li>
                                    Caps: at most {ref.caps.maxRows} rows and {ref.caps.maxKilobytes} KB per query, {ref.caps.maxDocumentKilobytes} KB per document read,{" "}
                                    {ref.caps.maxMessageCharacters.toLocaleString()} characters per message, {ref.caps.callsPerMinute} calls a minute per agent. A cut result says so.
                                </li>
                            </ul>
                            <pre tabindex="0" class="vp:overflow-x-auto vp:rounded-box vp:bg-base-200 vp:p-3">
                                <code>{`curl -X POST $VALUEPULSE_URL/api/agent-tools/run_query \\\n  -H "Authorization: Bearer $AGENT_TOKEN" -H "Content-Type: application/json" \\\n  -d '{"product_id": 1, "sql": "SELECT region, SUM(revenue) FROM sales GROUP BY region"}'`}</code>
                            </pre>
                        </section>,
                        <section aria-labelledby="ref-errors">
                            <h2 id="ref-errors" class="vp:text-xl vp:font-semibold">Errors</h2>
                            <p>A refused call returns <code>isError</code> over MCP, or the HTTP status below over REST, with <code>{`{ "error": "<one plain sentence>", "code": "<code>" }`}</code>. Every refusal is audited with its code.</p>
                            <table class="vp:table vp:table-sm">
                                <caption class="vp:sr-only">Error codes</caption>
                                <thead>
                                    <tr><th scope="col">Code</th><th scope="col">HTTP</th><th scope="col">Meaning</th></tr>
                                </thead>
                                <tbody>
                                    {ref.errorCodes.map((c) => (
                                        <tr><th scope="row"><code>{c.code}</code></th><td>{c.status}</td><td>{MEANING[c.code] ?? ""}</td></tr>
                                    ))}
                                </tbody>
                            </table>
                        </section>,
                        <section aria-labelledby="ref-tools">
                            <h2 id="ref-tools" class="vp:text-xl vp:font-semibold">Tools</h2>
                            {ref.tools.map((t) => (
                                <section class="vp:border-t vp:border-base-300 vp:py-3" aria-labelledby={`tool-${t.name}`} data-tool={t.name}>
                                    <h3 id={`tool-${t.name}`} class="vp:text-lg vp:font-semibold"><code>{t.name}</code></h3>
                                    <p><small>{t.module} · {t.access == "write" ? "write" : "read-only"}</small></p>
                                    <p>{t.description}</p>
                                    {params(t).length > 0 && (
                                        <table class="vp:table vp:table-sm">
                                            <caption class="vp:sr-only">Arguments of {t.name}</caption>
                                            <thead>
                                                <tr><th scope="col">Argument</th><th scope="col">Type</th><th scope="col">Required</th><th scope="col">Description</th></tr>
                                            </thead>
                                            <tbody>
                                                {params(t).map((p) => (
                                                    <tr><th scope="row"><code>{p.name}</code></th><td>{p.type}</td><td>{p.required ? "yes" : "no"}</td><td>{p.text}</td></tr>
                                                ))}
                                            </tbody>
                                        </table>
                                    )}
                                    {t.new && <p><small>Example: <code>{`curl -X POST $VALUEPULSE_URL/api/agent-tools/${t.name} -H "Authorization: Bearer $AGENT_TOKEN" -H "Content-Type: application/json" -d '${sample(t)}'`}</code></small></p>}
                                </section>
                            ))}
                        </section>,
                    ]}
                </article>,
            ),
    };
};
