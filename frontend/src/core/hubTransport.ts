import type { HubConnection } from "@microsoft/signalr";

/**
 * The transport a hub connection is using: a silent fallback to long polling is the usual cause of drops under load.
 * Told apart by the transport's fields, not its class name: a production build renames classes.
 */
export const hubTransport = (connection: HubConnection) => {
    const t = (connection as any)?.connection?.transport;
    if (!t) return "unknown";
    if ("_webSocketConstructor" in t) return "WebSockets";
    if ("_pollAbort" in t) return "LongPolling";
    if ("_accessToken" in t) return "ServerSentEvents";
    return "unknown";
};
