import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityPick } from "@elements/EntityPick";
import { ListSplice } from "@elements/ListSplice";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";
import { SkeletonProfiles } from "@elements/SkeletonProfiles";
import { RepositoryPick } from "@modules/repositories/RepositoryPick";

interface BIBoardSources {
    board: VPTypeBI.BoardFull;
    loading: boolean;
    getAndSetSemantics: () => void;
}

export const BIBoardSources: m.ClosureComponent<BIBoardSources> = () => {
    let closeAddSource = () => {};
    const stores = { products: {}, connections: {}, queries: {} };
    return {
        view: ({ attrs: { board, loading, getAndSetSemantics } }) => {
            const addSourceOptions = $U.menuOptions([
                [
                    /** Product */
                    !$U.auth.can($A.permissions.productsList, $A.scopes.products) ? undefined : (
                        <li>
                            {m(EntityPick, {
                                arrow: true,
                                store: stores.products,
                                placement: "right",
                                path: $V.api.endpoints.products.collection,
                                from: "product",
                                anchor: (
                                    <button class="vp:sh-menu-arrow">
                                        <i class={$A.icons.ui.block} />
                                        {$L.l175}
                                    </button>
                                ),
                                disable: (product) => !!board.sources?.some(({ entity }) => entity.id == product.id),
                                profiles: {
                                    floating: {
                                        onclick: (product) => {
                                            board.sources?.push({
                                                from: "product",
                                                entity: product,
                                            });
                                            getAndSetSemantics();
                                            closeAddSource();
                                        },
                                    },
                                },
                            })}
                        </li>
                    ),
                    /** Repository */
                    !$U.auth.can($A.permissions.connectionsList, $A.scopes.connections) ? undefined : (
                        <li>
                            {m(RepositoryPick, {
                                arrow: true,
                                store: stores.connections,
                                placement: "right",
                                disable: (repository) =>
                                    !!board.sources?.some(({ entity }) => entity.id == repository.id),
                                onclick: (repository, { isFoundation }) => {
                                    if (isFoundation) {
                                        board.sources?.push({
                                            from: "repository",
                                            entity: repository,
                                        });
                                        getAndSetSemantics();
                                        closeAddSource();
                                    }
                                },
                            })}
                        </li>
                    ),
                    /** Query */
                    !$U.auth.can($A.permissions.queriesList, $A.scopes.explorer) ? undefined : (
                        <li>
                            {m(EntityPick, {
                                arrow: true,
                                store: stores.queries,
                                placement: "right",
                                path: $V.api.endpoints.explorer.collection,
                                from: "query",
                                anchor: (
                                    <button class="vp:sh-menu-arrow">
                                        <i class={$A.icons.ui.databasePower} />
                                        {$L.l298}
                                    </button>
                                ),
                                disable: (query) => !!board.sources?.some(({ entity }) => entity.id == query.id),
                                profiles: {
                                    floating: {
                                        onclick: (query) => {
                                            board.sources?.push({
                                                from: "query",
                                                entity: query,
                                            });
                                            getAndSetSemantics();
                                            closeAddSource();
                                        },
                                    },
                                },
                            })}
                        </li>
                    ),
                ],
            ]);
            return (
                <div data-bi-sources data-empty={!board.sources?.length && !loading}>
                    {/** Section label (the count once there is something to count) */}
                    <div data-sources-head>
                        <span>{$L.l3121}</span>
                        {!!board.sources?.length && <small>{board.sources.length}</small>}
                    </div>
                    {loading ? (
                        /** Skeleton Profiles */
                        m(SkeletonProfiles, { onbeforeupdate: () => false })
                    ) : (
                        <>
                            {/** List sources */}
                            {!!board.sources?.length && (
                                <ul data-board-sources>
                                    {board.sources?.map((source, index) => {
                                        const linkedWidgets = board.widgets?.filter(({ sources }) =>
                                            sources?.some(
                                                ({ from, entity }) =>
                                                    source.entity?.id == entity && from == source.from,
                                            ),
                                        );
                                        return (
                                            <li key={source.entity?.id || ""}>
                                                {m(EntityProfile, {
                                                    source,
                                                    profile: { truncate: true },
                                                })}
                                                {m(
                                                    ListSplice,
                                                    {
                                                        index,
                                                        small: true,
                                                        list: board.sources,
                                                        name: source.entity?.name,
                                                        placement: "right-start",
                                                        className: "vp:max-w-72!",
                                                        action: () => {
                                                            linkedWidgets?.length &&
                                                                (board.widgets = board.widgets?.filter(
                                                                    ({ id }) =>
                                                                        !linkedWidgets.some(
                                                                            (linked) => linked.id == id,
                                                                        ),
                                                                ));
                                                            getAndSetSemantics();
                                                        },
                                                    },
                                                    !!linkedWidgets?.length && (
                                                        <div class="vp:px-2 vp:py-2 vp:text-xs">
                                                            <small class="vp:text-error">
                                                                <b>{linkedWidgets.length}</b> {$L.l475}
                                                            </small>
                                                            <div class="vp:grid vp:gap-1 vp:py-2 vp:line-through vp:opacity-60">
                                                                {linkedWidgets.map(({ name, type }) => (
                                                                    <p class="vp:flex vp:gap-2">
                                                                        <i class={$A.safe.icon("dashboards", type)} />
                                                                        {name}
                                                                    </p>
                                                                ))}
                                                            </div>
                                                        </div>
                                                    ),
                                                )}
                                            </li>
                                        );
                                    })}
                                </ul>
                            )}
                            {/** Add source */}
                            {!!addSourceOptions.length &&
                                m(FloatingPopper, {
                                    options: { arrow: true },
                                    anchor: board.sources?.length ? (
                                        <button type="button" data-add-more>
                                            <i class={$A.icons.ui.plus} />
                                            {$L.l3122}
                                        </button>
                                    ) : (
                                        /** nothing yet: an invitation, not a lone grey button */
                                        <button type="button" data-connect>
                                            <span data-connect-icon>
                                                <i class="vp:i-[solar--database-bold-duotone]" />
                                            </span>
                                            <b>{$L.l3123}</b>
                                            <small>{$L.l3124}</small>
                                            <span data-connect-cta>
                                                <i class={$A.icons.ui.plus} />
                                                {$L.l599}
                                            </span>
                                        </button>
                                    ),
                                    content: (close) => (
                                        <ul class="vp:sh-menu" oncreate={() => (closeAddSource = close)}>
                                            {addSourceOptions}
                                        </ul>
                                    ),
                                })}
                        </>
                    )}
                </div>
            );
        },
    };
};
