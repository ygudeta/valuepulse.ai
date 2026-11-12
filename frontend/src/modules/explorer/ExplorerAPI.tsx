import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";

interface ExplorerAPI {
    query: VPTypeExplorer.Query;
    isActive?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const ExplorerAPI: m.ClosureComponent<ExplorerAPI> = () => {
    return {
        view: ({ attrs: { isActive } }) => {
            return (
                <div class="ExplorerAPI" data-workbench-active={isActive}>
                    <div class="vp:sh-empty-notice">
                        <i class={$A.icons.repository.api} />
                        <span>{$L.l059}</span>
                    </div>
                </div>
            );
        },
    };
};
