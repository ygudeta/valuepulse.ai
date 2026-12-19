import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { figureText } from "@modules/repositories/figureText";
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
                    /** a table's columns (Explorer lists them under it, and they drag into the editor) */
                    columns = ((item as any).definitions ?? []) as Array<{
                        name: string;
                        type?: string;
                        note?: string;
                    }>,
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
                                    // drag a table into the editor: its full name
                                    draggable={isFoundation && !!path}
                                    ondragstart={(e: DragEvent) =>
                                        e.dataTransfer?.setData("text/plain", path ?? name ?? "")
                                    }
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
                                    {isFoundation && columns.length > 0 && (
                                        <i
                                            data-columns-toggle
                                            title={$L.l2204}
                                            class={
                                                (item as any)._columns
                                                    ? $A.icons.ui.chevronDown
                                                    : $A.icons.ui.chevronRight
                                            }
                                            onclick={(e: Event) => {
                                                // only the list opens: the row's own click picks the table
                                                e.stopPropagation();
                                                (item as any)._columns = !(item as any)._columns;
                                            }}
                                        />
                                    )}
                                    <i
                                        class={$A.safe.icon("repository", type)}
                                        style={`--color:var(${$A.safe.color("repository", type)});`}
                                    />
                                    <span>{name}</span>
                                    {/* medallion layer (bronze / silver / gold), read from the schema's name */}
                                    {!isFoundation &&
                                        (() => {
                                            const layer = /(?:^|_)(bronze|silver|gold)$/i
                                                .exec(name ?? "")?.[1]
                                                ?.toLowerCase();
                                            // a schema named just "SILVER" already says it: the badge only repeats the name
                                            return layer && layer != name?.toLowerCase() ? <em data-layer={layer}>{layer}</em> : null;
                                        })()}
                                    {/* a schema with nothing in it: say so, rather than an arrow-less row that looks broken */}
                                    {!isFoundation && Array.isArray(items) && !items.length && (
                                        <small data-repository-empty>{$L.l3170}</small>
                                    )}
                                    {/* how many schemas / tables it holds, as Snowflake's "DECISIONIQ (12)" */}
                                    {!isFoundation && Array.isArray(items) && items.length > 0 && (
                                        <small data-repository-count>{items.length}</small>
                                    )}
                                    {isFoundation && figure?.value != null && (
                                        <small data-repository-figure>{figureText(figure.value)}</small>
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
                                        <b>{figureText(figure?.value)}</b>{" "}
                                        {$A.safe.label("figure", figure?.label)}
                                    </span>
                                </div>
                            ),
                        })}
                        {isFoundation && (item as any)._columns && columns.length > 0 && (
                            <ul data-columns>
                                {columns.map((c) => (
                                    <li
                                        draggable={true}
                                        title={`${c.name}${c.type ? ` · ${c.type}` : ""}${c.note ? `\n${c.note}` : ""}\n${$L.l3186}`}
                                        ondragstart={(e: DragEvent) => e.dataTransfer?.setData("text/plain", c.name)}
                                    >
                                        <i class={columnIcon(c.type)} data-column-kind />
                                        <span>{c.name}</span>
                                        {c.type && <small>{String(c.type).toLowerCase()}</small>}
                                    </li>
                                ))}
                            </ul>
                        )}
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

/** A column's icon from its type: number (#), text, date/time, true/false, anything else (B-13: every column showed "#"). */
const columnIcon = (type?: string) => {
    const t = String(type ?? "").toLowerCase();
    if (/bool|bit\b/.test(t)) return "vp:i-[solar--check-square-linear]";
    if (/date|time|interval/.test(t)) return "vp:i-[solar--calendar-minimalistic-linear]";
    if (/\b(tiny|small|medium|big|u)?int(eger|\d*)?\b|num|dec|float|double|real|money|serial|long|short|byte/.test(t)) return "vp:i-[solar--hashtag-square-linear]";
    if (/char|text|string|varchar|clob|uuid|enum|citext|name/.test(t)) return "vp:i-[solar--text-square-linear]";
    return "vp:i-[solar--code-square-linear]";
};

/** `keys`: when set (a source tag was chosen), only tables with these keys stay, and the folders that hold them. */
function filterRepositoriesTree(repositories?: TypeRepositoriesList, search?: string, keys?: Set<string>): TypeRepositoriesList {
    const lowerCaseQuery = search?.toLowerCase().trim();
    if (!((lowerCaseQuery || keys) && repositories)) return repositories;
    const filtered = [];
    for (const item of repositories) {
        const nameMatch =
            !lowerCaseQuery || item.name.toLowerCase().includes(lowerCaseQuery) || !!item.path?.toLowerCase().includes(lowerCaseQuery);
        if (!keys) {
            if (nameMatch) filtered.push({ ...item, _expanded: true });
            else if (!$U.data.isTabular(item)) {
                const items = filterRepositoriesTree(item.items, lowerCaseQuery);
                items?.length && filtered.push({ ...item, _expanded: true, items });
            }
        } else if ($U.data.isTabular(item)) {
            nameMatch && keys.has(String(item.id)) && filtered.push({ ...item, _expanded: true });
        } else {
            const items = filterRepositoriesTree(item.items, nameMatch ? "" : lowerCaseQuery, keys);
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
        listInitialItems = false,
        sourceTags: Array<{ name: string; value: string; tables: number }> = [],
        tagKeys: Set<string> | undefined,
        tagChoice = "";
    const prepareData = () => {
            state.data && onRawData?.(state.data); //Comes before filtering
            filter();
        },
        filter = () => (filtered = filterRepositoriesTree(state.data, search, tagKeys)),
        /** The tags brought in from the warehouse catalogs; choosing one keeps only the tables that carry it. */
        loadSourceTags = () =>
            $U.http
                .query({ url: "/catalog/source/tags", method: "GET", background: true } as any)
                .then((r: any) => {
                    const rows = Array.isArray(r) ? r : Array.isArray(r?.data) ? r.data : [];
                    sourceTags = rows;
                })
                .catch(() => (sourceTags = []))
                .finally(() => m.redraw()),
        chooseTag = (choice: string) => {
            tagChoice = choice;
            if (!choice) {
                tagKeys = undefined;
                filter();
                return;
            }
            $U.http
                .query({ url: "/catalog/source/tags/tables", method: "GET", params: { tag: choice }, background: true } as any)
                .then((r: any) => {
                    const keys = Array.isArray(r) ? r : Array.isArray(r?.data) ? r.data : [];
                    tagKeys = new Set(keys.map(String));
                    filter();
                })
                .finally(() => m.redraw());
        },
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
    loadSourceTags();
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
                    {/** Tags brought in from the warehouse catalogs (shown only when a sync brought some) */}
                    {sourceTags.length > 0 && (
                        <label class="vp:mt-1 vp:flex vp:items-center vp:gap-2 vp:text-sm" data-source-tag-filter>
                            <span>{$L.l14328}</span>
                            <select
                                class="vp:select vp:select-sm vp:w-full"
                                aria-label={$L.l14328}
                                value={tagChoice}
                                onchange={(event: Event) => chooseTag((event.target as HTMLSelectElement).value)}
                            >
                                <option value="">{$L.l14329}</option>
                                {sourceTags.map((t) => {
                                    const choice = t.value ? `${t.name}:${t.value}` : t.name;
                                    return (
                                        <option value={choice} selected={tagChoice === choice}>
                                            {t.value ? `${t.name}: ${t.value}` : t.name} ({t.tables})
                                        </option>
                                    );
                                })}
                            </select>
                        </label>
                    )}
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
