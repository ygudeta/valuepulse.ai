import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { NoData } from "@elements/NoData";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { RepositoriesTree } from "@modules/repositories/RepositoriesTree";

function countNestedRepositories(repositories?: Array<VPTypeRepositories.RepositoryCompound>) {
    let count = 0;
    if (repositories) {
        for (const item of repositories) {
            count++;
            if ($U.data.isTabular(item)) continue;
            count += countNestedRepositories(item.items);
        }
    }
    return count;
}

interface ConnectionRepository {
    entity: VPTypeConnections.ConnectionLight;
    state: VPTypeApp.ArchetypeState<VPTypeRepositories.RepositoryCompound, true>;
    dialog: VPTypeApp.DialogAttributes;
}

export const ConnectionRepository: m.ClosureComponent<ConnectionRepository> = ({ attrs }) => {
    const { state } = attrs;
    state.touched || state.get();
    return {
        view: () => {
            const repository = state.data;
            return !state.touched ? (
                m(SkeletonRecord)
            ) : !repository ? (
                m(NoData, { state })
            ) : (
                <div class="vp:sh-record-grid">
                    <div class="vp:flex vp:justify-between vp:gap-2">
                        <small class="vp:opacity-60">{$L.l497}</small>
                        <span class="vp:badge vp:badge-soft vp:badge-sm vp:badge-success">
                            {countNestedRepositories(state.data)}
                        </span>
                    </div>
                    {m(RepositoriesTree, {
                        state,
                        className: "vp:[&_[data-items-wrapper]]:px-0! vp:[&_[data-items-wrapper]]:-mx-1.5",
                    })}
                </div>
            );
        },
    };
};
