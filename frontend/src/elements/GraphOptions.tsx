import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FormRadios } from "@elements/FormRadios";
import type { GraphTools } from "@elements/GraphBoard";
import { FloatingPopper } from "@elements/FloatingPopper";

export interface GraphOptions {
    tools: GraphTools;
    title: string; //Export title
    board: {
        direction: string;
        curvature: number;
        gaps: {
            x: number;
            y: number;
        };
    };
    className?: string;
    disabled?: boolean;
    firstNodeID?: string;
}

const renderBoardRangeControl = (
    boardValue: number,
    rangeLabel: string,
    rangeMin: string,
    rangeMax: string,
    rangeStep: string,
    valueScale: number,
    onRangeChange: (boardValue: number) => void,
) => (
    <div class="FormControl">
        <span>{rangeLabel}</span>
        <input
            type="range"
            class="vp:range vp:range-sm"
            value={boardValue * valueScale}
            min={rangeMin}
            max={rangeMax}
            step={rangeStep}
            oninput={(event: Event) => onRangeChange(+(event.target as HTMLInputElement).value / valueScale)}
        />
    </div>
);

export const GraphOptions: m.Component<GraphOptions> = {
    view: ({ attrs: { tools, board, title, disabled, firstNodeID, className = "" } }) => (
        <fieldset disabled={disabled} class={`vp:join ${className}`.trim()}>
            {/** Graph board options */}
            {m(FloatingPopper, {
                anchor: (
                    <button class="vp:btn vp:join-item vp:btn-square vp:cursor-default vp:text-xsx vp:btn-sm">
                        <i class={$A.icons.ui.lineage} />
                    </button>
                ),
                items: [
                    {
                        id: "tooltip",
                        mode: "tooltip",
                        content: $L.l061,
                    },
                    {
                        id: "options",
                        placement: "bottom-end",
                        arrow: true,
                        content: (
                            <div class="vp:grid vp:gap-4 vp:p-4 vp:text-sm vp:[&_input]:radio-sm vp:[&_span]:text-xsd! vp:[&_span]:opacity-70">
                                {/** Orientation */}
                                {m(FormRadios, {
                                    title: $L.l557,
                                    target: board,
                                    field: "direction",
                                    onChange: async (direction) => {
                                        board.direction = direction;
                                        await tools.draw(firstNodeID);
                                        await tools.fit();
                                    },
                                    options: [
                                        { id: "LR", name: $L.l559 },
                                        { id: "TB", name: $L.l558 },
                                    ],
                                })}
                                {/** Nodes-Gap */}
                                {renderBoardRangeControl(board.gaps.y, $L.l560, "15", "180", "15", 10, (nodesGap) => {
                                    board.gaps.y = nodesGap;
                                    tools.draw(firstNodeID);
                                })}
                                {/** Ranks-Gap */}
                                {renderBoardRangeControl(board.gaps.x, $L.l561, "20", "160", "20", 10, (ranksGap) => {
                                    board.gaps.x = ranksGap;
                                    tools.draw(firstNodeID);
                                })}
                                {/** Curvature */}
                                {renderBoardRangeControl(board.curvature, $L.l562, "0", "10", "1", 10, (curvature) => {
                                    board.curvature = curvature;
                                    tools.draw(firstNodeID);
                                })}
                            </div>
                        ),
                    },
                ],
            })}
            {/** Export to image */}
            {m(FloatingPopper, {
                options: { mode: "tooltip" },
                anchor: (
                    <button
                        class="vp:btn vp:join-item vp:btn-square vp:text-xsd vp:btn-sm"
                        onclick={(event: Event) =>
                            $U.export.image(
                                (event.target as HTMLButtonElement)
                                    .closest("article")
                                    ?.querySelector(".GraphBoard") as HTMLDivElement,
                                title,
                            )
                        }
                    >
                        <i class={$A.icons.ui.downloadImage} />
                    </button>
                ),
                content: $L.l563,
            })}
        </fieldset>
    ),
};
