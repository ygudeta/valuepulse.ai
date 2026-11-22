import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import type { Placement } from "@floating-ui/dom";
import { ScrollThumb } from "@elements/ScrollThumb";
import { FloatingPopper } from "@elements/FloatingPopper";
import { RepositoryOptions } from "@modules/repositories/RepositoryOptions";

type TypeRepositoriesList = Array<VPTypeRepositories.RepositoryCompound> | undefined;
type TypeRepsositoriesFlat = Array<{
    item: VPTypeRepositories.RepositoryCompound;
    isTabular: boolean;
    isFoundation: boolean;
}>;

type TypeRepositoryParams<T = VPTypeRepositories.RepositoryCompound> = {
    link?: boolean;
    onclick?: (item: T, is: { isTabular: boolean; isFoundation: boolean }, event?: PointerEvent) => void | boolean;
    active?: (item: T) => boolean;
    disable?: (item: T) => boolean;
    options?: boolean;
    tooltip?: Placement | false;
    scroll?: ScrollThumb;
    omit?: RepositoryOptions["omit"];
    onListItems?: (list: TypeRepsositoriesFlat) => void;
    onItemMount?: (item: T, is: { isTabular: boolean; isFoundation: boolean; dom: HTMLElement }) => void;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
};

interface RepositoryItems extends TypeRepositoryParams {
    list?: TypeRepositoriesList;
}

const RepositoryItems: m.Component<RepositoryItems> = {
    view: ({
        attrs: { omit, list, link, options = true, tooltip = "left", callbacks, onclick, active, disable, onItemMount },
    }) => (
        <ul class="RepositoryItems">
            {list?.map((item) => {
                const items = item.items,
                    { name, path, note, type, figure, platform } = item,
                    isExpanded = item._expanded,
                    isTabular = $U.data.isTabular(item),
                    isFoundation = $U.data.isFoundation(item),
                    noToolip = tooltip === false;
                return (
                    <li
                        oncreate={({ dom }) =>
                            onItemMount?.(item, { isTabular, isFoundation, dom: dom as HTMLElement })
                        }
                    >
                        {m(FloatingPopper, {
                            options: { mode: "tooltip", placement: noToolip ? undefined : tooltip },
                            anchor: (
                                <a
                                    data-repository-active={active?.(item)}
                                    data-repository-disabled={disable?.(item)}
                                    onclick={(event: PointerEvent) => {
                                        onclick?.(item, { isTabular, isFoundation }, event);
                                        item._expanded = !isExpanded;
                                        //isFoundation || (link && $U.dialog.open(RepositoryRecords, { entity, tab: "details", callbacks }));
                                    }}
                                >
                                    {isFoundation ||
                                        (!!items?.length && (
                                            <i
                                                class={isExpanded ? $A.icons.ui.chevronDown : $A.icons.ui.chevronRight}
                                            />
                                        ))}
                                    <i
                                        class={$A.safe.icon("repository", type)}
                                        style={`--color:var(${$A.safe.color("repository", type)});`}
                                    />
                                    <span>{name}</span>
                                    {isFoundation && figure?.value != null && (
                                        <small data-repository-figure>{$U.number.humanized(figure.value)}</small>
                                    )}
                                    {isFoundation &&
                                        options &&
                                        m(RepositoryOptions, { entity: item, omit, callbacks, propagate: false })}
                                </a>
                            ),
                            content: noToolip ? undefined : (
                                <div class="vp:max-w-72! vp:p-3!">
                                    <b>
                                        {name}
                                        <small class="vp:break-all">{path}</small>
                                    </b>
                                    <small>{$U.text.ellipsis(note, 220)}</small>
                                    <span>
                                        <small>{`${$A.safe.label("repository", type)}${platform?.label ? " - " + platform?.label : ""}`}</small>
                                        <b>{$U.number.humanized(figure?.value)}</b>{" "}
                                        {$A.safe.label("figure", figure?.label)}
                                    </span>
                                </div>
                            ),
                        })}
                        {isFoundation ||
                            (isExpanded &&
                                m(RepositoryItems, {
                                    list: items,
                                    link,
                                    omit,
                                    options,
                                    tooltip,
                                    callbacks,
                                    onclick,
                                    active,
                                    disable,
                                    onItemMount,
                                }))}
                    </li>
                );
            })}
        </ul>
    ),
};

function filterRepositoriesTree(repositories?: TypeRepositoriesList, search?: string): TypeRepositoriesList {
    const lowerCaseQuery = search?.toLowerCase().trim();
    if (!(lowerCaseQuery && repositories)) return repositories;
    const filtered = [];
    for (const item of repositories) {
        if (item.name.toLowerCase().includes(lowerCaseQuery) || item.path?.toLowerCase().includes(lowerCaseQuery)) {
            filtered.push({ ...item, _expanded: true });
        } else if (!$U.data.isTabular(item)) {
            const items = filterRepositoriesTree(item.items, lowerCaseQuery);
            items?.length && filtered.push({ ...item, _expanded: true, items });
        }
    }
    return filtered as TypeRepositoriesList;
}

export interface RepositoriesTree extends TypeRepositoryParams {
    state: VPTypeApp.ArchetypeState<VPTypeRepositories.RepositoryCompound, true>;
    onRawData?: (data: Array<VPTypeRepositories.RepositoryCompound>) => void;
    search?: string;
    scroll?: ScrollThumb;
    className?: string;
    [key: string]: any;
}

export const RepositoriesTree: m.ClosureComponent<RepositoriesTree> = ({
    attrs: {
        state,
        link,
        omit,
        search = "",
        options,
        tooltip,
        callbacks,
        scroll,
        active,
        disable,
        onclick,
        onRawData,
        onListItems,
        onItemMount,
    },
}) => {
    let filtered: TypeRepositoriesList,
        expandInitialized = false,
        listInitialItems = false;
    const prepareData = () => {
            state.data && onRawData?.(state.data); //Comes before filtering
            filter();
        },
        filter = () => (filtered = filterRepositoriesTree(state.data, search)),
        expandSingleton = () => {
            //Fallback expand/collapse. Can be removed when deployed.
            if (!expandInitialized && filtered?.length) {
                filtered[0] && (filtered[0]._expanded = true);
                filtered[0]?.items?.[0] && (filtered[0].items[0]._expanded = true);
                filtered[1] && (filtered[1]._expanded = true);
                expandInitialized = true;
            }
        };
    state.touched ? prepareData() : $U.http.ensure(state, { drop: true })?.then(prepareData);
    return {
        view: ({ attrs: { className = "" } }) => {
            expandSingleton();
            return (
                <div class={`RepositoriesTree ${className}`.trim()}>
                    {/** Search */}
                    <div data-repository-search>
                        <label class="ListSearch vp:input vp:w-full vp:input-sm">
                            <i class={$A.icons.ui.searchLens} />
                            <input
                                type="text"
                                value={search}
                                placeholder={$L.l097}
                                oninput={(event: Event) => {
                                    search = (event.target as HTMLInputElement).value;
                                    filter();
                                }}
                            />
                            {search ? (
                                m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button
                                            class={$A.icons.ui.cancelX}
                                            onclick={() => {
                                                search = "";
                                                filter();
                                            }}
                                        />
                                    ),
                                    content: $L.l098,
                                })
                            ) : (
                                <i class={`${$A.icons.ui.circle} vp:opacity-0`} />
                            )}
                        </label>
                    </div>
                    {state.loading && (
                        <div class="vp:sh-ring-pulse">
                            <i class={$A.icons.ui.spinnerPulse} />
                            <p>{$L.l135}</p>
                        </div>
                    )}
                    {/** Tree */}
                    <div data-items-wrapper data-scroll-content={!!scroll}>
                        {!!filtered?.length &&
                            m(RepositoryItems, {
                                list: filtered,
                                link,
                                omit,
                                options,
                                tooltip,
                                callbacks,
                                active,
                                disable,
                                onclick,
                                onItemMount,
                                oninit: () => {
                                    if (listInitialItems) return;
                                    const flatItems = [] as TypeRepsositoriesFlat,
                                        loopDeep = (list: TypeRepositoriesList) => {
                                            list?.forEach((item) => {
                                                flatItems.push({
                                                    item,
                                                    isTabular: $U.data.isTabular(item),
                                                    isFoundation: $U.data.isFoundation(item),
                                                });
                                                item.items?.length && loopDeep(item.items);
                                            });
                                        };
                                    loopDeep(state.data);
                                    onListItems?.(flatItems);
                                    listInitialItems = true;
                                },
                            })}
                    </div>
                    {scroll && m(ScrollThumb, scroll)}
                </div>
            );
        },
    };
};
