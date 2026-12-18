import m from "mithril";
import { answerCard, api, avatar, profileHref, timeZone } from "./cards";
import type { Answer, Item } from "./model";

/**
 * The answer to a question about work, as cards. Read when shown, as whoever is looking, so it only ever holds what
 * that person may see. `onanswer(false)` tells the caller the question wasn't about work.
 */
export const WorkAnswer: m.ClosureComponent<{ question: string; onopen?: (i: Item) => void; onanswer?: (found: boolean) => void }> = () => {
    let answer: Answer | null = null,
        asked = "",
        state: "loading" | "ready" | "none" | "error" = "loading";

    const load = (question: string, done?: (found: boolean) => void) => {
        asked = question;
        state = "loading";
        api<{ answer: Answer | null }>(`/work-tracker/ask?q=${encodeURIComponent(question)}&timeZone=${encodeURIComponent(timeZone())}`)
            .then((r) => {
                if (question !== asked) return;
                answer = r.answer;
                state = answer ? "ready" : "none";
                done?.(!!answer);
            })
            .catch(() => question === asked && (state = "error"))
            .finally(() => m.redraw());
    };

    return {
        oninit: ({ attrs }) => load(attrs.question, attrs.onanswer),
        onbeforeupdate: ({ attrs }) => {
            if (attrs.question !== asked) load(attrs.question, attrs.onanswer);
            return true;
        },
        view: ({ attrs }) =>
            state === "none" ? null : (
                <section class="WorkAnswer" data-work-answer aria-live="polite">
                    {state === "loading" ? (
                        <p class="vp:h-16 vp:skeleton" aria-label="Looking at the work tracker" />
                    ) : state === "error" ? (
                        <p role="alert">The work tracker couldn't be read. Try again.</p>
                    ) : (
                        [
                            <p data-answer-summary>{answer!.summary}</p>,
                            answer!.groups.map((g) => (
                                <div data-answer-group={g.title}>
                                    <h4>
                                        {g.who ? (
                                            <a
                                                href={profileHref(g.who)}
                                                data-answer-profile
                                                onclick={(e: Event) => (e.preventDefault(), m.route.set(profileHref(g.who!)))}
                                            >
                                                {avatar(g.who)}
                                                <span>{g.who.name}</span>
                                            </a>
                                        ) : (
                                            <span>{g.title}</span>
                                        )}
                                        {g.who && g.title !== g.who.name && <span data-group-status>{g.title}</span>}
                                        <small>{g.items.length}</small>
                                    </h4>
                                    <ul>{g.items.map((i) => answerCard(i, attrs.onopen))}</ul>
                                </div>
                            )),
                            answer!.more > 0 && <p data-muted>{answer!.more} more on the board.</p>,
                            answer!.boardLink && (
                                <button type="button" class="vp:btn vp:btn-sm" data-show-on-board onclick={() => m.route.set(answer!.boardLink!)}>
                                    Show on board
                                </button>
                            ),
                        ]
                    )}
                </section>
            ),
    };
};
