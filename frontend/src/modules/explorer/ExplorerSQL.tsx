import m from "mithril";
import * as monaco from "monaco-editor";
import * as Marked from "marked";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityPick } from "@elements/EntityPick";
import { ScrollThumb } from "@elements/ScrollThumb";
import { ResizePanels } from "@elements/ResizePanels";
import { SQLWorkspace } from "@elements/SQLWorkspace";
import { ChatInput } from "@modules/aichats/ChatInput";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";
import { BIBoardUpsert } from "@modules/bi/BIBoardUpsert";
import { updateSQLModelRepos, createSQLModel } from "@core/sql";
import { ConversationList } from "@modules/aichats/ConversationList";
import { RepositoriesTree } from "@modules/repositories/RepositoriesTree";

interface ExplorerSQL {
    query: VPTypeExplorer.Query;
    editor: {
        instance: monaco.editor.IStandaloneCodeEditor;
        container: HTMLElement;
    };
    workbench: VPTypeExplorer.Workbench;
    hub: VPTypeApp.HubInstance;
    isActive?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const ExplorerSQL: m.ClosureComponent<ExplorerSQL> = ({
    attrs: {
        hub,
        query,
        callbacks,
        workbench,
        editor: { container, instance },
    },
}) => {
    workbench.enter = () => {
        editor.placeholder.appendChild(container);
        instance.setModel(editor.model);
        instance.restoreViewState(editorState);
        requestAnimationFrame(() => instance.focus());
    };
    workbench.leave = () => {
        editorState = instance.saveViewState();
    };

    let wrapper = null as null | Element, //Assistant wrapper
        editorState = null as null | monaco.editor.ICodeEditorViewState,
        currentRepositoryID = query.repository?.id;

    const stores = { biboards: {} },
        history = [] as VPTypeExplorer.SQLHistory,
        //session = $U.random.id(),
        transient = {} as VPTypeAIChats.Transient,
        conversations = [] as VPTypeAIChats.Conversations,
        status = { query: { busy: false, error: null as null | Error } },
        queryState = $U.http.document<VPTypeExplorer.ResultTable>({
            path: $V.api.endpoints.repository.query,
            status: status.query,
        }),
        editor = {
            //model: monaco.editor.createModel(query.input || "", LanguageIdEnum.SPARK),
            model: createSQLModel(query.input || "", query.repository?.platform?.key),
            placeholder: document.createElement("div"),
        },
        limits = {
            list: $V.sizes.query.limits,
            current: $V.sizes.query.fallback,
        },
        result = {
            key: $U.random.id(), //Added for performance,
            table: queryState.data,
        },
        respositoriesState = $U.http.collection<VPTypeRepositories.RepositoryCompound>({
            path: $V.api.endpoints.repository.collection,
            params: {
                from: query.source.from,
                entity: query.source.entity.id,
            },
        }),
        ask = (chunkAction?: VPTypeAIChats.ChunkAction, hiddenPrompt = "") => {
            if (chunkAction?.type == "set") return setQueryValue(chunkAction.value);
            if (chunkAction?.type == "run") {
                setQueryValue(chunkAction.value);
                return executeQuery();
            }
            const message = transient.html?.trim() || chunkAction?.prompt;
            if (!message) return;
            $U.socket.chat({
                hub,
                chunkAction,
                transient,
                conversations,
                wrapper,
                method: $V.api.hub.methods.sqlAssist,
                payload: () => [
                    {
                        //sessionId: session,
                        sessionId: $U.random.id(), //Temporary solution for schema aware assistance
                        userPrompt: message + hiddenPrompt,
                        repoId: currentRepositoryID,
                        currentSql: editor.model.getValue().trim(),
                        source: getQuerySource(),
                    },
                ],
            });
        },
        setRepository = (repository?: VPTypeRepositories.RepositoryCompound) => {
            if (!repository) return;
            currentRepositoryID = repository.id; //Mandatory
            query.repository = repository; //Just to sync
        },
        selectAllFrom = (repository: VPTypeRepositories.RepositoryCompound) =>
            `SELECT * from ${repository.path || ""};`,
        setQueryValue = (value: string) => {
            query.input = value;
            $U.editor.pushModelValue(editor.model, value);
        },
        getQueryInput = () =>
            instance.getSelections()?.map((selection) => editor.model.getValueInRange(selection))?.[0] ||
            editor.model.getValue().trim() ||
            query.input,
        getQuerySource = () =>
            query.source?.from == "connection"
                ? {
                      from: "repository",
                      entity: currentRepositoryID,
                  }
                : {
                      from: query.source.from,
                      entity: query.source.entity.id,
                  },
        executeQuery = () => {
            if (status.query.busy) return;
            const historyItem = { limit: limits.current, start: new Date() } as (typeof history)[0];
            queryState.params.id = currentRepositoryID;
            historyItem.repository = query.repository;
            queryState
                .get({
                    options: {
                        method: "POST",
                        body: {
                            limit: limits.current,
                            input: (query.input = historyItem.input = getQueryInput()),
                            source: getQuerySource(),
                        },
                    },
                })
                .then((response) => {
                    status.query.error = null;
                    result.table = historyItem.output = response;
                })
                .catch((error) => {
                    queryState.data = undefined;
                    status.query.error = historyItem.error = error;
                })
                .finally(() => {
                    historyItem.end = new Date();
                    history.unshift(historyItem);
                    result.key = $U.random.id();
                });
        },
        actions = {
            executeQuery,
            setHistory: ({ input, repository, limit }: VPTypeExplorer.SQLHistory[0]) => {
                setRepository(repository);
                limits.current = limit || 0;
                setQueryValue(input);
            },
        };
    $U.socket.listen({
        hub,
        wrapper,
        transient,
        conversations,
        transform: (response) => ({ title: response }),
    });
    return {
        onremove: () => editor.model.dispose(),
        oncreate: async ({ attrs: { isActive } }) => {
            await $U.dom.nextFrame();
            isActive && workbench.enter?.();
        },
        view: ({ attrs: { isActive } }) => {
            const isQuerying = status.query.busy,
                queryError = status.query.error;
            return (
                <div class="ExplorerSQL" data-workbench-active={isActive}>
                    {/** Left - Repositories */}
                    <div data-sql-repository onbeforeupdate={() => isActive}>
                        {m(RepositoriesTree, {
                            state: respositoriesState,
                            omit: ["explorer"],
                            scroll: { top: 64, invisible: true },
                            active: (item) => item.id == currentRepositoryID,
                            disable: () => isQuerying,
                            onclick: (item, { isTabular }) => {
                                if (isTabular) {
                                    setRepository(item);
                                    setQueryValue(selectAllFrom(item));
                                }
                            },
                            onRawData: (data) => updateSQLModelRepos(editor.model, data),
                            onListItems: (list) => {
                                /** Try setting query environment from incoming data */
                                for (const { item, isTabular } of list) {
                                    if (isTabular) {
                                        //Do not show empty query for the user
                                        if (!query.input.trim()) {
                                            setRepository(item);
                                            setQueryValue(selectAllFrom(item));
                                            break;
                                        }
                                        //Try setting current repository from saved query input
                                        if (
                                            !currentRepositoryID &&
                                            query.input
                                                .toLocaleLowerCase()
                                                .includes(item.path?.toLowerCase() || $V.separator)
                                        ) {
                                            setRepository(item);
                                            break;
                                        }
                                    }
                                }
                                /** Set repository fallback, remedy */
                                for (const { item, isTabular } of list) {
                                    if (isTabular && !currentRepositoryID) {
                                        setRepository(item);
                                        break;
                                    }
                                }
                                /** Initial query, if not queried */
                                queryState.touched || executeQuery();
                            },
                        })}
                    </div>
                    {m(ResizePanels, { orientation: "horizontal", target: "previous", minimum: 100 })}
                    {/** Middle - Editor & Result */}
                    {m(SQLWorkspace, {
                        editor,
                        limits,
                        result,
                        actions,
                        history,
                        onbeforeupdate: () => isActive,
                        status: {
                            disabled: isQuerying || !currentRepositoryID,
                            querying: isQuerying,
                            empty:
                                !result?.table?.rows.length && !isQuerying
                                    ? queryState.touched
                                        ? $L.l610 //No result found
                                        : $L.l607 //Setting environment
                                    : false,
                        },
                        elements: {
                            /** Source Entity */
                            profile: m(EntityProfile, { source: query.source, profile: { callbacks } }),
                            /** AI BI */
                            controls: !$U.auth.can($A.permissions.biBoardCreate, $A.scopes.bi)
                                ? undefined
                                : m(FloatingPopper, {
                                      options: { arrow: true },
                                      anchor: (
                                          <button class="vp:btn vp:btn-sm">
                                              <i class={`vp:text-sm ${$A.icons.ui.chartHistogram}`} />
                                              <span class="vp:pt-0.5 vp:text-smx vp:font-normal">{$L.l600}</span>
                                              <i class={`vp:text-smx ${$A.icons.ui.chevronDown}`} />
                                          </button>
                                      ),
                                      content: (
                                          <ul class="vp:sh-menu">
                                              {query._saved !== false ? (
                                                  <>
                                                      {/** Add to existing */}
                                                      {$U.auth.can($A.permissions.biBoardsList, $A.scopes.bi) && (
                                                          <li>
                                                              {m(EntityPick, {
                                                                  arrow: true,
                                                                  store: stores.biboards,
                                                                  placement: "right",
                                                                  path: $V.api.endpoints.bi.collection,
                                                                  from: "biboard",
                                                                  anchor: (
                                                                      <button class="vp:sh-menu-arrow">
                                                                          <i class={$A.icons.ui.widget} />
                                                                          {$L.l472}
                                                                      </button>
                                                                  ),
                                                                  profiles: {
                                                                      floating: {
                                                                          onclick: (board, close) => {
                                                                              $U.dialog.open(BIBoardUpsert, {
                                                                                  entity: board,
                                                                                  sources: [
                                                                                      { from: "query", entity: query },
                                                                                  ],
                                                                              });
                                                                              close?.();
                                                                          },
                                                                      },
                                                                  },
                                                              })}
                                                          </li>
                                                      )}
                                                      {/** Add new */}
                                                      <li>
                                                          <button
                                                              onclick={() => {
                                                                  document.body.click();
                                                                  $U.dialog.open(BIBoardUpsert, {
                                                                      sources: [{ from: "query", entity: query }],
                                                                  });
                                                              }}
                                                          >
                                                              <i class={$A.icons.ui.plus} />
                                                              {$L.l473}
                                                          </button>
                                                      </li>
                                                  </>
                                              ) : (
                                                  <li data-menu-title class="vp:max-w-52">
                                                      {$L.l267}
                                                  </li>
                                              )}
                                          </ul>
                                      ),
                                  }),
                            /** Fix Query */
                            fix:
                                queryError &&
                                m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button
                                            class="vp:btn vp:join-item vp:text-sm vp:text-white vp:btn-sm vp:btn-error"
                                            onclick={() => {
                                                transient.html = `Fix this query:<br>${query.input}`;
                                                ask(
                                                    undefined,
                                                    `<br>This is the error for this query:<br>${queryError.toString()}`,
                                                );
                                                status.query.error = null;
                                            }}
                                        >
                                            <i class={$A.icons.ui.wrench} />
                                            {$L.l416}
                                        </button>
                                    ),
                                    content: (
                                        <div class="vp:sh-prose vp:max-w-96! vp:p-3! vp:text-xs!">
                                            {m.trust(Marked.parse(queryError.toString(), { async: false }))}
                                        </div>
                                    ),
                                }),
                        },
                    })}
                    {m(ResizePanels, { orientation: "horizontal", target: "next", minimum: 200 })}
                    {/** Right - Assistant */}
                    <div data-sql-assistant onbeforeupdate={() => isActive}>
                        <div class="vp:flex vp:items-center vp:justify-between vp:gap-2">
                            <i class={`vp:sh-bg-gradient-linear ${$A.icons.ui.aiGenerate}`} />
                            <b class="vp:sh-text-gradient-linear">{$L.l467}</b>
                            <small class="vp:ml-auto vp:opacity-50">{$L.l606}</small>
                        </div>
                        <div data-chat-wrapper oncreate={({ dom }) => (wrapper = dom)}>
                            <div data-scroll-content class="vp:flex vp:min-h-full vp:flex-col">
                                {conversations.length ? (
                                    m(ConversationList, {
                                        list: conversations,
                                        action: ask,
                                        size: "small",
                                        asking: transient.asking,
                                    })
                                ) : (
                                    <div class="vp:sh-empty-notice">
                                        <i class={$A.icons.ui.databaseHand} />
                                        <span>{$L.l609}</span>
                                    </div>
                                )}
                            </div>
                            {m(ScrollThumb, { padding: -10 })}
                        </div>
                        {m(ChatInput, {
                            hub,
                            transient,
                            action: ask,
                            size: "small",
                            busy: !currentRepositoryID,
                            disabled: !currentRepositoryID,
                            placeholder: hub.waiting
                                ? $L.l594 //Connecting
                                : !hub.connected
                                  ? $L.l596 //Not connected
                                  : !currentRepositoryID
                                    ? $L.l607 //Setting environment
                                    : transient.asking
                                      ? $L.l595 //Working
                                      : $L.l584, //Ask to generate or correct
                        })}
                    </div>
                </div>
            );
        },
    };
};
