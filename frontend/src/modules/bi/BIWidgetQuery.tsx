import m from "mithril";
import * as monaco from "monaco-editor";
import "@core/monacoEditor";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { LanguageIdEnum } from "monaco-sql-languages";
import { SQLWorkspace } from "@elements/SQLWorkspace";
import { ExpanderPanel } from "@elements/ExpanderPanel";

interface BIWidgetQuery {
    widget: VPTypeBI.WidgetCompound;
    hub: VPTypeApp.HubInstance;
    session: string;
    upsertWidget: (updateQury?: boolean) => void;
    getAndSetSemantics: () => void;
    editor: {
        instance: monaco.editor.IStandaloneCodeEditor;
        container: HTMLElement;
    };
}

export const BIWidgetQuery: m.ClosureComponent<BIWidgetQuery> = ({
    attrs: {
        widget,
        hub,
        session,
        upsertWidget,
        getAndSetSemantics,
        editor: { container, instance },
    },
}) => {
    $U.object.merge(widget._temp, {
        history: [],
        result: {
            key: $U.random.id(),
            table: undefined,
        },
    });
    let isQuerying = false;
    const editor = {
            model: monaco.editor.createModel(widget.query || "", LanguageIdEnum.SPARK),
            placeholder: document.createElement("div"),
        },
        limits = {
            list: $V.sizes.query.limits,
            current: $V.sizes.query.fallback,
        },
        actions = {
            executeQuery: () => {
                if (isQuerying) return;
                isQuerying = true;
                const historyItem = { limit: limits.current, start: new Date() } as (typeof history)[0];
                hub.connection
                    ?.invoke("ExecuteRawSql", (historyItem.input = widget.query = editor.model.getValue()), session)
                    .then((response) => {
                        response.columns = response.columns?.data || response.columns;
                        response.rows = response.rows?.data || response.rows;
                        historyItem.output = result.table = response;
                    })
                    .catch((error) => {
                        historyItem.error = error;
                    })
                    .finally(() => {
                        isQuerying = false;
                        historyItem.end = new Date();
                        history.unshift(historyItem);
                        result.key = $U.random.id();
                        m.redraw();
                    });
            },
            setHistory: ({ input, limit }: VPTypeExplorer.SQLHistory[0]) => {
                limits.current = limit || 0;
                $U.editor.pushModelValue(editor.model, input);
            },
            onPlaceholder: () => {
                editor.placeholder.appendChild(container);
                instance.setModel(editor.model);
                instance.restoreViewState(widget._temp?.editorState);
                requestAnimationFrame(() => instance.focus());
            },
        },
        result = widget._temp?.queryResult as NonNullable<SQLWorkspace["result"]>,
        history = widget._temp?.queryHistory as VPTypeExplorer.SQLHistory;
    history.length || actions.executeQuery();
    return {
        onremove: () => widget._temp && (widget._temp.editorState = instance.saveViewState()),
        view: ({ attrs: {} }) => (
            <div class="BIWidgetQuery">
                {m(
                    ExpanderPanel,
                    m(SQLWorkspace, {
                        editor,
                        limits,
                        actions,
                        result,
                        history,
                        status: {
                            disabled: isQuerying,
                            querying: isQuerying,
                            empty: !result?.table?.rows.length && !isQuerying ? $L.l610 : false,
                        },
                        elements: {
                            profile: <b class="vp:text-sm vp:font-stretch-ultra-condensed">{widget.name}</b>,
                            controls: (
                                <button
                                    class="vp:btn vp:btn-neutral vp:btn-sm"
                                    onclick={() => {
                                        upsertWidget(true);
                                        getAndSetSemantics();
                                        document.body.click();
                                    }}
                                >
                                    <i class={$A.icons.ui.checkCircle} />
                                    {$L.l623}
                                </button>
                            ),
                        },
                    }),
                )}
            </div>
        ),
    };
};
