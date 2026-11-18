import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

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
                {steps.map(({ title, flag, html, items, style }, index) => {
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
                                {html && <div class="vp:sh-prose">{m.trust(html)}</div>}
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

export const ThoughtBox: m.ClosureComponent<ThoughtBox> = () => {
    // open while thinking (people see what PulseIQ is doing), folded to one line when done; a click decides after that
    let toggled: boolean | null = null;
    return {
        view: ({ attrs: { thinking, thought } }) => {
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
