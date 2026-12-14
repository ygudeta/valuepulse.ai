import m from "mithril";
import { answerCard, api, itemHref, workQuestion } from "./cards";
import { WorkAnswer } from "./WorkAnswer";
import type { Item } from "./model";

/** Work in the WorkIQ search box: a question about work gets answer cards, other words the matching work items. */
export const WorkHits: m.ClosureComponent<{ q: string }> = () => {
    let question = false,
        items: Array<Item> = [];
    return {
        oninit: async ({ attrs: { q } }) => {
            question = await workQuestion(q);
            if (!question) items = await api<Array<Item>>(`/work-tracker/search?q=${encodeURIComponent(q)}`).catch(() => []);
            m.redraw();
        },
        view: ({ attrs: { q } }) =>
            question ? (
                <div data-work-hits onclick={(e: Event) => e.stopPropagation()}>
                    {m(WorkAnswer, { question: q })}
                </div>
            ) : items.length ? (
                <section class="WorkAnswer" data-work-hits aria-label="Work items" onclick={(e: Event) => e.stopPropagation()}>
                    <p data-answer-summary>Work</p>
                    <ul>{items.map((i) => answerCard(i, () => m.route.set(itemHref(i))))}</ul>
                </section>
            ) : null,
    };
};
