import m from "mithril";
import { $U } from "@core/utilities";

/**
 * "Where is my request?" next to a chat message, comment, meeting or sent mail that asked an AI agent:
 * Queued, Working, Done, Failed: reason, Paused by an admin, or that the agent is not a member.
 * The server only answers for items the reader can see. Items on screen are asked for together and refreshed.
 */
type Kind = "chat" | "comment" | "meeting" | "mail";
type Receipt = { agent?: string; state: string; text: string };

const shown = new Map<Kind, Map<string, number>>();
const found = new Map<string, Array<Receipt>>();
let timer = 0,
    soon = 0;

const refresh = async () => {
    for (const [kind, refs] of shown) {
        const all = [...refs.keys()];
        for (let i = 0; i < all.length; i += 100) {
            const part = all.slice(i, i + 100);
            try {
                const r = await ($U.http.query<any>({
                    url: `/agent/receipts?kind=${kind}&refs=${encodeURIComponent(part.join(","))}`,
                    method: "GET",
                    background: true,
                } as any) as Promise<Record<string, Array<Receipt>>>);
                for (const ref of part) found.set(`${kind}:${ref}`, r?.[ref] ?? []);
            } catch {
                // a chip that cannot be loaded is left out; the message itself is unaffected
            }
        }
    }
    m.redraw();
};

const watch = (kind: Kind, ref: string, by: 1 | -1) => {
    const refs = shown.get(kind) ?? new Map<string, number>();
    shown.set(kind, refs);
    const n = (refs.get(ref) ?? 0) + by;
    if (n > 0) refs.set(ref, n);
    else refs.delete(ref);
    const any = [...shown.values()].some((x) => x.size > 0);
    if (any && !timer) timer = window.setInterval(refresh, 5000);
    if (!any && timer) {
        window.clearInterval(timer);
        timer = 0;
    }
    if (by > 0 && !soon) soon = window.setTimeout(() => ((soon = 0), refresh()), 50);
};

export const AgentReceipts: m.ClosureComponent<{ kind: Kind; refId: string }> = () => {
    let kind: Kind, ref: string;
    return {
        oninit: ({ attrs }) => {
            kind = attrs.kind;
            ref = attrs.refId;
            if (ref) watch(kind, ref, 1);
        },
        onbeforeupdate: ({ attrs }) => {
            if (attrs.refId !== ref) {
                if (ref) watch(kind, ref, -1);
                ref = attrs.refId;
                if (ref) watch(kind, ref, 1);
            }
            return true;
        },
        onremove: () => {
            if (ref) watch(kind, ref, -1);
        },
        view: () => {
            const list = found.get(`${kind}:${ref}`);
            if (!list?.length) return null;
            return (
                <div data-agent-receipts class="vp:flex vp:flex-wrap vp:gap-1" role="status">
                    {list.map((r) => (
                        <span data-state={r.state} title={`${r.agent}: ${r.text}`}class="vp:badge vp:badge-outline vp:badge-sm vp:h-auto vp:whitespace-normal">
                            {r.agent}: {r.text}
                        </span>
                    ))}
                </div>
            );
        },
    };
};
