import m from "mithril";
import { PulseIqTeam } from "@modules/aichats/AnswerActions";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityPick } from "@elements/EntityPick";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";
import { BIBoardProfile } from "@modules/bi/BIBoardProfile";
import { RepositoryPick } from "@modules/repositories/RepositoryPick";
import { voice, canVoice, start as voiceStart, finish as voiceFinish, stop as voiceStop } from "@modules/aichats/voice";
import { connectors, connectorIcon, ConnectorsDialog } from "@modules/home/Connectors";

interface ChatInput {
    hub: VPTypeApp.HubInstance;
    transient: VPTypeAIChats.Transient;
    annex?: VPTypeAIChats.ChatAnnex;
    placeholder?: string;
    action?: () => void;
    size?: "small";
    disabled?: boolean;
    busy?: boolean;
    controls?: boolean;
    className?: string;
    onMount?: (ask: () => void, talk: () => void) => void;
    onAnnex?: () => void;
    /** the microphone (dictation) and, with onTalk, a hands-free voice chat */
    voice?: boolean;
    /** a voice chat question was sent (the caller reads the answer aloud and calls talk() to listen again) */
    onTalk?: () => void;
    /** the person's connected apps in the + menu (Gmail, Drive, Calendar, Microsoft 365, MCP servers) */
    connectors?: boolean;
    /** files to work from (PulseBI: a Power BI / Tableau dashboard or a screenshot to rebuild): a paperclip and chips */
    attachments?: ChatAttachments;
}

export type ChatAttachment = {
    name: string;
    /** reading | ready | error */
    status: "reading" | "ready" | "error";
    /** what was found ("Power BI · 2 pages · 8 visuals"), or why it couldn't be read */
    detail?: string;
    icon?: string;
};
export type ChatAttachments = {
    items: Array<ChatAttachment>;
    /** the file picker's accept list */
    accept: string;
    title?: string;
    onAdd: (files: Array<File>) => void;
    onRemove: (index: number) => void;
};

const CloseModeSource: m.Component<{ action: () => void }> = {
    view: ({ attrs: { action } }) =>
        m(FloatingPopper, {
            options: { mode: "tooltip" },
            anchor: <em class={$A.icons.ui.cancelX} onclick={action} />,
            content: $L.l080,
        }),
};

export const ChatInput: m.ClosureComponent<ChatInput> = ({
    attrs: { action, onMount, onAnnex, onTalk, transient: attrsTransient },
}) => {
    let textarea: HTMLInputElement,
        maxHeight = 0,
        /** "@" typed: the data products whose name matches what follows it */
        mention = null as null | { at: number; q: string; hits: Array<{ id: string; name: string; subtitle?: string }>; index: number; loading: boolean },
        mentionTimer: number | undefined;
    /** the text up to the caret ends with "@name…": look the name up among data products */
    const findMention = () => {
        const before = textarea.value.slice(0, textarea.selectionStart ?? textarea.value.length);
        const mt = before.match(/(^|\s)@([^@\n]{0,40})$/);
        if (!mt) return void (mention = null);
        const q = mt[2];
        mention = { at: before.length - q.length - 1, q, hits: mention?.hits ?? [], index: 0, loading: true };
        clearTimeout(mentionTimer);
        mentionTimer = window.setTimeout(async () => {
            const hits: any = await $U.http
                .query({ method: "GET", url: "/workiq/mentions", params: { q: q.trim() || "360" }, background: true } as any)
                .catch(() => []);
            if (mention?.q != q) return;
            mention.hits = (Array.isArray(hits) ? hits : (hits?.data ?? [])).filter((h: any) => h?.kind == "product" && h?.id && h?.name).slice(0, 8);
            mention.loading = false;
            m.redraw();
        }, 160);
    };
    /** a product picked after "@": its name goes in the question and the chat is pinned to it */
    const pickMention = (annex: VPTypeAIChats.ChatAnnex | undefined, hit: { id: string; name: string }) => {
        const mn = mention;
        if (!mn) return;
        const after = textarea.value.slice(mn.at + 1 + mn.q.length).replace(/^\s+/, "");
        textarea.value = `${textarea.value.slice(0, mn.at)}@${hit.name} ${after}`;
        transient.html = textarea.value.trim();
        if (annex) {
            annex.source = { from: "product", entity: { id: Number(hit.id) || hit.id, name: hit.name } as any };
            // no onAnnex: the + menu's product introduction would keep the composer busy mid-question
            annex.mode == "enterprise" && delete annex.mode;
        }
        mention = null;
        const caret = mn.at + hit.name.length + 2;
        requestAnimationFrame(() => (textarea.focus(), textarea.setSelectionRange(caret, caret)));
    };
    const stores = { products: {}, connections: {}, biboards: {} },
        ask = () => {
            action?.();
            textarea.value = "";
            setHeight();
        },
        /** dictation: the words go into the input, after what is already typed */
        dictate = () =>
            voice.phase == "listening"
                ? voiceFinish()
                : voiceStart("dictate", (text) => {
                      textarea.value = [textarea.value.trim(), text].filter(Boolean).join(" ");
                      transient.html = textarea.value.trim();
                      setHeight();
                      textarea.focus();
                  }),
        /** voice chat: each spoken question is sent by itself */
        talk = () =>
            voiceStart("talk", (text) => {
                textarea.value = text;
                transient.html = text;
                ask();
                onTalk?.();
            }),
        transient = attrsTransient,
        setHeight = () => {
            textarea.style.height = "auto"; //Reset before setting new value
            textarea.style.height = textarea.scrollHeight + "px";
            textarea.style.overflowY = textarea.scrollHeight > maxHeight ? "scroll" : "hidden";
        };
    return {
        oncreate: () => onMount?.(ask, talk),
        onremove: () => voice.phase != "idle" && voiceStop(true),
        view: ({
            attrs: {
                annex,
                hub,
                size,
                busy,
                transient,
                disabled,
                className = "",
                controls = true,
                placeholder = $L.l591,
                voice: withVoice = false,
                connectors: withConnectors = false,
                onTalk: canTalk,
                attachments,
            },
        }) => {
            const isAsking = transient.asking,
                isBusy = isAsking || hub.waiting || busy,
                isInactive = $V.api.isProto ? false : disabled || hub.waiting || !hub.connected,
                isEnterprise = annex?.mode == "enterprise",
                isAuto = !!annex?.auto && !annex.mode && !annex.source,
                listening = voice.phase == "listening",
                isWebsearch = annex?.mode == "websearch",
                // deep research researches a data product: the one picked, or (Auto) the one the supervisor routes to
                isProductChat = annex?.source?.from == "product",
                canResearch = isProductChat || isAuto,
                isResearch = canResearch && !!annex?.research;
            return (
                <fieldset
                    data-chat-size={size}
                    class={`ChatInput ${isBusy ? "vp:skeleton" : "vp:bg-base-100"} ${className}`.trim()}
                    disabled={isInactive}
                    data-droppable={!!attachments}
                    ondragover={(e: DragEvent) => attachments && e.dataTransfer?.types.includes("Files") && (e.preventDefault(), true)}
                    ondrop={(e: DragEvent) => {
                        if (!attachments || !e.dataTransfer?.files.length) return;
                        e.preventDefault();
                        attachments.onAdd(Array.from(e.dataTransfer.files));
                    }}
                >
                    <textarea
                        disabled={isAsking}
                        data-gramm={"false"}
                        data-gramm_editor={"false"}
                        data-enable-grammarly={"false"}
                        placeholder={placeholder}
                        oncreate={({ dom }) => {
                            textarea = dom as HTMLInputElement;
                            maxHeight = parseInt(window.getComputedStyle(textarea).maxHeight);
                            // a prompt handed over by the caller (e.g. typed on the dashboards page) shows ready to send
                            transient.html && !textarea.value && ((textarea.value = transient.html), setHeight());
                        }}
                        oninput={() => {
                            transient.html = textarea.value.trim();
                            setHeight();
                            findMention();
                        }}
                        onblur={() => setTimeout(() => ((mention = null), m.redraw()), 150)}
                        onkeydown={(event: KeyboardEvent) => {
                            // "@" suggestions: arrows move, Enter or Tab picks, Escape closes
                            const mn = mention;
                            if (mn?.hits.length && (event.key == "ArrowDown" || event.key == "ArrowUp")) {
                                event.preventDefault();
                                mn.index = (mn.index + (event.key == "ArrowDown" ? 1 : mn.hits.length - 1)) % mn.hits.length;
                                return;
                            }
                            if (mn?.hits.length && (event.key == "Enter" || event.key == "Tab")) {
                                event.preventDefault();
                                return pickMention(annex, mn.hits[mn.index]);
                            }
                            if (mn && event.key == "Escape") return void (mention = null);
                            // Enter sends, Shift+Enter adds a line (as in ChatGPT and Claude)
                            if (event.key !== "Enter" || event.shiftKey || event.isComposing) return;
                            event.preventDefault();
                            !isAsking && transient.html && ask();
                        }}
                    ></textarea>
                    {mention && (
                        <div data-mention-list data-chat-mentions>
                            {mention.loading && !mention.hits.length ? (
                                <small>{$L.l3018}</small>
                            ) : !mention.hits.length ? (
                                <small>
                                    {$L.l3020} “{mention.q}”
                                </small>
                            ) : (
                                mention.hits.map((h, i) => (
                                    <button
                                        type="button"
                                        data-active={i == mention!.index}
                                        onmousedown={(e: Event) => (e.preventDefault(), pickMention(annex, h))}
                                    >
                                        <i class="vp:i-[solar--widget-6-bold-duotone] vp:text-primary" />
                                        <span>
                                            <b>{h.name}</b>
                                            <small>{h.subtitle && h.subtitle != h.name ? h.subtitle : "Data product"}</small>
                                        </span>
                                    </button>
                                ))
                            )}
                        </div>
                    )}
                    {/** listening: the level meter and the words heard so far */}
                    {withVoice && voice.phase != "idle" && (
                        <div data-voice-bar data-phase={voice.phase}>
                            <span data-voice-meter aria-hidden="true">
                                {[0.55, 0.85, 1, 0.75, 0.5].map((k) => (
                                    <i style={`--h:${Math.max(0.14, Math.min(1, voice.level * k * 1.6)).toFixed(2)}`} />
                                ))}
                            </span>
                            <span data-voice-text>
                                {voice.phase == "transcribing"
                                    ? $L.l2814
                                    : voice.phase == "speaking"
                                      ? $L.l2815
                                      : voice.interim || (voice.mode == "talk" ? $L.l2816 : $L.l2817)}
                            </span>
                            {voice.phase == "listening" && voice.mode == "dictate" && (
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-circle vp:btn-primary vp:btn-sm"
                                    title={$L.l2049}
                                    onclick={() => voiceFinish()}
                                >
                                    <i class="vp:i-[solar--check-read-linear]" />
                                </button>
                            )}
                            <button
                                type="button"
                                class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm"
                                title={voice.talking ? $L.l2818 : $L.l2733}
                                onclick={() => voiceStop()}
                            >
                                <i class={$A.icons.ui.cancelX} />
                            </button>
                        </div>
                    )}
                    {/** Voice without the other controls (PulseBI's prompt): the microphone alone, in the box's corner */}
                    {!controls && withVoice && canVoice() && (
                        <span data-voice-buttons data-voice-solo>
                            <button
                                type="button"
                                data-voice-mic
                                data-active={listening && voice.mode == "dictate"}
                                disabled={isAsking}
                                class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm"
                                title={listening && voice.mode == "dictate" ? $L.l2820 : $L.l2821}
                                onclick={dictate}
                            >
                                <i class="vp:i-[solar--microphone-3-linear]" />
                            </button>
                        </span>
                    )}
                    {attachments && attachments.items.length > 0 && (
                        <ul data-chat-attachments>
                            {attachments.items.map((a, i) => (
                                <li data-status={a.status} title={a.detail ?? a.name}>
                                    <i
                                        class={
                                            a.status == "reading"
                                                ? $A.icons.ui.spinnerRing
                                                : a.status == "error"
                                                  ? "vp:i-[solar--danger-triangle-linear]"
                                                  : (a.icon ?? "vp:i-[solar--file-check-linear]")
                                        }
                                    />
                                    <span>
                                        <b>{a.name}</b>
                                        {a.detail && <small>{a.detail}</small>}
                                    </span>
                                    <button type="button" aria-label={$L.l2918} onclick={() => attachments.onRemove(i)}>
                                        <i class={$A.icons.ui.cancelX} />
                                    </button>
                                </li>
                            ))}
                        </ul>
                    )}
                    {controls && (
                        <div>
                            {/** Attach: files to work from */}
                            {attachments && (
                                <label data-chat-attach class="vp:btn vp:btn-circle vp:btn-ghost vp:text-lg" title={attachments.title}>
                                    <i class="vp:i-[solar--paperclip-linear]" />
                                    <input
                                        type="file"
                                        multiple
                                        accept={attachments.accept}
                                        hidden
                                        onchange={(e: Event) => {
                                            const el = e.target as HTMLInputElement;
                                            attachments.onAdd(Array.from(el.files ?? []));
                                            el.value = "";
                                        }}
                                    />
                                </label>
                            )}
                            {/** Annex (Modes & Sources) */}
                            {annex && (
                                <>
                                    {/** Set */}
                                    {m(FloatingPopper, {
                                        anchor: (
                                            <button class="vp:btn vp:btn-circle vp:text-lg">
                                                <i class={$A.icons.ui.plusThin} />
                                            </button>
                                        ),
                                        items: [
                                            {
                                                id: "tooltip",
                                                mode: "tooltip",
                                                placement: "left",
                                                content: `${$L.l426} / ${$L.l371}`,
                                            },
                                            {
                                                id: "dropdown",
                                                placement: "top-start",
                                                arrow: true,
                                                content: (close) => (
                                                    <ul class="vp:sh-menu">
                                                        {/** Modes: switches, the menu stays open (Claude-style) */}
                                                        {annex.omit?.includes("enterprise") || (
                                                            <li>
                                                                <button
                                                                    data-menu-toggle
                                                                    onclick={() => {
                                                                        annex.mode = isEnterprise
                                                                            ? undefined
                                                                            : "enterprise";
                                                                        delete annex.source;
                                                                        onAnnex?.();
                                                                    }}
                                                                >
                                                                    <i class={$A.icons.ui.building} />
                                                                    <span>{$L.l424}</span>
                                                                    <span
                                                                        data-switch
                                                                        data-on={isEnterprise ? "" : undefined}
                                                                    />
                                                                </button>
                                                            </li>
                                                        )}
                                                        {annex.omit?.includes("websearch") || (
                                                            <li>
                                                                <button
                                                                    data-menu-toggle
                                                                    onclick={() => {
                                                                        annex.mode = isWebsearch
                                                                            ? undefined
                                                                            : "websearch";
                                                                        onAnnex?.();
                                                                    }}
                                                                >
                                                                    <i class={$A.icons.ui.globe} />
                                                                    <span>{$L.l423}</span>
                                                                    <span
                                                                        data-switch
                                                                        data-on={isWebsearch ? "" : undefined}
                                                                    />
                                                                </button>
                                                            </li>
                                                        )}
                                                        {canResearch && (
                                                            <li>
                                                                <button
                                                                    data-menu-toggle
                                                                    title={$L.l1793}
                                                                    onclick={() => {
                                                                        annex.research = !isResearch;
                                                                        onAnnex?.();
                                                                    }}
                                                                >
                                                                    <i class="vp:i-[hugeicons--search-visual]" />
                                                                    <span>{$L.l1792}</span>
                                                                    <span
                                                                        data-switch
                                                                        data-on={isResearch ? "" : undefined}
                                                                    />
                                                                </button>
                                                            </li>
                                                        )}
                                                        <li data-menu-divider />
                                                        {/** Connectors: one row, the apps in a flyout */}
                                                        {withConnectors && (
                                                            <li>
                                                                {m(FloatingPopper, {
                                                                    options: { placement: "right-start" },
                                                                    anchor: (
                                                                        <button data-menu-flyout>
                                                                            <i class="vp:i-[hugeicons--plug-socket]" />
                                                                            <span>{$L.l2876}</span>
                                                                            <span data-app-stack>
                                                                                {connectors.connected
                                                                                    .filter(
                                                                                        (c) => c.status == "connected",
                                                                                    )
                                                                                    .slice(0, 3)
                                                                                    .map((c) => (
                                                                                        <i
                                                                                            class={
                                                                                                connectorIcon[
                                                                                                    c.provider
                                                                                                ] ??
                                                                                                connectorIcon.custom
                                                                                            }
                                                                                        />
                                                                                    ))}
                                                                            </span>
                                                                            <i
                                                                                data-flyout-chevron
                                                                                class="vp:i-[solar--alt-arrow-right-linear]"
                                                                            />
                                                                        </button>
                                                                    ),
                                                                    content: (closeFlyout) => {
                                                                        const apps = connectors.connected.filter(
                                                                            (c) => c.status == "connected",
                                                                        );
                                                                        return (
                                                                            <div data-connectors-flyout>
                                                                                <ul class="vp:sh-menu">
                                                                                    {apps.map((c) => (
                                                                                        <li
                                                                                            data-app-status
                                                                                            title={
                                                                                                c.account
                                                                                                    ? `${c.name} · ${c.account}`
                                                                                                    : c.name
                                                                                            }
                                                                                        >
                                                                                            <span data-app-tile>
                                                                                                <i
                                                                                                    class={
                                                                                                        connectorIcon[
                                                                                                            c.provider
                                                                                                        ] ??
                                                                                                        connectorIcon.custom
                                                                                                    }
                                                                                                />
                                                                                            </span>
                                                                                            <span data-app-name>
                                                                                                <b>{c.name}</b>
                                                                                                {c.account && (
                                                                                                    <small>
                                                                                                        {c.account}
                                                                                                    </small>
                                                                                                )}
                                                                                            </span>
                                                                                            <span
                                                                                                data-app-ok
                                                                                                aria-label={$L.l1073}
                                                                                            />
                                                                                        </li>
                                                                                    ))}
                                                                                    {!!apps.length && (
                                                                                        <li data-flyout-note>
                                                                                            <small>{$L.l2898}</small>
                                                                                        </li>
                                                                                    )}
                                                                                    {!apps.length && (
                                                                                        <li data-flyout-empty>
                                                                                            <span data-logo-row>
                                                                                                {[
                                                                                                    "gmail",
                                                                                                    "google-drive",
                                                                                                    "google-calendar",
                                                                                                    "microsoft-365",
                                                                                                    "atlassian",
                                                                                                    "notion",
                                                                                                ].map((k) => (
                                                                                                    <i
                                                                                                        class={
                                                                                                            connectorIcon[
                                                                                                                k
                                                                                                            ]
                                                                                                        }
                                                                                                    />
                                                                                                ))}
                                                                                            </span>
                                                                                            <small>{$L.l2896}</small>
                                                                                        </li>
                                                                                    )}
                                                                                    <li data-menu-divider />
                                                                                    <li>
                                                                                        <button
                                                                                            onclick={() => (
                                                                                                closeFlyout(),
                                                                                                close(),
                                                                                                $U.dialog.open(
                                                                                                    ConnectorsDialog,
                                                                                                    {},
                                                                                                )
                                                                                            )}
                                                                                        >
                                                                                            <i class="vp:i-[solar--add-circle-linear]" />
                                                                                            <span>
                                                                                                {apps.length
                                                                                                    ? $L.l2894
                                                                                                    : $L.l2897}
                                                                                            </span>
                                                                                        </button>
                                                                                    </li>
                                                                                </ul>
                                                                            </div>
                                                                        );
                                                                    },
                                                                })}
                                                            </li>
                                                        )}
                                                        {/** Product */}
                                                        {annex.omit?.includes("product") ||
                                                            !$U.auth.can(
                                                                $A.permissions.productsList,
                                                                $A.scopes.products,
                                                            ) || (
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
                                                                        disable: (product) =>
                                                                            (annex.source?.entity as any)?.id ==
                                                                            product.id,
                                                                        profiles: {
                                                                            floating: {
                                                                                onclick: (product) => {
                                                                                    annex.source = {
                                                                                        from: "product",
                                                                                        entity: product as VPTypeProducts.CompoundLight,
                                                                                    };
                                                                                    annex.mode == "enterprise" &&
                                                                                        delete annex.mode;
                                                                                    close();
                                                                                    onAnnex?.();
                                                                                },
                                                                            },
                                                                        },
                                                                    })}
                                                                </li>
                                                            )}
                                                        {/** Repository */}
                                                        {annex.omit?.includes("repository") ||
                                                            !$U.auth.can(
                                                                $A.permissions.connectionsList,
                                                                $A.scopes.connections,
                                                            ) || (
                                                                <li>
                                                                    {m(RepositoryPick, {
                                                                        arrow: true,
                                                                        store: stores.connections,
                                                                        placement: "right",
                                                                        anchor: (
                                                                            <button class="vp:sh-menu-arrow">
                                                                                <i class={$A.icons.ui.library} />
                                                                                {$L.l042}
                                                                            </button>
                                                                        ),
                                                                        disable: (repository) =>
                                                                            (annex.source?.entity as any)?.id ==
                                                                            repository.id,
                                                                        onclick: (repository, { isFoundation }) => {
                                                                            if (isFoundation) {
                                                                                annex.source = {
                                                                                    from: "repository",
                                                                                    entity: repository as VPTypeRepositories.RepositoryCompound,
                                                                                };
                                                                                annex.mode == "enterprise" &&
                                                                                    delete annex.mode;
                                                                                close();
                                                                                onAnnex?.();
                                                                            }
                                                                        },
                                                                    })}
                                                                </li>
                                                            )}
                                                        {/** BI Widget */}
                                                        {annex.omit?.includes("biwidget") ||
                                                            !$U.auth.can($A.permissions.biBoardsList, $A.scopes.bi) || (
                                                                <li>
                                                                    {m(EntityPick, {
                                                                        arrow: true,
                                                                        store: stores.biboards,
                                                                        placement: "right",
                                                                        path: $V.api.endpoints.bi.collection,
                                                                        from: "biboard",
                                                                        anchor: (
                                                                            <button class="vp:sh-menu-arrow">
                                                                                <i class={$A.icons.ui.chartHistogram} />
                                                                                {$L.l592}
                                                                            </button>
                                                                        ),
                                                                        item: (biboard) => {
                                                                            biboard._stateWidgets ||
                                                                                (biboard._stateWidgets =
                                                                                    $U.http.collection({
                                                                                        path: $V.api.endpoints.bi
                                                                                            .widgets,
                                                                                        params: {
                                                                                            from: "biboard",
                                                                                            entity: biboard.id,
                                                                                        },
                                                                                    }));
                                                                            return m(EntityPick, {
                                                                                store: biboard,
                                                                                placement: "right",
                                                                                path: $V.api.endpoints.bi.document,
                                                                                params: { id: biboard.id },
                                                                                from: "biwidget",
                                                                                attached: "widgets",
                                                                                anchor: m(BIBoardProfile, {
                                                                                    entity: biboard as VPTypeBI.BoardLight,
                                                                                    profile: {
                                                                                        tooltip: false,
                                                                                        link: false,
                                                                                        arrow: true,
                                                                                    },
                                                                                }),
                                                                                disable: (widget) =>
                                                                                    (annex.source?.entity as any)?.id ==
                                                                                    widget.id,
                                                                                profiles: {
                                                                                    floating: {
                                                                                        onclick: (widget) => {
                                                                                            annex.source = {
                                                                                                from: "biwidget",
                                                                                                entity: widget as VPTypeBI.WidgetCompound,
                                                                                            };
                                                                                            annex.mode ==
                                                                                                "enterprise" &&
                                                                                                delete annex.mode;
                                                                                            close();
                                                                                            onAnnex?.();
                                                                                        },
                                                                                    },
                                                                                },
                                                                            });
                                                                        },
                                                                    })}
                                                                </li>
                                                            )}
                                                    </ul>
                                                ),
                                            },
                                        ],
                                    })}
                                    {/** Auto: the supervisor picks data products, enterprise search or the web per question */}
                                    {isAuto && (
                                        <div data-mode-source data-mode-auto title={$L.l2819}>
                                            <i class="vp:i-[hugeicons--ai-magic]" />
                                            <span>{$L.l1852}</span>
                                        </div>
                                    )}
                                    {/** Mode - Enterprise */}
                                    {isEnterprise && (
                                        <div data-mode-source>
                                            <i class={$A.icons.ui.building} />
                                            <span>{$L.l424}</span>
                                            {m(CloseModeSource, { action: () => (annex.mode = undefined) })}
                                        </div>
                                    )}
                                    {/** Source*/}
                                    {annex.source && (
                                        <div data-mode-source>
                                            {m(CloseModeSource, { action: () => (annex.source = undefined) })}
                                            <span>
                                                {$A.safe.label("entities", annex.source?.from || annex.mode, $L.l268)}
                                                {annex.source ? ": " : ""}
                                            </span>
                                            {annex.source &&
                                                m(EntityProfile, { source: annex.source, profile: { mini: true } })}
                                        </div>
                                    )}
                                    {/** Deep research: a visible on/off switch in product chats */}
                                    {canResearch && (
                                        <button
                                            type="button"
                                            data-research-toggle
                                            aria-pressed={isResearch ? "true" : "false"}
                                            title={isAuto ? $L.l5346 : $L.l1793}
                                            onclick={() => (annex.research = !isResearch)}
                                        >
                                            <i class="vp:i-[hugeicons--search-visual]" />
                                            <span>{$L.l1792}</span>
                                        </button>
                                    )}
                                    {/** Monitor & Benchmark for the people who manage the data product */}
                                    {isProductChat && $U.auth.can($A.permissions.productUpdate, $A.scopes.products) && (
                                        <button
                                            type="button"
                                            data-research-toggle
                                            title={$L.l1818}
                                            onclick={() =>
                                                $U.dialog.open(PulseIqTeam, {
                                                    productId: (annex.source as any)?.entity?.id,
                                                    productName: (annex.source as any)?.entity?.name,
                                                })
                                            }
                                        >
                                            <i class="vp:i-[hugeicons--view]" />
                                            <span>{$L.l1819}</span>
                                        </button>
                                    )}
                                    {/** Mode - Websearch */}
                                    {isWebsearch && (
                                        <div data-mode-source>
                                            <i class={$A.icons.ui.globe} />
                                            <span>{$L.l423}</span>
                                            {m(CloseModeSource, { action: () => (annex.mode = undefined) })}
                                        </div>
                                    )}
                                </>
                            )}
                            {/** Voice: dictate, and a hands-free voice chat */}
                            {withVoice && canVoice() && (
                                <span data-voice-buttons class="vp:ml-auto">
                                    <button
                                        type="button"
                                        data-voice-mic
                                        data-active={listening && voice.mode == "dictate"}
                                        disabled={isAsking || voice.talking}
                                        class="vp:btn vp:btn-circle vp:btn-ghost vp:text-lg"
                                        title={listening && voice.mode == "dictate" ? $L.l2820 : $L.l2821}
                                        onclick={dictate}
                                    >
                                        <i class="vp:i-[solar--microphone-3-linear]" />
                                    </button>
                                    {canTalk && (
                                        <button
                                            type="button"
                                            data-voice-talk
                                            data-active={voice.talking}
                                            disabled={isAsking && !voice.talking}
                                            class="vp:btn vp:btn-circle vp:text-lg"
                                            title={voice.talking ? $L.l2818 : $L.l2822}
                                            onclick={() => (voice.talking ? voiceStop() : talk())}
                                        >
                                            <i
                                                class={
                                                    voice.talking
                                                        ? "vp:i-[solar--stop-circle-linear]"
                                                        : "vp:i-[solar--soundwave-linear]"
                                                }
                                            />
                                        </button>
                                    )}
                                </span>
                            )}
                            {/** Ask & Stop */}
                            {m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button
                                        disabled={!isAsking && !transient.html}
                                        class={`vp:btn ${withVoice && canVoice() ? "" : "vp:ml-auto"} vp:btn-circle vp:text-base ${isAsking ? "vp:btn-neutral" : "vp:btn-primary"}`}
                                        onclick={() => {
                                            /* Stop */
                                            if (isAsking) {
                                                //Do stopping here
                                            } else {
                                                /** Ask */
                                                ask();
                                            }
                                        }}
                                    >
                                        <i
                                            class={
                                                isAsking
                                                    ? `${$A.icons.ui.squareRounded} vp:text-sm`
                                                    : `${$A.icons.ui.arrowUp} vp:text-lg`
                                            }
                                        />
                                    </button>
                                ),
                                content: <p>{isAsking ? $L.l302 : $L.l299}</p>,
                            })}
                        </div>
                    )}
                </fieldset>
            );
        },
    };
};
