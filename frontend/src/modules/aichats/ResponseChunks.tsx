import m from "mithril";
import * as Marked from "marked";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { MapBoard } from "@elements/MapBoard";
import { ChartBoard } from "@elements/ChartBoard";
import { DisksProfile } from "@elements/DiskProfile";
import { EntityProfile } from "@elements/EntityProfile";
import { ExpanderPanel } from "@elements/ExpanderPanel";
import { FloatingPopper } from "@elements/FloatingPopper";
import { SyntaxHighlighter } from "@elements/SyntaxHighlighter";
import { RepositoryLineage } from "@modules/repositories/RepositoryLineage";
import { EntityAvatar } from "@elements/EntityAvatar";
import { QualityInsights } from "@modules/repositories/QualityInsights";

const fixTextResponse = (text?: string) =>
        text?.replaceAll(`style='background-color: #f0f9ff;`, `class='vp:bg-primary/5' style='`) || "",
    buttonColors = {
        primary: "vp:btn-primary",
        secondary: "vp:btn-secondary",
        neutral: "vp:btn-neutral",
        base: "",
        info: "vp:btn-info",
        success: "vp:btn-success",
        warning: "vp:btn-warning",
        error: "vp:btn-error",
        accent: "vp:btn-accent",
    },
    buttonSizes = {
        small: "vp:btn-sm",
        large: "vp:btn-lg",
        full: "vp:btn-block",
    },
    listSizes = {
        small: "vp:text-xs",
        large: "vp:text-lg",
    },
    listGaps = {
        small: "vp:gap-1.5",
        large: "vp:gap-5",
    },
    buttonsJustify = {
        right: "vp:justify-end",
        center: "vp:justify-center",
        apart: "vp:justify-between",
    },
    TitleSymbol: m.Component<{ symbol?: string; color?: string }> = {
        view: ({ attrs: { symbol, color } }) => symbol && <i class={symbol} style={color && `color: ${color};`} />,
    },
    ChunkIntroduction: m.Component<{ action?: VPTypeAIChats.ResponseAction; chunk: VPTypeAIChats.ChunkIntroduction }> =
        {
            view: ({ attrs }) => {
                const { title, sub, symbol, color } = attrs.chunk;
                return (
                    <li data-chunk-introduction>
                        {symbol && m(EntityAvatar, { symbol, color, border: true, className: "vp:size-11!" })}
                        <b>{title}</b>
                        {sub && <p>{sub}</p>}
                    </li>
                );
            },
        },
    ChunkQuality: m.Component<{
        action?: VPTypeAIChats.ResponseAction;
        chunk: VPTypeAIChats.ChunkQuality;
        colorStore?: VPTypeApp.ColorStore;
    }> = {
        view: ({ attrs }) => {
            const { title, data, symbol, color, chunks } = attrs.chunk;
            return (
                <li data-chunk-quality>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    {m(QualityInsights, { insights: data })}
                    {!!chunks?.length &&
                        m(ResponseChunks, { chunks, action: attrs.action, colorStore: attrs.colorStore })}
                </li>
            );
        },
    },
    ChunkHTML: m.Component<{ action?: VPTypeAIChats.ResponseAction; chunk: VPTypeAIChats.ChunkHTML }> = {
        view: ({ attrs }) => {
            const { data, title, symbol, color } = attrs.chunk;
            return (
                <li data-chunk-html>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    <div class="vp:sh-prose">{m.trust(fixTextResponse(data))}</div>
                </li>
            );
        },
    },
    ChunkMarkdown: m.Component<{ action?: VPTypeAIChats.ResponseAction; chunk: VPTypeAIChats.ChunkMarkdown }> = {
        view: ({ attrs }) => {
            const { data, title, symbol, color } = attrs.chunk;
            return (
                <li data-chunk-markdown>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    <div class="vp:sh-prose">{m.trust(Marked.parse(fixTextResponse(data), { async: false }))}</div>
                </li>
            );
        },
    },
    ChunkKPIs: m.Component<{ action?: VPTypeAIChats.ResponseAction; chunk: VPTypeAIChats.ChunkKPIs }> = {
        view: ({ attrs }) => {
            const { data, title, symbol, color } = attrs.chunk;
            return (
                <li data-chunk-kpis>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    <ul>
                        {data.map(({ name, note, value, trend, sign, symbol, color }) => {
                            const colorKPI =
                                {
                                    positive: " vp:text-success",
                                    negative: " vp:text-error",
                                }[sign as string] || "";
                            return (
                                <li>
                                    <div data-kpi-top>
                                        <span
                                            style={`background-color:${color || (sign == "positive" ? "var(--color-success)" : "var(--color-primary)")}; color:white;`}
                                        >
                                            <i class={symbol || $A.icons.ui.trendingUp} />
                                        </span>
                                        <div>
                                            <b>{$U.number.humanized(value, 1, true)}</b>
                                            {{
                                                up: <i class={`${$A.icons.ui.trendingUp} ${colorKPI}`} />,
                                                down: <i class={`${$A.icons.ui.trendingDown} ${colorKPI}`} />,
                                            }[trend as string] || ""}
                                        </div>
                                    </div>
                                    <b>{name}</b>
                                    <small>{note}</small>
                                </li>
                            );
                        })}
                    </ul>
                </li>
            );
        },
    },
    ChunkButtons: m.Component<{ action?: VPTypeAIChats.ResponseAction; chunk: VPTypeAIChats.ChunkButtons }> = {
        view: ({ attrs }) => {
            const { data, title, justify, symbol, color } = attrs.chunk;
            return (
                <li data-chunk-buttons>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    <div class={justify ? buttonsJustify[justify] : undefined}>
                        {data.map(({ html, size, symbol, color, truncate, action = {} }) => {
                            const isNavigation = action?.type == "navigate",
                                classSize = size && buttonSizes[size],
                                classColor = color && buttonColors[color],
                                className = [classSize, classColor].filter((value) => !!value).join(" ") || "";
                            return m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button
                                        className={`vp:btn ${className}`.trim()}
                                        data-chunk-button-navigate={isNavigation}
                                        onclick={() => {
                                            attrs.action?.(action);
                                            isNavigation && window.open(action.value || "#", "_blank");
                                        }}
                                    >
                                        {isNavigation && <i class={$A.icons.ui.external} />}
                                        {symbol && <i class={symbol} />}
                                        <span>{m.trust(truncate ? $U.text.ellipsis(html, 32) : html)}</span>
                                    </button>
                                ),
                                content: action.prompt || <div>{m.trust(html)}</div>,
                            });
                        })}
                    </div>
                </li>
            );
        },
    },
    ChunkTable: m.Component<{
        action?: VPTypeAIChats.ResponseAction;
        chunk: VPTypeAIChats.ChunkTable;
        colorStore?: VPTypeApp.ColorStore;
    }> = {
        view: ({ attrs }) => {
            const { data, title, chunks, symbol, color } = attrs.chunk;
            return (
                <li data-chunk-table>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    {m(
                        ExpanderPanel,
                        <div>
                            <table class="vp:table-pin-rows vp:table vp:table-sm">
                                <thead>
                                    <tr>
                                        {data.columns.map((column) => (
                                            <th>{m.trust(column)}</th>
                                        ))}
                                    </tr>
                                </thead>
                                <tbody>
                                    {data.rows.map((row) => (
                                        <tr>
                                            {row.map((cell) => (
                                                <td>{m.trust(cell)}</td>
                                            ))}
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        </div>,
                    )}
                    {!!chunks?.length &&
                        m(ResponseChunks, { chunks, action: attrs.action, colorStore: attrs.colorStore })}
                </li>
            );
        },
    },
    ChunkChart: m.ClosureComponent<{
        action?: VPTypeAIChats.ResponseAction;
        chunk: VPTypeAIChats.ChunkChart;
        colorStore?: VPTypeApp.ColorStore;
    }> = () => {
        let expanded = false;
        return {
            view: ({ attrs }) => {
                const { data, title, chunks, symbol, color } = attrs.chunk;
                return (
                    <li data-chunk-chart>
                        {title && (
                            <p data-chunk-title>
                                {m(TitleSymbol, { symbol, color })}
                                {title}
                            </p>
                        )}
                        {m(
                            ExpanderPanel,
                            { onExpand: (isExpanded) => (expanded = isExpanded) },
                            m(ChartBoard, {
                                animateOnResize: !expanded,
                                option: $U.chart.buildOption({
                                    colorStore: attrs.colorStore,
                                    view: data.view,
                                    option: data.option,
                                }),
                            }),
                        )}
                        {!!chunks?.length &&
                            m(ResponseChunks, { chunks, action: attrs.action, colorStore: attrs.colorStore })}
                    </li>
                );
            },
        };
    },
    ChunkCards: m.Component<{
        action?: VPTypeAIChats.ResponseAction;
        chunk: VPTypeAIChats.ChunkCards;
        colorStore?: VPTypeApp.ColorStore;
    }> = {
        view: ({ attrs }) => {
            const { data, title, chunks, symbol, color } = attrs.chunk;
            return (
                <li data-chunk-cards>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    <div>
                        {data.map(({ html, symbol, color, style, action = {} }) => (
                            <button data-style-light={style == "light"} onclick={() => attrs.action?.(action)}>
                                {symbol && (
                                    <div data-icon-header>{m(EntityAvatar, { symbol, color, border: true })}</div>
                                )}
                                <div>{m.trust(html)}</div>
                                <i data-icon-footer class={$A.icons.ui.arrowRight} />
                            </button>
                        ))}
                    </div>
                    {!!chunks?.length &&
                        m(ResponseChunks, { chunks, action: attrs.action, colorStore: attrs.colorStore })}
                </li>
            );
        },
    },
    ChunkList: m.Component<{
        action?: VPTypeAIChats.ResponseAction;
        chunk: VPTypeAIChats.ChunkList;
        colorStore?: VPTypeApp.ColorStore;
    }> = {
        view: ({ attrs }) => {
            const { data, title, style, gap, symbol, color } = attrs.chunk,
                isDisc = style == "disc",
                isDecimal = style == "decimal";
            return (
                <li data-chunk-list>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    <ul class={`${gap ? listGaps[gap] : "vp:gap-3"}`}>
                        {data.map(({ html, size, chunks, action = {} }, index) => {
                            const isFollowup = action?.type == "follow" || (action as any)?.type == "followup",
                                isNavigation = action?.type == "navigate";
                            return (
                                <li
                                    data-chunk-list-link={isFollowup}
                                    onclick={isNavigation || (() => isFollowup && attrs.action?.(action))}
                                    class={size ? `${listSizes[size]}` : undefined}
                                >
                                    {isDisc && <b class="vp:scale-150">{"\u2022"}</b>}
                                    {isDecimal && <b>{`${index + 1}.`}</b>}
                                    <div data-chunk-list-item>
                                        {m.trust(
                                            isNavigation
                                                ? `<a data-chunk-list-navigate target="_blank" href="${action.value || "#"}">${html} <i class="${$A.icons.ui.external}"/></a>`
                                                : html,
                                        )}
                                        {!!chunks?.length &&
                                            m(ResponseChunks, {
                                                chunks,
                                                action: attrs.action,
                                                colorStore: attrs.colorStore,
                                            })}
                                    </div>
                                </li>
                            );
                        })}
                    </ul>
                </li>
            );
        },
    },
    ChunkDisks: m.Component<{
        action?: VPTypeAIChats.ResponseAction;
        chunk: VPTypeAIChats.ChunkDisks;
        colorStore?: VPTypeApp.ColorStore;
    }> = {
        view: ({ attrs }) => {
            const { data, title, chunks, symbol, color } = attrs.chunk;
            return (
                <li data-chunk-disks>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    {m(DisksProfile, { disks: data })}
                    {!!chunks?.length &&
                        m(ResponseChunks, { chunks, action: attrs.action, colorStore: attrs.colorStore })}
                </li>
            );
        },
    },
    ChunkRecords: m.Component<{
        action?: VPTypeAIChats.ResponseAction;
        chunk: VPTypeAIChats.ChunkRecords;
        colorStore?: VPTypeApp.ColorStore;
    }> = {
        view: ({ attrs }) => {
            const { data, title, chunks, symbol, color, extended } = attrs.chunk;
            return (
                <li data-chunk-records>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    <div>
                        {data.map((source) =>
                            m(EntityProfile, { source, profile: { blank: true, bold: true, extended } }),
                        )}
                    </div>
                    {!!chunks?.length &&
                        m(ResponseChunks, { chunks, action: attrs.action, colorStore: attrs.colorStore })}
                </li>
            );
        },
    },
    ChunkLineage: m.ClosureComponent<{
        action?: VPTypeAIChats.ResponseAction;
        chunk: VPTypeAIChats.ChunkLineage;
        colorStore?: VPTypeApp.ColorStore;
    }> = () => {
        let expanded = false;
        return {
            view: ({ attrs }) => {
                const { data, title, chunks, symbol, color } = attrs.chunk;
                return (
                    <li data-chunk-lineage>
                        {title && (
                            <p data-chunk-title>
                                {m(TitleSymbol, { symbol, color })}
                                {title}
                            </p>
                        )}
                        {m(
                            ExpanderPanel,
                            {
                                onExpand: (isExpanded) => (expanded = isExpanded),
                                className: expanded ? "DialogPanel" : undefined,
                            },
                            m(RepositoryLineage, {
                                resize: "reset",
                                source: { from: "repository", entity: data },
                                isDialog: false,
                                mini: !expanded,
                                free: true,
                                navigation: expanded ? undefined : "right",
                            }),
                        )}
                        {!!chunks?.length &&
                            m(ResponseChunks, { chunks, action: attrs.action, colorStore: attrs.colorStore })}
                    </li>
                );
            },
        };
    },
    ChunkSQL: m.Component<{ action?: VPTypeAIChats.ResponseAction; chunk: VPTypeAIChats.ChunkSQL }> = {
        view: ({ attrs }) => {
            const { title, chunks, symbol, color } = attrs.chunk;
            return (
                <li data-chunk-sql>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    {m(ExpanderPanel, m(SyntaxHighlighter, { value: attrs.chunk.data }))}
                    {!!chunks?.length && m(ResponseChunks, { chunks, action: attrs.action })}
                </li>
            );
        },
    },
    ChunkMap: m.Component<{ action?: VPTypeAIChats.ResponseAction; chunk: VPTypeAIChats.ChunkMap }> = {
        view: ({ attrs }) => {
            const { title, chunks, data, symbol, color } = attrs.chunk;
            return (
                <li data-chunk-map>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    {m(ExpanderPanel, m(MapBoard, { option: data }))}
                    {!!chunks?.length && m(ResponseChunks, { chunks, action: attrs.action })}
                </li>
            );
        },
    },
    ChunkTabs: m.ClosureComponent<{
        action?: VPTypeAIChats.ResponseAction;
        chunk: VPTypeAIChats.ChunkTabs;
        colorStore?: VPTypeApp.ColorStore;
    }> = () => {
        let active = 0;
        const setContentActive = (dom: Element | HTMLElement) => {
            const element = dom as HTMLElement;
            [...element.children].forEach((child, index) =>
                child[active == index ? "setAttribute" : "removeAttribute"]("data-tab-active", ""),
            );
        };
        return {
            view: ({ attrs }) => {
                const { title, data, names, symbol, color } = attrs.chunk,
                    action = attrs.action;
                return (
                    <li data-chunk-tabs>
                        {title && (
                            <p data-chunk-title>
                                {m(TitleSymbol, { symbol, color })}
                                {title}
                            </p>
                        )}
                        <div>
                            <div>
                                {data.map((chunk, index) => (
                                    <button data-tab-active={active == index} onclick={() => (active = index)}>
                                        <i class={$A.safe.icon("widgets", chunk.type)} />
                                        {(names || [])[index] || $A.safe.label("widgets", chunk.type)}
                                    </button>
                                ))}
                            </div>
                            <ul
                                oncreate={({ dom }) => setContentActive(dom)}
                                onupdate={({ dom }) => setContentActive(dom)}
                            >
                                {data.map((chunk, index) => {
                                    const props = {
                                        onbeforeupdate: () => index == active,
                                        chunk,
                                        action,
                                        colorStore: attrs.colorStore,
                                    } as m.Attributes;
                                    switch (chunk.type) {
                                        case "table":
                                            return m(ChunkTable, props);
                                        case "chart":
                                            return m(ChunkChart, props as any);
                                        case "sql":
                                            return m(ChunkSQL, props);
                                        case "map":
                                            return m(ChunkMap, props);
                                        case "kpis":
                                            return m(ChunkKPIs, props);
                                        case "quality":
                                            return m(ChunkQuality, props);
                                        case "lineage":
                                            return m(ChunkLineage, props as any);
                                        /** For debugging (uncaught type) */
                                        default:
                                            return (
                                                <li class="vp:badge vp:badge-soft vp:badge-warning">
                                                    {$L.l427}: <b>{chunk.type}</b>
                                                </li>
                                            );
                                    }
                                })}
                            </ul>
                        </div>
                    </li>
                );
            },
        };
    };

interface ResponseChunks {
    chunks: Array<VPTypeAIChats.ChunkCompound>;
    action?: VPTypeAIChats.ResponseAction;
    colorStore?: VPTypeApp.ColorStore;
}

export const ResponseChunks: m.Component<ResponseChunks> = {
    view: ({ attrs: { chunks, action, colorStore } }) => (
        <ul class="ResponseChunks">
            {chunks?.map((chunk) => {
                switch (chunk.type) {
                    case "introduction":
                        return m(ChunkIntroduction, { action, chunk });
                    case "html":
                        return m(ChunkHTML, { action, chunk });
                    case "markdown":
                        return m(ChunkMarkdown, { action, chunk });
                    case "buttons":
                        return m(ChunkButtons, { action, chunk });
                    case "quality":
                        return m(ChunkQuality, { action, chunk, colorStore });
                    case "table":
                        return m(ChunkTable, { action, chunk, colorStore });
                    case "chart":
                        return m(ChunkChart, { action, chunk, colorStore });
                    case "list":
                        return m(ChunkList, { action, chunk, colorStore });
                    case "cards":
                        return m(ChunkCards, { action, chunk, colorStore });
                    case "disks":
                        return m(ChunkDisks, { action, chunk, colorStore });
                    case "records":
                        return m(ChunkRecords, { action, chunk, colorStore });
                    case "lineage":
                        return m(ChunkLineage, { action, chunk, colorStore });
                    case "sql":
                        return m(ChunkSQL, { action, chunk });
                    case "map":
                        return m(ChunkMap, { action, chunk });
                    case "kpis":
                        return m(ChunkKPIs, { action, chunk });
                    case "tabs":
                        return m(ChunkTabs, { action, chunk, colorStore });
                    default:
                        return (
                            <em>
                                {$L.l587}: <b>{(chunk as any)?.type}</b>
                            </em>
                        ); //Unknown Chunk
                }
            })}
        </ul>
    ),
};
