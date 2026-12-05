import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { VoiceBar, VoiceMicButton, VoiceTalkButton, releaseVoice } from "@elements/VoiceInput";
import { createMentions, MentionList, searchData, type MentionHit } from "@elements/Mentions";

/**
 * "Ask PulseIQ while you edit": one right-side panel for every editor (semantics YAML, wiki pages, WorkIQ documents,
 * Explorer SQL). Same width, header, suggestions, running log and composer (with dictation) everywhere; each host
 * keeps its own prompts, endpoints and review/apply flow. Styles: styles/assistant.css.
 */

export type AssistantEntry = {
    ask: string;
    status: "busy" | "done" | "error";
    /** what PulseIQ did (done) or why it failed (error) */
    summary?: string;
};
export type AssistantSuggestion = { icon: string; label: string; onclick: () => void; disabled?: boolean };

export interface AssistantComposer {
    value: string;
    onInput: (value: string) => void;
    onSend: () => void;
    busy?: boolean;
    disabled?: boolean;
    placeholder?: string;
    /** scope the ask to what is selected in the editor (shown only while something is selected) */
    selection?: { label: string; on: boolean; toggle: () => void } | null;
    /** controls at the bottom-left (WorkIQ's sources) */
    tools?: m.Children;
    /** inside the box, above the text (WorkIQ's "@" references and suggestions) */
    above?: m.Children;
    /** the host's own keys first ("@" suggestions); true when it handled the key */
    onKeyDown?: (e: KeyboardEvent, box: HTMLTextAreaElement) => boolean | void;
    /** after typing or moving the caret (WorkIQ looks for "@") */
    onType?: (box: HTMLTextAreaElement) => void;
    /** hands-free voice chat, where the host reads answers aloud */
    onTalk?: () => void;
    onEscape?: () => void;
    onTextarea?: (box: HTMLTextAreaElement) => void;
    /** a small line under the box */
    note?: m.Children;
    /**
     * "@": Data (products; a host may search more) and People. On by default; onPick says what a pick means to the
     * host (a product becomes data context); the text always gets "@Name ". false turns it off.
     */
    mentions?: false | { search?: (q: string) => Promise<Array<MentionHit>>; onPick?: (hit: MentionHit) => void };
}

/** The composer: auto-growing text, Enter sends / Shift+Enter new line, Esc closes, mic (dictation), send. */
export const AssistantComposer: m.ClosureComponent<AssistantComposer> = ({ attrs: first }) => {
    const key = {};
    let box: HTMLTextAreaElement | undefined,
        cur = first;
    const mentions = createMentions({ data: (q) => ((cur.mentions || undefined)?.search ?? searchData)(q) });
    const pick = (hit: MentionHit) => {
        const { value, caret } = mentions.apply(box?.value ?? cur.value, hit);
        cur.onInput(value);
        cur.mentions && cur.mentions.onPick?.(hit);
        if (box) box.value = value;
        requestAnimationFrame(() => (box?.focus(), box?.setSelectionRange(caret, caret), grow()));
    };
    const grow = () => {
        if (!box) return;
        box.style.height = "auto";
        box.style.height = Math.min(box.scrollHeight, 192) + "px";
        box.style.overflowY = box.scrollHeight > 192 ? "auto" : "hidden";
    };
    return {
        onupdate: grow,
        onremove: () => releaseVoice(key),
        view: ({ attrs: a }) => {
            cur = a;
            const canSend = !a.busy && !a.disabled && !!a.value.trim();
            return (
                <div data-assistant-composer>
                    <div data-assistant-box data-disabled={a.disabled ? "" : undefined}>
                        {a.selection && (
                            <button
                                type="button"
                                data-assistant-scope
                                aria-pressed={a.selection.on ? "true" : "false"}
                                onclick={a.selection.toggle}
                            >
                                <i
                                    class={
                                        a.selection.on
                                            ? "vp:i-[solar--check-square-linear]"
                                            : "vp:i-[solar--square-linear]"
                                    }
                                />
                                {a.selection.label}
                            </button>
                        )}
                        {a.mentions !== false && m(MentionList, { state: mentions.state, onPick: pick })}
                        {a.above}
                        {m(VoiceBar, { owner: key })}
                        <textarea
                            rows={1}
                            data-gramm="false"
                            placeholder={a.placeholder ?? $L.l2111}
                            value={a.value}
                            disabled={a.disabled}
                            aria-label={a.placeholder ?? $L.l2111}
                            oncreate={({ dom }) => {
                                box = dom as HTMLTextAreaElement;
                                a.onTextarea?.(box);
                                grow();
                            }}
                            oninput={(e: Event) => {
                                a.onInput((e.target as HTMLTextAreaElement).value);
                                grow();
                                a.mentions !== false && mentions.find(e.target as HTMLTextAreaElement);
                                a.onType?.(e.target as HTMLTextAreaElement);
                            }}
                            onclick={(e: Event) => {
                                a.mentions !== false && mentions.find(e.target as HTMLTextAreaElement);
                                a.onType?.(e.target as HTMLTextAreaElement);
                            }}
                            onblur={() => setTimeout(() => (mentions.close(), m.redraw()), 150)}
                            onkeydown={(e: KeyboardEvent) => {
                                // the composer owns its typing: page shortcuts (editor keys, grid keys) must not see it;
                                // ⌘/Ctrl combinations still reach the app (⌘K search)
                                e.metaKey || e.ctrlKey || e.stopPropagation();
                                if (a.mentions !== false && mentions.key(e, pick)) return;
                                if (a.onKeyDown?.(e, e.target as HTMLTextAreaElement)) return;
                                if (e.key == "Escape") return void a.onEscape?.();
                                if (e.key != "Enter" || e.shiftKey || e.isComposing) return;
                                e.preventDefault();
                                canSend && a.onSend();
                            }}
                        />
                        <div data-assistant-row>
                            {a.tools}
                            <span class="vp:grow" />
                            {m(VoiceMicButton, {
                                owner: key,
                                disabled: a.busy || a.disabled,
                                onText: (text) => {
                                    a.onInput([a.value.trim(), text].filter(Boolean).join(" "));
                                    requestAnimationFrame(() => (box?.focus(), grow()));
                                },
                            })}
                            {a.onTalk && m(VoiceTalkButton, { owner: key, onTalk: a.onTalk, disabled: a.busy })}
                            <button
                                type="button"
                                data-assistant-send
                                class={`vp:btn vp:btn-circle vp:btn-sm ${a.busy ? "vp:btn-neutral" : "vp:btn-primary"}`}
                                disabled={!canSend}
                                title={$L.l299}
                                aria-label={$L.l299}
                                onclick={() => a.onSend()}
                            >
                                <i class={a.busy ? $A.icons.ui.spinnerRing : `${$A.icons.ui.arrowUp} vp:text-base`} />
                            </button>
                        </div>
                    </div>
                    {a.note && <small data-assistant-note>{a.note}</small>}
                </div>
            );
        },
    };
};

export interface AssistantPanel {
    /** "PulseIQ · <context>" */
    context: string;
    onClose: () => void;
    intro?: m.Children;
    suggestions?: Array<AssistantSuggestion>;
    /** under the suggestions while empty */
    tip?: m.Children;
    /** the running log of asks (form-style hosts: semantics, wiki) */
    log?: Array<AssistantEntry>;
    /** a conversation (chat-style hosts: WorkIQ, Explorer); replaces the empty state once it has content */
    body?: m.Children;
    empty?: boolean;
    /** extra header buttons (new conversation) */
    actions?: m.Children;
    /** between the scrolling part and the composer (WorkIQ's selection actions) */
    above?: m.Children;
    /** absolutely placed over the panel (pickers) */
    overlay?: m.Children;
    composer?: AssistantComposer;
    /** a host's own composer instead (Explorer keeps the main PulseIQ ChatInput) */
    composerSlot?: m.Children;
    /** focus the composer when the panel opens (default true) */
    autofocus?: boolean;
    scroller?: (dom: HTMLElement) => void;
    /** host markers kept for its CSS and tests, e.g. { "data-sql-assistant": "" } */
    marks?: Record<string, string>;
}

export const AssistantPanel: m.Component<AssistantPanel> = {
    oncreate: ({ dom, attrs }) => {
        if (attrs.autofocus === false) return;
        requestAnimationFrame(() => (dom as HTMLElement).querySelector<HTMLTextAreaElement>("textarea:not([disabled])")?.focus());
    },
    view: ({ attrs: a }) => {
        const log = a.log ?? [],
            empty = a.empty ?? (!log.length && !a.body),
            chips = a.suggestions?.length ? (
                <div data-assistant-suggestions data-compact={empty ? undefined : ""}>
                    {!empty && <small>{$L.l6356}</small>}
                    {a.suggestions.map((s) => (
                        <button type="button" disabled={s.disabled} onclick={s.onclick}>
                            <i class={s.icon} />
                            <span>{s.label}</span>
                        </button>
                    ))}
                </div>
            ) : null;
        return (
            <aside
                data-assistant
                role="complementary"
                aria-label={`${$L.l6357}: ${a.context}`}
                {...(a.marks ?? {})}
                onkeydown={(e: KeyboardEvent) => {
                    // a block body on purpose: Mithril cancels the key when a handler returns false (typing did nothing)
                    if (e.key == "Escape" && !e.defaultPrevented && (e.target as HTMLElement).tagName != "TEXTAREA") a.onClose();
                }}
            >
                <header data-assistant-head>
                    <i class={`${$A.icons.ui.sparkleFill} vp:text-primary`} />
                    <b>
                        PulseIQ <span>· {a.context}</span>
                    </b>
                    <span class="vp:grow" />
                    {a.actions}
                    <button
                        type="button"
                        data-assistant-close
                        class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm"
                        title={$L.l6350}
                        aria-label={$L.l6350}
                        onclick={() => void a.onClose()}
                    >
                        <i class={$A.icons.ui.cancelX} />
                    </button>
                </header>
                <div data-assistant-scroll oncreate={({ dom }) => a.scroller?.(dom as HTMLElement)}>
                    {empty ? (
                        <div data-assistant-empty>
                            {a.intro && <p data-assistant-intro>{a.intro}</p>}
                            {chips}
                            {a.tip && <small data-assistant-tip>{a.tip}</small>}
                        </div>
                    ) : (
                        <>
                            {log.length > 0 && (
                                <ol data-assistant-log aria-live="polite">
                                    {log.map((x) => (
                                        <li data-status={x.status}>
                                            <i
                                                class={
                                                    x.status == "busy"
                                                        ? "vp:i-[svg-spinners--ring-resize]"
                                                        : x.status == "done"
                                                          ? "vp:i-[solar--check-circle-linear]"
                                                          : "vp:i-[solar--danger-circle-linear]"
                                                }
                                            />
                                            <span>
                                                <b>{x.ask.length > 90 ? x.ask.slice(0, 90) + "…" : x.ask}</b>
                                                {x.status == "error" ? (
                                                    <small>
                                                        {$L.l6360}
                                                        {x.summary ? `: ${x.summary}` : ""}
                                                    </small>
                                                ) : (
                                                    x.summary && <small>{x.summary}</small>
                                                )}
                                            </span>
                                        </li>
                                    ))}
                                </ol>
                            )}
                            {a.body}
                            {!a.body && chips}
                        </>
                    )}
                </div>
                {a.above}
                {a.overlay}
                {a.composerSlot ?? (a.composer && m(AssistantComposer, { ...a.composer, onEscape: a.composer.onEscape ?? a.onClose }))}
            </aside>
        );
    },
};

/** The toolbar button that opens the panel: sparkle + "Ask PulseIQ", soft primary, pressed while open. */
export const AssistantToggle: m.Component<{ open: boolean; onclick: () => void; disabled?: boolean; marks?: Record<string, string> }> = {
    view: ({ attrs: { open, onclick, disabled, marks } }) => (
        <button
            type="button"
            data-assistant-toggle
            {...(marks ?? {})}
            aria-pressed={open ? "true" : "false"}
            disabled={disabled}
            class="vp:btn vp:btn-sm vp:rounded-full vp:btn-soft vp:btn-primary"
            onclick={onclick}
        >
            <i class={$A.icons.ui.sparkleFill} />
            {$L.l2118}
        </button>
    ),
};
