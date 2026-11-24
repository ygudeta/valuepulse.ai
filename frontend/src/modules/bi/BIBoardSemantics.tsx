import m from "mithril";
import { semanticGroup, semanticOptions } from "@modules/bi/BIBoardPages";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FormSelect } from "@elements/FormSelect";
import { SemanticView } from "@elements/SemanticView";

interface BIBoardSemantics {
    board: VPTypeBI.BoardFull;
}

export const BIBoardSemantics: m.ClosureComponent<BIBoardSemantics> = ({ attrs: { board } }) => {
    board._temp || (board._temp = { semantic: board.semantics?.[0].id });
    const props = { small: true, blur: false };
    return {
        view: () => {
            let semantics = board.semantics?.find(({ id }) => id == board._temp.semantic);
            if (!semantics) {
                semantics = board.semantics?.[0];
                board._temp.semantic = semantics?.id;
            }
            return board.semantics?.length ? (
                <div class="vp:flex vp:max-h-148! vp:max-w-196 vp:flex-col">
                    <div class="vp:join vp:w-full vp:px-5 vp:pt-5 vp:pb-2 vp:[&_select]:select-sm">
                        {m(FormSelect, {
                            target: board._temp,
                            field: "semantic",
                            options: semanticOptions(board.semantics),
                            group: semanticGroup,
                            className: "vp:grow vp:border-r",
                        })}
                        <button
                            class="vp:join-item vp:btn vp:btn-sm"
                            onclick={(event: Event) =>
                                $U.export.print(
                                    (event.target as HTMLElement).parentElement?.nextElementSibling?.querySelector(
                                        "[data-semantics-rendered]",
                                    ),
                                    `dashboard_semantics_${board.name}:${semantics?.name || ""}`,
                                )
                            }
                        >
                            <i class={$A.icons.ui.printer} />
                            {$L.l503}
                        </button>
                    </div>
                    <div class="vp:grow vp:overflow-auto vp:bg-base-100/70">
                        <div class="vp:px-5 vp:pb-7 vp:text-sm" data-semantics-rendered>
                            {/** Measures */}
                            {m(SemanticView, { ...props, list: semantics?.measures, title: $L.l443 })}
                            {/** Dimensions */}
                            {m(SemanticView, { ...props, list: semantics?.dimensions, title: $L.l442 })}
                            {/** Columns */}
                            {m(SemanticView, { ...props, list: semantics?.columns, title: $L.l147 })}
                            {/** Relationships */}
                            {m(SemanticView, { ...props, list: semantics?.relationships, title: $L.l444 })}
                        </div>
                    </div>
                </div>
            ) : (
                <div>
                    <div class="vp:sh-empty-notice vp:scale-90 vp:p-4">
                        <i class={$A.icons.repository.schema} />
                        <span>{$L.l621}</span>
                    </div>
                </div>
            );
        },
    };
};
