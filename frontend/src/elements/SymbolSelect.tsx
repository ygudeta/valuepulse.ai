import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

export interface SymbolSelect {
    target?: {
        symbol?: string;
        color?: string;
    };
    anchor?: m.Children;
    className?: "";
}

const symbolsGrouped = $A.symbols.map(({ name, icons }) => ({
        name: name.toLocaleLowerCase(),
        icons: icons.map((icon) => icon.toLocaleLowerCase()),
    })),
    iconsAll = [...new Set(symbolsGrouped.flatMap(({ icons }) => icons))],
    iconTitles = new Map(iconsAll.map((icon) => [icon, icon.match(/--(.*?)\]/)?.[1]]));

const IconGrid: m.ClosureComponent<{ icons: Array<string>; target: NonNullable<SymbolSelect["target"]> }> = () => {
    let lastIcons: Array<string> | undefined, lastSymbol: undefined | string;
    return {
        onbeforeupdate: ({ attrs: { icons, target } }) => {
            const changed = icons !== lastIcons || target.symbol !== lastSymbol;
            lastIcons = icons;
            lastSymbol = target.symbol;
            return changed;
        },
        view: ({ attrs: { icons, target } }) =>
            !icons.length ? (
                <small>{$L.l103}</small>
            ) : (
                icons.map((symbol) => {
                    const isSelected = target.symbol == symbol;
                    return (
                        <button
                            key={symbol}
                            class="vp:btn vp:btn-square vp:text-lg"
                            onclick={() => (target.symbol = isSelected ? undefined : symbol)}
                            title={iconTitles.get(symbol)}
                            data-symbol-active={isSelected}
                        >
                            <i class={symbol} />
                        </button>
                    );
                })
            ),
    };
};

export const SymbolSelect: m.ClosureComponent<SymbolSelect> = () => {
    let search = "",
        icons: Array<string> = iconsAll,
        lastQuery = "",
        debounce = 0;
    const computeIcons = (query: string) => {
        const lowerCaseQuery = query.trim().toLowerCase();
        if (lowerCaseQuery === lastQuery) return;
        lastQuery = lowerCaseQuery;
        if (!lowerCaseQuery) return (icons = iconsAll);
        const matched = new Set<string>();
        for (const icon of iconsAll) if (icon.includes(lowerCaseQuery)) matched.add(icon);
        for (const { name, icons: deptIcons } of symbolsGrouped)
            if (name.includes(lowerCaseQuery)) for (const icon of deptIcons) matched.add(icon);
        icons = [...matched];
    };
    const filterSymbols = (query = "", immediate = false) => {
        search = query;
        clearTimeout(debounce);
        immediate ? computeIcons(query) : (debounce = window.setTimeout(() => (computeIcons(query), m.redraw()), 120));
    };
    return {
        onremove: () => clearTimeout(debounce),
        view: ({ attrs: { anchor, target = {}, className = "" } }) =>
            m(FloatingPopper, {
                anchor: anchor || (
                    <button
                        class="vp:btn vp:join-item vp:btn-square vp:text-lg vp:text-white"
                        style={`--color:${target.color || "var(--color-base-content)"}; background: oklch(from var(--color) l c h /10%); color:var(--color)`}
                    >
                        <i class={target.symbol || $A.icons.ui.office} />
                    </button>
                ),
                items: [
                    {
                        id: "tooltip",
                        mode: "tooltip",
                        placement: "left",
                        content: $L.l118,
                    },
                    {
                        id: "selector",
                        arrow: true,
                        placement: "left",
                        content: () => (
                            <div class={`SymbolSelect ${className}`.trim()}>
                                {/** Search & Filter */}
                                <header class="vp:join">
                                    <label class="ListSearch vp:input vp:input-sm vp:join-item">
                                        <i class={$A.icons.ui.searchLens} />
                                        <input
                                            type="text"
                                            value={search}
                                            placeholder={$L.l097}
                                            oninput={(event: Event) =>
                                                filterSymbols((event.target as HTMLInputElement).value)
                                            }
                                        />
                                        {search ? (
                                            m(FloatingPopper, {
                                                options: { mode: "tooltip" },
                                                anchor: (
                                                    <button
                                                        class={$A.icons.ui.cancelX}
                                                        onclick={() => filterSymbols("", true)}
                                                    />
                                                ),
                                                content: $L.l098,
                                            })
                                        ) : (
                                            <i class={`${$A.icons.ui.circle} vp:opacity-0`} />
                                        )}
                                    </label>
                                    {/** Filter by departments */}
                                    {m(FloatingPopper, {
                                        options: { placement: "right-end", arrow: true },
                                        anchor: (
                                            <button class="vp:btn vp:join-item vp:text-base vp:btn-sm">
                                                <i class={$A.icons.ui.dotsThree} />
                                            </button>
                                        ),
                                        content: (close) => (
                                            <ul class="vp:sh-menu vp:text-smx">
                                                {$A.symbols.map(({ name }) => (
                                                    <li>
                                                        <button
                                                            onclick={() => {
                                                                filterSymbols(name, true);
                                                                close();
                                                            }}
                                                        >
                                                            {name}
                                                        </button>
                                                    </li>
                                                ))}
                                            </ul>
                                        ),
                                    })}
                                </header>
                                <section>
                                    {/** Result Symbols */}
                                    {m(IconGrid, { icons, target })}
                                </section>
                                <footer>
                                    {/** Reset selected */}
                                    {m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: (
                                            <button
                                                disabled={!(target.symbol || target.color)}
                                                class="vp:btn vp:btn-circle vp:btn-sm"
                                                onclick={() => (target.symbol = target.color = undefined)}
                                            >
                                                <i class={$A.icons.ui.reload} />
                                            </button>
                                        ),
                                        content: $L.l495,
                                    })}
                                    {/** Color options */}
                                    {$A.colors.values.map((color) => (
                                        <button
                                            data-color-active={target.color == color}
                                            class="vp:btn vp:btn-circle vp:btn-sm vp:hover:opacity-70"
                                            onclick={() => (target.color = color)}
                                            style={`background-color: ${color};`}
                                        />
                                    ))}
                                </footer>
                            </div>
                        ),
                    },
                ],
            }),
    };
};
