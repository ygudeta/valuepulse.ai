import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";

interface ExplorerDashboard {
    query: VPTypeExplorer.Query;
    isActive?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const ExplorerDashboard: m.ClosureComponent<ExplorerDashboard> = () => {
    return {
        view: ({ attrs: { isActive } }) => {
            return (
                <div class="ExplorerDashboard" data-workbench-active={isActive}>
                    <div class="vp:sh-empty-notice">
                        <i class={$A.icons.repository.dashboard} />
                        <span>{$L.l058}</span>
                    </div>
                </div>
            );
        },
    };
};
