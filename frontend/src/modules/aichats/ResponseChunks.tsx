import m from "mithril";
import { safeHtml, modelHtml, modelMarkdown } from "@core/html";
import { WorkFileCard, parseDoc } from "@modules/home/WorkPreview";
import { VizSnapshot } from "@elements/DataGrid/VizSnapshot";
import { KpiCompare, KpiEmptyNote, KpiSkeleton, kpiChangeWords, kpiMissing } from "@elements/KpiStates";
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
import {
    ChunkContext,
    AnswerBasis,
    answerContextOf,
    highlightFigures,
    emphasize,
} from "@modules/aichats/AnswerContext";
import { TraceableNumber, TRACE_SHOW_EVENT, isTraceable, traceTextFigures, isMeasureColumn } from "@modules/aichats/TraceableNumber";
import { EntityAvatar } from "@elements/EntityAvatar";
import { ChunkInvestigation } from "@modules/aichats/ChunkInvestigation";
import { ChunkResearchPlan, wireFigureEvidence } from "@modules/aichats/ResearchPlan";
import { WorkAnswer } from "@modules/work/WorkAnswer";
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
    ChunkHTML: m.Component<{ action?: VPTypeAIChats.ResponseAction; chunk: VPTypeAIChats.ChunkHTML; trace?: VPTypeAIChats.AnswerContext }> = {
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
                    <div
                        class="vp:sh-prose"
                        oncreate={({ dom }) => traceTextFigures(dom as HTMLElement, attrs.trace)}
                        onupdate={({ dom }) => traceTextFigures(dom as HTMLElement, attrs.trace)}
                        onremove={({ dom }) => traceTextFigures(dom as HTMLElement, undefined)}
                    >
                        {m.trust(safeHtml(highlightFigures(fixTextResponse(data))))}
                    </div>
                </li>
            );
        },
    },
    ChunkMarkdown: m.Component<{ action?: VPTypeAIChats.ResponseAction; chunk: VPTypeAIChats.ChunkMarkdown; trace?: VPTypeAIChats.AnswerContext }> = {
        view: ({ attrs }) => {
            const { data, title, symbol, color } = attrs.chunk;
            return (
                <li data-chunk-markdown data-glance={/^at a glance$/i.test(title ?? "") ? "" : undefined}>
                    {title && (
                        <p data-chunk-title>
                            {/^at a glance$/i.test(title) ? <i class="vp:i-[hugeicons--ai-magic]" /> : m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    <div
                        class="vp:sh-prose"
                        oncreate={({ dom }) => traceTextFigures(dom as HTMLElement, attrs.trace)}
                        onupdate={({ dom }) => traceTextFigures(dom as HTMLElement, attrs.trace)}
                        onremove={({ dom }) => traceTextFigures(dom as HTMLElement, undefined)}
                    >
                        {m.trust(safeHtml(emphasize(modelMarkdown(fixTextResponse(data)))))}
                    </div>
                </li>
            );
        },
    },
    ChunkKPIs: m.Component<{ action?: VPTypeAIChats.ResponseAction; chunk: VPTypeAIChats.ChunkKPIs; provenance?: VPTypeAIChats.Provenance }> = {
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
                        {/* still arriving: the shared skeleton; arrived with no rows: the shared empty card */}
                        {!data ? (
                            <li>{m(KpiSkeleton)}</li>
                        ) : !data.length ? (
                            <li>
                                <div data-kpi-card role="group" aria-label={$U.number.kpiSentence(title ?? "", "—", "", $L.l6788)}>
                                    <div data-kpi-body>
                                        <div data-kpi-value>
                                            <b>—</b>
                                        </div>
                                        {m(KpiEmptyNote)}
                                    </div>
                                </div>
                            </li>
                        ) : null}
                        {data?.map(({ name, note, value, sign, symbol, color, compare: recent }) => {
                            // one card look with the dashboard KPI widget (tokens in widgets.css)
                            const shown = $U.number.kpi(value as any),
                                // a data-backed change (arrow and signed value) replaces the model's guessed trend word
                                change = shown == "—" ? "" : kpiChangeWords(recent, recent?.format);
                            return (
                                <li>
                                    <div
                                        data-kpi-card
                                        role="group"
                                        aria-label={$U.number.kpiSentence(
                                            name,
                                            shown,
                                            "",
                                            shown == "—" ? $L.l6788 : [change, note].filter(Boolean).join(", "),
                                        )}
                                    >
                                    <span
                                        data-kpi-symbol
                                        aria-hidden="true"
                                        style={`--kpi:${color || (sign == "positive" ? "var(--color-success)" : "var(--color-primary)")};`}
                                    >
                                        <i class={symbol || $A.icons.ui.trendingUp} />
                                    </span>
                                    <div data-kpi-body>
                                        <span data-kpi-label title={name}>
                                            {name}
                                        </span>
                                        <div data-kpi-value>
                                            {isTraceable(attrs.provenance) && shown != "—" ? (
                                                m(TraceableNumber, { provenance: attrs.provenance, text: shown }, <b>{shown}</b>)
                                            ) : (
                                                <b>{shown}</b>
                                            )}
                                            {change && KpiCompare(recent, recent?.format)}
                                            {/* no computed comparison: no good/bad change is shown, since there is no value behind it */}
                                        </div>
                                        {shown == "—" && m(KpiEmptyNote)}
                                        {note && <small data-kpi-note>{note}</small>}
                                    </div>
                                    </div>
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
                                        <span>{m.trust(modelHtml(truncate ? $U.text.ellipsis(html, 32) : html))}</span>
                                    </button>
                                ),
                                content: action.prompt || <div>{m.trust(modelHtml(html))}</div>,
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
        provenance?: VPTypeAIChats.Provenance;
    }> = {
        view: ({ attrs }) => {
            const { data, title, chunks, symbol, color } = attrs.chunk,
                traced = isTraceable(attrs.provenance) ? attrs.provenance : undefined,
                // only the cells of the answer's measure columns are traceable: not dimensions, ids or dates
                measure = data.columns.map((column) => !!traced && isMeasureColumn(column, traced));
            return (
                <li data-chunk-table>
                    {title && (
                        <p data-chunk-title>
                            {m(TitleSymbol, { symbol, color })}
                            {title}
                        </p>
                    )}
                    {/* no rows (or nothing but NULLs): the shared empty message, not an empty grid */}
                    {data.rows.every((row) => row.every((cell) => kpiMissing(cell))) ? (
                        <p data-chart-empty>{$L.l6788}</p>
                    ) : m(
                        ExpanderPanel,
                        <div>
                            <table class="vp:table-pin-rows vp:table vp:table-sm">
                                <thead>
                                    <tr>
                                        {data.columns.map((column) => (
                                            <th>{String(column ?? "")}</th>
                                        ))}
                                    </tr>
                                </thead>
                                <tbody>
                                    {data.rows.map((row) => (
                                        <tr>
                                            {row.map((cell, at) => {
                                                // warehouse values are data: always text nodes, never markup
                                                const raw = String(cell ?? ""),
                                                    text = raw.trim();
                                                return (
                                                    <td>
                                                        {measure[at] && /^[-+$€£]?[\d.,]+\s?(%|[KMB])?$/.test(text)
                                                            ? m(TraceableNumber, { provenance: traced!, text }, raw)
                                                            : raw}
                                                    </td>
                                                );
                                            })}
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
                                option: clearOfExpand(
                                    $U.chart.buildOption({
                                        colorStore: attrs.colorStore,
                                        view: data.view,
                                        option: data.option,
                                    }),
                                    expanded,
                                ),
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
                                <div>{m.trust(modelHtml(html))}</div>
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
                                            modelHtml(
                                                isNavigation
                                                    ? `<a data-chunk-list-navigate target="_blank" href="${String(action.value || "#").replace(/"/g, "&quot;")}">${html} <i class="${$A.icons.ui.external}"></i></a>`
                                                    : html,
                                            ),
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
                    {m(
                        ExpanderPanel,
                        // a chat answer about a route network draws every route (a dashboard tile keeps the top 30)
                        m(MapBoard, { option: data, display: mapDisplay(data as any) }),
                    )}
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
        let active = 0,
            tabs: Array<string> = [],
            stop: (() => void) | undefined;
        /**
         * "View SQL" / "Lineage" in a number's popover: show that tab of the answer the number belongs to. The number may
         * sit in the card (KPI, table) or in the summary above it, so the event is heard on the document and handled by
         * the answer that holds the number.
         */
        const listen = (card: HTMLElement) => {
            const heard = (e: Event) => {
                const from = e.target as HTMLElement | null,
                    scope = from?.closest("ul.ResponseChunks"),
                    view = (e as CustomEvent).detail?.view as string;
                // a number inside a card answers for that card; one in the summary text answers for the first card
                const own = from?.closest("[data-chunk-tabs]");
                if (own ? own != card : !scope?.contains(card) || scope.querySelector("[data-chunk-tabs]") != card) return;
                const at = tabs.indexOf(view);
                if (at >= 0) {
                    active = at;
                    m.redraw();
                }
            };
            document.addEventListener(TRACE_SHOW_EVENT, heard);
            stop = () => document.removeEventListener(TRACE_SHOW_EVENT, heard);
        };
        const setContentActive = (dom: Element | HTMLElement) => {
            const element = dom as HTMLElement;
            [...element.children].forEach((child, index) =>
                child[active == index ? "setAttribute" : "removeAttribute"]("data-tab-active", ""),
            );
        };
        return {
            view: ({ attrs }) => {
                const { title, symbol, color } = attrs.chunk,
                    // a tab this version of the page can't draw is left out (no "No model for" panel)
                    drawable = new Set(["table", "chart", "sql", "map", "kpis", "quality", "lineage", "context"]),
                    kept = attrs.chunk.data
                        .map((c, i) => [c, attrs.chunk.names?.[i]] as const)
                        .filter(([c]) => drawable.has((c as any)?.type)),
                    data = kept.map(([c]) => c),
                    names = kept.map(([, n]) => n) as Array<string>,
                    action = attrs.action,
                    // what the answer measures, how much it covers, what it assumes: above the chart
                    context = answerContextOf({ chunks: [attrs.chunk] } as any);
                tabs = data.map((c) => (c as any).type as string);
                // "[3] Most impacted routes": the step number becomes a badge, the rest the card title
                const step = /^\[(\d+)\]\s*(.*)$/.exec(title ?? ""),
                    cardTitle = step ? step[2] : title;
                return (
                    <li data-chunk-tabs data-card oncreate={({ dom }) => listen(dom as HTMLElement)} onremove={() => stop?.()}>
                        <div>
                            {/** card header: title on the left, the views (chart, table, SQL, ontology, lineage) on the right */}
                            <div data-card-head>
                                <p data-card-title>
                                    {step && <span data-step-badge>{step[1]}</span>}
                                    {!step && symbol && m(TitleSymbol, { symbol, color })}
                                    {cardTitle && <b>{cardTitle}</b>}
                                </p>
                                <nav>
                                    {data.map((chunk, index) => (
                                        <button
                                            type="button"
                                            data-tab-active={active == index}
                                            aria-pressed={active == index ? "true" : "false"}
                                            onclick={() => (active = index)}
                                        >
                                            <i class={$A.safe.icon("widgets", chunk.type)} />
                                            {/* saved answers named this tab "Context"; it is the Ontology tab now */}
                                            <span>
                                                {(chunk.type != "context" && (names || [])[index]) ||
                                                    $A.safe.label("widgets", chunk.type)}
                                            </span>
                                        </button>
                                    ))}
                                </nav>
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
                                        provenance: context?.provenance && {
                                            ...context.provenance,
                                            lineageAvailable: tabs.includes("lineage"),
                                            sqlAvailable: tabs.includes("sql"),
                                        },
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
                                        case "context":
                                            return m(ChunkContext, props as any);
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
                        {context?.basis?.metric && m(AnswerBasis, { context })}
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

/**
 * How a chat answer's map is drawn: a route network shows every route; when the answer carries a rate or share
 * (disruption rate, cancellation rate), colour follows it on a red ramp and size/width follows the first measure
 * (volume), so the map shows where the problem is, not just where the traffic is.
 */
const mapDisplay = (data: { layer?: string; measures?: Array<{ name: string }> }) => {
    const display: Record<string, any> = {},
        measures = data?.measures ?? [],
        rate = measures.findIndex(
            (x) => /\b(rate|share|pct|percent|percentage)\b|%/i.test(x.name) && !/flag/i.test(x.name),
        );
    if (data?.layer == "flows") display.top = 0;
    if (rate > 0) {
        display.colorBy = rate;
        display.sizeBy = 0;
        display.color = "orange";
    }
    return Object.keys(display).length ? (display as any) : undefined;
};

/** Deep research evidence: the supporting tables and SQL, folded until asked for. */
const ChunkEvidence: m.ClosureComponent<{
    chunk: VPTypeAIChats.ChunkEvidence;
    action?: VPTypeAIChats.ResponseAction;
    colorStore?: VPTypeApp.ColorStore;
}> = () => {
    let open = false;
    return {
        view: ({ attrs: { chunk, action, colorStore } }) => (
            <li data-chunk-evidence data-open={open ? "true" : "false"}>
                <button type="button" onclick={() => (open = !open)}>
                    <i class={open ? "vp:i-[hugeicons--arrow-down-01]" : "vp:i-[hugeicons--arrow-right-01]"} />
                    <span>{open ? $L.l1804 : $L.l1803}</span>
                    {chunk.title && <small>{chunk.title}</small>}
                </button>
                {open && m(ResponseChunks, { chunks: chunk.data, action, colorStore })}
            </li>
        ),
    };
};

/**
 * Explorer SQL assistant answer: what the query returns (headline and plain summary), what was fixed, how it works step
 * by step, the data it uses, how ambiguous parts were read, and the checks it passed (dialect, valid, read-only).
 */
const ChunkSqlInsight: m.Component<{ chunk: VPTypeAIChats.ChunkSqlInsight }> = {
    view: ({ attrs: { chunk } }) => {
        const {
            headline,
            summary,
            steps = [],
            tables = [],
            assumptions = [],
            fixes = [],
            checks = [],
            highlights = [],
            caveat,
            context = [],
        } = chunk;
        const short = (name: string) => name.split(".").slice(-2).join(".");
        return (
            <li data-sql-insight>
                <header>
                    <i class="vp:i-[solar--magic-stick-3-bold-duotone]" />
                    <div>
                        {headline && <h4>{headline}</h4>}
                        {summary && <p>{summary}</p>}
                    </div>
                </header>
                {highlights.length > 0 && (
                    <section data-insight-highlights>
                        <h5>
                            <i class="vp:i-[solar--star-shine-linear]" /> {$L.l2554}
                        </h5>
                        <ul>
                            {highlights.map((h) => (
                                <li>{h}</li>
                            ))}
                        </ul>
                        {caveat && <small>{caveat}</small>}
                    </section>
                )}
                {context.length > 0 && (
                    <section data-insight-context>
                        <h5>
                            <i class="vp:i-[solar--lightbulb-bolt-linear]" /> {$L.l2555}
                        </h5>
                        {(["kpi", "term", "entity", "relationship", "rule"] as const).map((kind) => {
                            const items = context.filter((c) => c.kind == kind);
                            const heading = {
                                kpi: $L.l2556,
                                term: $L.l2557,
                                entity: $L.l2558,
                                relationship: $L.l2559,
                                rule: $L.l2560,
                            }[kind];
                            return (
                                items.length > 0 && (
                                    <div data-context-group={kind}>
                                        <small>{heading}</small>
                                        <div>
                                            {items.map((c) => (
                                                <span title={c.detail || c.name}>
                                                    <b>{c.name}</b>
                                                    {c.detail && kind != "rule" && <em>{c.detail}</em>}
                                                </span>
                                            ))}
                                        </div>
                                    </div>
                                )
                            );
                        })}
                    </section>
                )}
                {fixes.length > 0 && (
                    <section data-insight-fixes>
                        <h5>
                            <i class="vp:i-[solar--check-circle-bold]" /> {$L.l2538}
                        </h5>
                        <ul>
                            {fixes.map((f) => (
                                <li>{f}</li>
                            ))}
                        </ul>
                    </section>
                )}
                {steps.length > 0 && (
                    <section>
                        <h5>
                            <i class="vp:i-[solar--routing-2-linear]" /> {$L.l2539}
                        </h5>
                        <ol data-insight-steps>
                            {steps.map((s, i) => (
                                <li>
                                    <b>{i + 1}</b>
                                    <span>{s}</span>
                                </li>
                            ))}
                        </ol>
                    </section>
                )}
                {tables.length > 0 && (
                    <section>
                        <h5>
                            <i class="vp:i-[solar--database-linear]" /> {$L.l2540}
                        </h5>
                        <div data-insight-tables>
                            {tables.map((t) => (
                                <span title={t.name}>
                                    <b>{short(t.name)}</b>
                                    {t.why && <small>{t.why}</small>}
                                </span>
                            ))}
                        </div>
                    </section>
                )}
                {assumptions.length > 0 && (
                    <section data-insight-assumptions>
                        <h5>
                            <i class="vp:i-[solar--info-circle-linear]" /> {$L.l2541}
                        </h5>
                        <ul>
                            {assumptions.map((a) => (
                                <li>{a}</li>
                            ))}
                        </ul>
                    </section>
                )}
                {checks.length > 0 && (
                    <footer data-insight-checks>
                        {checks.map((c) => (
                            <span data-check={c.status} title={c.detail || ""}>
                                <i
                                    class={
                                        c.status == "ok"
                                            ? "vp:i-[solar--check-circle-linear]"
                                            : c.status == "warn"
                                              ? "vp:i-[solar--danger-triangle-linear]"
                                              : "vp:i-[solar--code-square-linear]"
                                    }
                                />
                                {c.label}
                            </span>
                        ))}
                    </footer>
                )}
            </li>
        );
    },
};


/** the panel's expand button sits in the chart's top-right corner, where the legend is: keep the legend clear of it */
const clearOfExpand = <T,>(option: T, expanded: boolean): T => {
    if (expanded) return option;
    const o: any = option;
    for (const l of Array.isArray(o?.legend) ? o.legend : o?.legend ? [o.legend] : [])
        if (l && (l.left == null || l.left == "right") && (l.right == null || Number(l.right) < 44)) l.right = 44;
    return option;
};

export const ResponseChunks: m.Component<ResponseChunks> = {
    view: ({ attrs: { chunks, action, colorStore } }) => {
        // the summary's numbers trace to the answer's single card; a report with several cards has no one source for them
        const cards = (chunks ?? []).filter((c) => c.type == "tabs").map((c) => answerContextOf({ chunks: [c] } as any)),
            trace = cards.length == 1 && isTraceable(cards[0]?.provenance) ? cards[0] : undefined;
        return (
        <ul class="ResponseChunks">
            {chunks?.map((chunk) => {
                // Explorer: the chart drawn from PulseIQ's query result, kept in the answer
                if ((chunk as any).type == "viz") return m(VizSnapshot, (chunk as any).data);
                // Work mode: the deck or report as a file card (opens the preview beside the chat)
                if ((chunk as any).type == "document") {
                    const doc = parseDoc((chunk as any).data);
                    return doc ? <li data-chunk-document>{m(WorkFileCard, { doc })}</li> : null;
                }
                // a question about work: the cards are read now, as whoever is looking
                if ((chunk as any).type == "work") return <li data-chunk-work>{m(WorkAnswer, { question: (chunk as any).data, action })}</li>;
                switch (chunk.type) {
                    case "research_plan":
                        wireFigureEvidence();
                        return m(ChunkResearchPlan, { chunk, action });
                    case "investigation":
                        return m(ChunkInvestigation, { chunk, action });
                    case "introduction":
                        return m(ChunkIntroduction, { action, chunk });
                    case "html":
                        return m(ChunkHTML, { action, chunk, trace });
                    case "markdown":
                        return m(ChunkMarkdown, { action, chunk, trace });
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
                    case "context":
                        // a research report's overall context feeds its Reasoning; each visual carries its own Ontology
                        return null;
                    case "evidence":
                        return m(ChunkEvidence, { chunk, action, colorStore });
                    case "sql":
                        return m(ChunkSQL, { action, chunk });
                    case "sql_insight":
                        return m(ChunkSqlInsight, { chunk });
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
        );
    },
};
