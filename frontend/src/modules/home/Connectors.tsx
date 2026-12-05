import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";



export type ConnectorKind = {
    key: string;
    name: string;
    description: string;
    group: string;
    auth: "google" | "microsoft" | "mcp-oauth" | "mcp-token" | "mcp-app" | "custom";
    tokenHelp?: string;
    available: boolean;
    /** mcp-app: how to create the vendor app, and whether the company already configured one */
    appHelp?: string;
    appConfigured?: boolean;
    /** a server URL the person can change (Salesforce: their org's MCP server) */
    serverUrl?: string;
};
export type ConnectedApp = {
    id: number;
    provider: string;
    name: string;
    account?: string;
    status: "connected" | "needs-auth" | "error";
    error?: string;
    serverUrl?: string;
    /** Google permissions the person left unticked */
    missing?: Array<string>;
    tools: number;
    lastUsed?: string;
};

export const connectorIcon: Record<string, string> = {
    gmail: "vp:i-[logos--google-gmail]",
    "google-drive": "vp:i-[logos--google-drive]",
    "google-calendar": "vp:i-[logos--google-calendar]",
    "microsoft-365": "vp:i-[logos--microsoft-icon]",
    sharepoint: "vp:i-[logos--microsoft-onedrive]",
    teams: "vp:i-[logos--microsoft-teams]",
    outlook: "vp:i-[vscode-icons--file-type-outlook]",
    atlassian: "vp:i-[logos--atlassian]",
    notion: "vp:i-[logos--notion-icon]",
    linear: "vp:i-[logos--linear-icon]",
    github: "vp:i-[logos--github-icon]",
    "google-docs": "vp:i-[simple-icons--googledocs] vp:text-[#4285F4]",
    "google-sheets": "vp:i-[simple-icons--googlesheets] vp:text-[#0F9D58]",
    slack: "vp:i-[logos--slack-icon]",
    salesforce: "vp:i-[logos--salesforce]",
    hubspot: "vp:i-[simple-icons--hubspot] vp:text-[#FF7A59]",
    asana: "vp:i-[logos--asana-icon]",
    box: "vp:i-[simple-icons--box] vp:text-[#0061D5]",
    canva: "vp:i-[simple-icons--canva] vp:text-[#00C4CC]",
    figma: "vp:i-[logos--figma]",
    airtable: "vp:i-[logos--airtable]",
    monday: "vp:i-[logos--monday-icon]",
    clickup: "vp:i-[simple-icons--clickup] vp:text-[#7B68EE]",
    intercom: "vp:i-[logos--intercom-icon]",
    stripe: "vp:i-[simple-icons--stripe] vp:text-[#635BFF]",
    zapier: "vp:i-[logos--zapier-icon]",
    supabase: "vp:i-[logos--supabase-icon]",
    sentry: "vp:i-[logos--sentry-icon]",
    vercel: "vp:i-[logos--vercel-icon]",
    custom: "vp:i-[hugeicons--plug-socket]",
};

/** the person's connectors, shared by the chat input menu and the manage dialog */
export const connectors = {
    catalog: [] as Array<ConnectorKind>,
    connected: [] as Array<ConnectedApp>,
    loaded: false,
    load: async () => {
        const res: any = await $U.http.query({ url: "/connectors", background: true } as any).catch(() => null);
        if (res) {
            connectors.catalog = res.catalog ?? [];
            connectors.connected = res.connected ?? [];
            connectors.loaded = true;
            m.redraw();
        }
    },
    /** starts a connection: OAuth apps leave for their sign-in page and come back to /?connector=… */
    connect: async (key: string, extra: { serverUrl?: string; token?: string; name?: string; clientId?: string; clientSecret?: string } = {}) => {
        const res: any = await $U.http.query({
            url: `/connectors/${key}/connect`,
            method: "POST",
            body: { redirectBase: `${location.origin}${$V.api.endpoints.root}`, returnPath: "/", ...extra },
        } as any);
        if (res?.authorizeUrl) {
            window.location.href = res.authorizeUrl;
            return "redirect";
        }
        await connectors.load();
        return "connected";
    },
    remove: async (id: number) => {
        await $U.http.query({ url: `/connectors/${id}`, method: "DELETE" } as any);
        await connectors.load();
    },
};

/**
 * Manage connectors: every app PulseIQ can read for the person, grouped (Google Workspace, Microsoft 365, work tools,
 * custom MCP servers), with their state and one click to connect or disconnect. Tools that write run only when asked.
 */
export const ConnectorsDialog: m.ClosureComponent<VPTypeApp.DialogAttributes & { focus?: string }> = ({ attrs }) => {
    let busy: string | null = null,
        tokenFor: string | null = attrs.focus == "github" ? "github" : null,
        token = "",
        custom = { name: "", url: "", token: "" },
        showCustom = attrs.focus == "custom",
        /** the vendor app (Slack, Salesforce …) whose client ID and secret are being entered */
        appFor: string | null = null,
        app = { id: "", secret: "", url: "" },
        filter = "";
    const redirect = () => `${location.origin}${$V.api.endpoints.root}/connectors/oauth/callback`;
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        run = async (key: string, extra?: { serverUrl?: string; token?: string; name?: string; clientId?: string; clientSecret?: string }) => {
            busy = key;
            m.redraw();
            try {
                const r = await connectors.connect(key, extra);
                if (r == "connected") {
                    $U.toast.open({ type: "success", message: $L.l2024 });
                    tokenFor = null;
                    token = "";
                    showCustom = false;
                    custom = { name: "", url: "", token: "" };
                    appFor = null;
                    app = { id: "", secret: "", url: "" };
                }
            } catch (e: any) {
                $U.toast.open({ type: "error", message: e?.response?.message ?? e?.message ?? $L.l2875 });
            } finally {
                busy = null;
                m.redraw();
            }
        };
    dialog._screen.size = "medium";
    connectors.load();

    return {
        view: () => {
            const q = filter.trim().toLowerCase(),
                shown = connectors.catalog.filter((k) => !q || `${k.name} ${k.description} ${k.group}`.toLowerCase().includes(q)),
                groups = [...new Set(shown.map((k) => k.group))];
            return (
                <article class="ConnectorsDialog">
                    <header>
                        <span data-conn-icon>
                            <i class="vp:i-[hugeicons--plug-socket]" />
                        </span>
                        <div>
                            <h3>{$L.l2876}</h3>
                            <small>{$L.l2877}</small>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {!connectors.loaded && <p data-conn-loading>{$L.l2811}</p>}
                    {connectors.loaded && (
                        <label data-conn-search>
                            <i class="vp:i-[hugeicons--search-01]" />
                            <input placeholder={$L.l2941} value={filter} oninput={(e: any) => (filter = e.target.value)} />
                        </label>
                    )}
                    {groups.map((g) => (
                        <section data-conn-group>
                            <h4>{g}</h4>
                            <ul>
                                {shown
                                    .filter((k) => k.group == g)
                                    .map((k) => {
                                        const mine = connectors.connected.filter((c) => c.provider == k.key);
                                        const on = mine.find((c) => c.status == "connected");
                                        if (k.key == "custom")
                                            return [
                                                ...mine.map((c) => (
                                                    <li data-conn-card data-on={c.status == "connected" ? "" : undefined}>
                                                        <i data-conn-logo class={connectorIcon.custom} />
                                                        <span data-conn-body>
                                                            <b>{c.name}</b>
                                                            <small>
                                                                {c.serverUrl} · {c.tools} {$L.l2878}
                                                            </small>
                                                            {c.error && <small data-conn-error>{c.error}</small>}
                                                        </span>
                                                        <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" onclick={() => connectors.remove(c.id)}>
                                                            {$L.l2879}
                                                        </button>
                                                    </li>
                                                )),
                                                <li data-conn-card>
                                                    <i data-conn-logo class={connectorIcon.custom} />
                                                    <span data-conn-body>
                                                        <b>{k.name}</b>
                                                        <small>{k.description}</small>
                                                        {showCustom && (
                                                            <form
                                                                data-conn-form
                                                                onsubmit={(e: Event) => (e.preventDefault(), run("custom", { serverUrl: custom.url, name: custom.name, token: custom.token || undefined }))}
                                                            >
                                                                <input class="vp:input vp:input-sm" placeholder={$L.l2880} value={custom.name} oninput={(e: any) => (custom.name = e.target.value)} />
                                                                <input class="vp:input vp:input-sm" required placeholder="https://example.com/mcp" value={custom.url} oninput={(e: any) => (custom.url = e.target.value)} />
                                                                <input class="vp:input vp:input-sm" type="password" placeholder={$L.l2881} value={custom.token} oninput={(e: any) => (custom.token = e.target.value)} />
                                                                <button class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy == "custom"}>
                                                                    {busy == "custom" ? $L.l2882 : $L.l2883}
                                                                </button>
                                                            </form>
                                                        )}
                                                    </span>
                                                    {!showCustom && (
                                                        <button type="button" class="vp:btn vp:btn-xs vp:btn-outline" onclick={() => (showCustom = true)}>
                                                            {$L.l2256}
                                                        </button>
                                                    )}
                                                </li>,
                                            ];
                                        return (
                                            <li data-conn-card data-on={on ? "" : undefined} data-off={!k.available ? "" : undefined} data-wide={appFor == k.key || tokenFor == k.key ? "" : undefined}>
                                                <i data-conn-logo class={connectorIcon[k.key]} />
                                                <span data-conn-body>
                                                    <b>
                                                        {k.name}
                                                        {on && !on.missing?.length && <em data-conn-state>{$L.l2024}</em>}
                                                        {on && !!on.missing?.length && <em data-conn-state data-warn>{$L.l2951}</em>}
                                                        {mine.some((c) => c.status == "needs-auth") && <em data-conn-state data-warn>{$L.l2884}</em>}
                                                    </b>
                                                    <small>{on ? `${on.account ?? $L.l2024} · ${on.tools} ${on.tools == 1 ? "tool" : $L.l2878}` : k.description}</small>
                                                    {!k.available && <small data-conn-error>{$L.l2885}</small>}
                                                    {!!on?.missing?.length && (
                                                        <small data-conn-error>
                                                            {$L.l2952} {on.missing.join(` ${$L.l2953} `)}. {$L.l2954}
                                                        </small>
                                                    )}
                                                    {mine.find((c) => c.error)?.error && <small data-conn-error>{mine.find((c) => c.error)!.error}</small>}
                                                    {appFor == k.key && (
                                                        <form
                                                            data-conn-form
                                                            onsubmit={(e: Event) => (e.preventDefault(), run(k.key, { clientId: app.id, clientSecret: app.secret || undefined, serverUrl: app.url || undefined }))}
                                                        >
                                                            <small>{k.appHelp}</small>
                                                            <span data-conn-redirect>
                                                                <small>{$L.l2942}</small>
                                                                <code>{redirect()}</code>
                                                                <button
                                                                    type="button"
                                                                    class="vp:btn vp:btn-xs vp:btn-ghost"
                                                                    onclick={() => navigator.clipboard?.writeText(redirect()).then(() => $U.toast.open({ type: "success", message: $L.l2495 }))}
                                                                >
                                                                    <i class="vp:i-[hugeicons--copy-01]" />
                                                                </button>
                                                            </span>
                                                            {k.serverUrl && (
                                                                <input class="vp:input vp:input-sm" placeholder={k.serverUrl} value={app.url} oninput={(e: any) => (app.url = e.target.value)} />
                                                            )}
                                                            <input class="vp:input vp:input-sm" required placeholder={$L.l2943} value={app.id} oninput={(e: any) => (app.id = e.target.value)} />
                                                            <input class="vp:input vp:input-sm" type="password" placeholder={$L.l2944} value={app.secret} oninput={(e: any) => (app.secret = e.target.value)} />
                                                            {/** a way back out of the expanded set-up card */}
                                                            <span class="vp:flex vp:gap-2">
                                                                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (appFor = null)}>
                                                                    {$L.l080}
                                                                </button>
                                                                <button class="vp:btn vp:btn-sm vp:btn-primary vp:flex-1" disabled={busy == k.key}>
                                                                    {busy == k.key ? $L.l2882 : $L.l2887}
                                                                </button>
                                                            </span>
                                                        </form>
                                                    )}
                                                    {tokenFor == k.key && (
                                                        <form data-conn-form onsubmit={(e: Event) => (e.preventDefault(), run(k.key, { token }))}>
                                                            <small>{k.tokenHelp}</small>
                                                            <input class="vp:input vp:input-sm" type="password" required placeholder={$L.l2886} value={token} oninput={(e: any) => (token = e.target.value)} />
                                                            <span class="vp:flex vp:gap-2">
                                                                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => ((tokenFor = null), (token = ""))}>
                                                                    {$L.l080}
                                                                </button>
                                                                <button class="vp:btn vp:btn-sm vp:btn-primary vp:flex-1" disabled={busy == k.key}>
                                                                    {busy == k.key ? $L.l2882 : $L.l2887}
                                                                </button>
                                                            </span>
                                                        </form>
                                                    )}
                                                </span>
                                                {on ? (
                                                    <span data-conn-actions>
                                                        {(k.auth == "google" || k.auth == "microsoft") && (
                                                            // a Google app asks again for its access (e.g. Drive's new permission to save files)
                                                            <button
                                                                type="button"
                                                                class="vp:btn vp:btn-xs vp:btn-ghost vp:btn-square"
                                                                title={$L.l2945}
                                                                aria-label={$L.l2945}
                                                                disabled={busy == k.key}
                                                                onclick={() => run(k.key)}
                                                            >
                                                                <i class={busy == k.key ? "vp:i-[svg-spinners--ring-resize]" : "vp:i-[hugeicons--refresh]"} />
                                                            </button>
                                                        )}
                                                        <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" onclick={() => connectors.remove(on.id)}>
                                                            {$L.l2879}
                                                        </button>
                                                    </span>
                                                ) : (
                                                    tokenFor != k.key &&
                                                    appFor != k.key && (
                                                        <button
                                                            type="button"
                                                            class="vp:btn vp:btn-xs vp:btn-outline"
                                                            disabled={!k.available || busy == k.key}
                                                            onclick={() =>
                                                                k.auth == "mcp-token"
                                                                    ? (tokenFor = k.key)
                                                                    : k.auth == "mcp-app" && !k.appConfigured
                                                                      ? ((appFor = k.key), (app = { id: "", secret: "", url: k.serverUrl ?? "" }))
                                                                      : run(k.key)
                                                            }
                                                        >
                                                            {busy == k.key ? $L.l2888 : mine.length ? $L.l2889 : $L.l2887}
                                                        </button>
                                                    )
                                                )}
                                            </li>
                                        );
                                    })}
                            </ul>
                        </section>
                    ))}
                </article>
            );
        },
    };
};
