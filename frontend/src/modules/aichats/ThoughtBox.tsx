import m from "mithril";
import { modelHtml } from "@core/html";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { OntologyPathGraph } from "@modules/aichats/OntologyPathGraph";

interface ThoughtSteps {
    thinking?: boolean;
    steps?: Array<VPTypeAIChats.Step>;
    isDecimal?: boolean;
    isNested?: boolean;
    isParentLast?: boolean;
}

const ThoughtSteps: m.Component<ThoughtSteps> = {
    view: ({ attrs: { thinking, steps, isDecimal, isParentLast, isNested } }) =>
        !!steps?.length && (
            <ul data-thought-steps>
                {steps.map(({ title, flag, html, items, style, graph }, index) => {
                    const isLastInGroup = steps.length == index + 1,
                        isSelfLastInLast = isLastInGroup && (isParentLast || isNested === undefined);
                    return (
                        <li>
                            {thinking ? (
                                <i
                                    class={
                                        isSelfLastInLast
                                            ? /** Active */
                                              $A.safe.icon("steps", flag, $A.icons.ui.spinnerRing)
                                            : /** Done */
                                              `${$A.icons.ui.checkCircle} vp:text-success`
                                    }
                                />
                            ) : isDecimal ? (
                                <b>{`${index + 1}.`}</b>
                            ) : (
                                <b class="vp:scale-150">{"\u2022"}</b>
                            )}
                            <div>
                                {title && <b>{title}</b>}
                                {/* while thinking, a finished step folds to one line: the current step carries the detail */}
                                {html && (
                                    <div
                                        class="vp:sh-prose"
                                        data-step-folded={thinking && !isSelfLastInLast && isNested === undefined}
                                    >
                                        {m.trust(modelHtml(html))}
                                    </div>
                                )}
                                {/* the ontology path the answer uses: stays open (it is what the step is about) */}
                                {graph?.nodes?.length ? m(OntologyPathGraph, { graph }) : null}
                                {/** Recursive steps */}
                                {m(ThoughtSteps, {
                                    steps: items,
                                    thinking,
                                    isDecimal: style == "decimal",
                                    isNested: isLastInGroup,
                                    isParentLast: isSelfLastInLast,
                                })}
                            </div>
                        </li>
                    );
                })}
            </ul>
        ),
};

interface ThoughtBox {
    thinking?: boolean;
    thought?: VPTypeAIChats.Thought;
}

/** Steps that arrive together (schema, definitions, ontology and rules are read in a few milliseconds) are shown one
 * after another, so each can be read as it happens instead of a block appearing at once. */
const STEP_PACE = 420;

export const ThoughtBox: m.ClosureComponent<ThoughtBox> = () => {
    // open while thinking (people see what PulseIQ is doing), folded to one line when done; a click decides after that
    let toggled: boolean | null = null,
        shown = 0,
        timer: ReturnType<typeof setTimeout> | undefined;
    const pace = (total: number) => {
        if (timer || shown >= total) return;
        timer = setTimeout(() => {
            timer = undefined;
            shown++;
            m.redraw();
        }, shown == 0 ? 0 : STEP_PACE);
    };
    return {
        onremove: () => timer && clearTimeout(timer),
        view: ({ attrs: { thinking, thought: full } }) => {
            const all = full?.steps ?? [];
            // a finished answer shows every step; while thinking they are revealed at a reading pace
            if (!thinking) shown = all.length;
            else pace(all.length);
            const thought = full && { ...full, steps: thinking ? all.slice(0, Math.max(1, shown)) : all };
            const thinkingTitle = thinking && thought?.steps?.at(-1)?.title;
            const expanded = toggled ?? !!thinking;
            const count = thought?.steps?.length ?? 0;
            return (
                <div class="ThoughtBox" data-thinking-active={thinking}>
                    {m(FloatingPopper, {
                        options: { mode: "tooltip" },
                        anchor: (
                            <button onclick={() => (toggled = !expanded)}>
                                <i class={`${$A.icons.ui.brainCircuit} ${thinking ? "vp:animate-pulse" : ""}`.trim()} />
                                {thinkingTitle ? (
                                    <span class="vp:skeleton vp:skeleton-text">
                                        {$U.text.ellipsis(thinkingTitle, 40)}
                                    </span>
                                ) : (
                                    <span class="vp:sh-text-gradient-linear">
                                        {$L.l588}
                                        {count > 1 ? ` · ${count} ${$L.l2542}` : ""}
                                    </span>
                                )}
                                <i class={expanded ? $A.icons.ui.chevronDown : $A.icons.ui.chevronRight} />
                            </button>
                        ),
                        content: expanded ? $L.l489 : $L.l488,
                    })}
                    {expanded && m(ThoughtSteps, { steps: thought?.steps, thinking })}
                </div>
            );
        },
    };
};
