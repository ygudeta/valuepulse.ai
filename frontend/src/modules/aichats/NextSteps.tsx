import m from "mithril";
import { $L } from "@core/locales";
import { ResponseChunks } from "@modules/aichats/ResponseChunks";



type Kind = "drill" | "investigate" | "compare" | "trend";
const kinds: Record<Kind, { label: string; icon: string }> = {
    drill: { label: $L.l2853, icon: "vp:i-[hugeicons--hierarchy-square-02]" },
    investigate: { label: $L.l1618, icon: "vp:i-[hugeicons--search-visual]" },
    compare: { label: $L.l1352, icon: "vp:i-[hugeicons--balance-scale]" },
    trend: { label: $L.l1353, icon: "vp:i-[hugeicons--chart-line-data-01]" },
};

/** a card's kind: tagged by the suggestion tool, or guessed from its words (answers saved before the tags) */
const kindOf = (html: string): Kind => {
    const tagged = /data-step-kind='(\w+)'/.exec(html)?.[1] as Kind | undefined;
    if (tagged && tagged in kinds) return tagged;
    const t = html.replace(/<[^>]+>/g, " ").toLowerCase();
    return /trend|over time|by month|monthly|weekly/.test(t)
        ? "trend"
        : /compar| vs\.? |versus/.test(t)
          ? "compare"
          : /why|investigat|cause|low |high /.test(t)
            ? "investigate"
            : "drill";
};
const parts = (html: string) => {
    // a <template> parses inertly: no pictures load and no handlers run
    const div = document.createElement("template").content.appendChild(document.createElement("div"));
    div.innerHTML = html.replace(/<span data-step-kind[^>]*>.*?<\/span>/, "");
    const title = div.querySelector("b")?.textContent?.trim() ?? "",
        text = div.querySelector("p")?.textContent?.trim() ?? (div.textContent ?? "").replace(title, "").trim();
    return { title, text };
};
const plain = (html: string) => {
    const div = document.createElement("template").content.appendChild(document.createElement("div"));
    div.innerHTML = html;
    return (div.textContent ?? "").trim();
};

/**
 * Where to go after an answer, in one block: next steps (a drill-down, an investigation, a comparison or a trend,
 * each grounded in the result), filters that narrow this same answer, and related questions.
 */
export const NextSteps: m.Component<{ chunks: Array<any>; action?: VPTypeAIChats.ResponseAction }> = {
    view: ({ attrs: { chunks, action } }) => {
        const cards = chunks.filter((c) => c?.type == "cards"),
            buttons = chunks.filter((c) => c?.type == "buttons"),
            lists = chunks.filter((c) => c?.type == "list"),
            other = chunks.filter((c) => !["cards", "buttons", "list"].includes(c?.type)),
            steps = cards.flatMap((c) => c.data ?? []),
            filters = buttons.flatMap((c) => c.data ?? []),
            related = lists.flatMap((c) => c.data ?? []);
        if (!steps.length && !filters.length && !related.length) return m(ResponseChunks, { chunks, action });
        return (
            <section data-next-steps>
                <header>
                    <i class="vp:i-[hugeicons--ai-magic]" />
                    {$L.l2842}
                </header>
                {!!steps.length && (
                    <div data-next-cards>
                        {steps.map((s: any) => {
                            const k = kindOf(s.html ?? ""),
                                { title, text } = parts(s.html ?? "");
                            return (
                                <button type="button" data-kind={k} onclick={() => action?.(s.action ?? {})}>
                                    <span data-next-kind>
                                        <i class={kinds[k].icon} />
                                        {kinds[k].label}
                                    </span>
                                    <b>{title}</b>
                                    {text && <p>{text}</p>}
                                    <i data-next-go class="vp:i-[hugeicons--arrow-right-02]" />
                                </button>
                            );
                        })}
                    </div>
                )}
                {!!filters.length && (
                    <div data-next-row>
                        <span data-next-label>
                            <i class="vp:i-[hugeicons--filter-horizontal]" />
                            {$L.l2843}
                        </span>
                        {filters.map((f: any) => (
                            <button type="button" data-next-filter title={f.action?.prompt} onclick={() => action?.(f.action ?? {})}>
                                {plain(f.html ?? "")}
                            </button>
                        ))}
                    </div>
                )}
                {!!related.length && (
                    <div data-next-row data-next-related>
                        <span data-next-label>
                            <i class="vp:i-[hugeicons--bubble-chat-question]" />
                            {/* a list that names itself (for example "Did you mean this verified question?") keeps its own words */}
                            {lists.find((l) => typeof l?.title == "string" && l.title.trim())?.title ?? $L.l2844}
                        </span>
                        {related.map((r: any) => (
                            <button type="button" data-next-question onclick={() => action?.(r.action ?? {})}>
                                {plain(r.html ?? "")}
                                <i class="vp:i-[hugeicons--arrow-up-right-01]" />
                            </button>
                        ))}
                    </div>
                )}
                {!!other.length && m(ResponseChunks, { chunks: other, action })}
            </section>
        );
    },
};
