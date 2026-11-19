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
    auth: "google" | "microsoft" | "mcp-oauth" | "mcp-token" | "custom";
    tokenHelp?: string;
    available: boolean;
};
export type ConnectedApp = {
    id: number;
    provider: string;
    name: string;
    account?: string;
    status: "connected" | "needs-auth" | "error";
    error?: string;
    serverUrl?: string;
    tools: number;
    lastUsed?: string;
};

export const connectorIcon: Record<string, string> = {
    gmail: "vp:i-[logos--google-gmail]",
    "google-drive": "vp:i-[logos--google-drive]",
    "google-calendar": "vp:i-[logos--google-calendar]",
    "microsoft-365": "vp:i-[logos--microsoft-icon]",
    atlassian: "vp:i-[logos--atlassian]",
    notion: "vp:i-[logos--notion-icon]",
    linear: "vp:i-[logos--linear-icon]",
    github: "vp:i-[logos--github-icon]",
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
    connect: async (key: string, extra: { serverUrl?: string; token?: string; name?: string } = {}) => {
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
 * custom MCP servers), with their state and one click to connect or disconnect. Everything is read-only.
 */
export const ConnectorsDialog: m.ClosureComponent<VPTypeApp.DialogAttributes & { focus?: string }> = ({ attrs }) => {
    let busy: string | null = null,
        tokenFor: string | null = attrs.focus == "github" ? "github" : null,
        token = "",
        custom = { name: "", url: "", token: "" },
        showCustom = attrs.focus == "custom";
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        run = async (key: string, extra?: { serverUrl?: string; token?: string; name?: string }) => {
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
            const groups = [...new Set(connectors.catalog.map((k) => k.group))];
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
                    {groups.map((g) => (
                        <section data-conn-group>
                            <h4>{g}</h4>
                            <ul>
                                {connectors.catalog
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
                                            <li data-conn-card data-on={on ? "" : undefined} data-off={!k.available ? "" : undefined}>
                                                <i data-conn-logo class={connectorIcon[k.key]} />
                                                <span data-conn-body>
                                                    <b>
                                                        {k.name}
                                                        {on && <em data-conn-state>{$L.l2024}</em>}
                                                        {mine.some((c) => c.status == "needs-auth") && <em data-conn-state data-warn>{$L.l2884}</em>}
                                                    </b>
                                                    <small>{on ? `${on.account ?? $L.l2024} · ${on.tools} ${on.tools == 1 ? "tool" : $L.l2878}` : k.description}</small>
                                                    {!k.available && <small data-conn-error>{$L.l2885}</small>}
                                                    {mine.find((c) => c.error)?.error && <small data-conn-error>{mine.find((c) => c.error)!.error}</small>}
                                                    {tokenFor == k.key && (
                                                        <form data-conn-form onsubmit={(e: Event) => (e.preventDefault(), run(k.key, { token }))}>
                                                            <small>{k.tokenHelp}</small>
                                                            <input class="vp:input vp:input-sm" type="password" required placeholder={$L.l2886} value={token} oninput={(e: any) => (token = e.target.value)} />
                                                            <button class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy == k.key}>
                                                                {busy == k.key ? $L.l2882 : $L.l2887}
                                                            </button>
                                                        </form>
                                                    )}
                                                </span>
                                                {on ? (
                                                    <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" onclick={() => connectors.remove(on.id)}>
                                                        {$L.l2879}
                                                    </button>
                                                ) : (
                                                    tokenFor != k.key && (
                                                        <button
                                                            type="button"
                                                            class="vp:btn vp:btn-xs vp:btn-outline"
                                                            disabled={!k.available || busy == k.key}
                                                            onclick={() => (k.auth == "mcp-token" ? (tokenFor = k.key) : run(k.key))}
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
