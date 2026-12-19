import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import Image from "@tiptap/extension-image";
import StarterKit from "@tiptap/starter-kit";
import Superscript from "@tiptap/extension-superscript";
import Subscript from "@tiptap/extension-subscript";
import TextAlign from "@tiptap/extension-text-align";
import { FloatingPopper } from "@elements/FloatingPopper";
import { Editor, Extension } from "@tiptap/core";
import { TableKit } from "@tiptap/extension-table";
import { TaskItem, TaskList } from "@tiptap/extension-list";
import { TextStyle, Color, BackgroundColor } from "@tiptap/extension-text-style";
import { NodeSelection, Plugin, PluginKey } from "@tiptap/pm/state";
import { Decoration, DecorationSet } from "@tiptap/pm/view";
import type { Placement } from "@floating-ui/dom";

const SelectionHighlight = Extension.create({
    name: "selectionHighlight",
    addProseMirrorPlugins() {
        return [
            new Plugin({
                key: new PluginKey("selectionHighlight"),
                props: {
                    decorations(state) {
                        const { from, to, empty } = state.selection;
                        if (empty) return DecorationSet.empty;
                        return DecorationSet.create(state.doc, [
                            Decoration.inline(from, to, {
                                "data-editor-selected": "",
                            }),
                        ]);
                    },
                },
            }),
        ];
    },
});

// The bundled resizable node view reuses the same <img> element across updates
// but never re-syncs its attributes, so changing an image's src/alt/title is
// silently ignored until the node is deleted and re-inserted. Wrap the node
// view's update to push attribute changes onto the rendered <img>.
const EditorImage = Image.extend({
    addNodeView() {
        const render = this.parent?.();
        if (!render) return null;
        return (props) => {
            const nodeView = render(props);
            const update = nodeView.update?.bind(nodeView);
            nodeView.update = (node, decorations, innerDecorations) => {
                const handled = update ? update(node, decorations, innerDecorations) : true;
                if (handled) {
                    const img = (nodeView.dom as HTMLElement).querySelector("img");
                    if (img) {
                        const { src, alt, title } = node.attrs;
                        if (src != null && img.getAttribute("src") !== src) img.setAttribute("src", src);
                        img.setAttribute("alt", alt ?? "");
                        title == null ? img.removeAttribute("title") : img.setAttribute("title", title);
                    }
                }
                return handled;
            };
            return nodeView;
        };
    },
});

const colors = [
    "--color-base-content",
    "--color-ash",
    "--color-primary",
    "--color-secondary",
    "--color-tertiary",
    "--color-success",
    "--color-warning",
    "--color-error",
    "--color-info",
    "--color-accent",
];

interface EditorText {
    content?: string;
    disabled?: boolean;
    controls?: (editor: Editor) => void;
    onMount?: (editor: Editor) => void;
    onUnmount?: () => void;
    /** more TipTap extensions for this editor (a page's own block types) */
    extensions?: Array<any>;
    /** an "Insert" menu in the toolbar: each item runs against the editor (for example Data block on a wiki page) */
    inserts?: Array<{ label: string; icon: string; run: (editor: Editor) => void }>;
    float?: {
        anchor: (dom: Element) => HTMLElement;
        margin?: number;
        placement?: Placement;
    };
    className?: string;
}

export const EditorText: m.ClosureComponent<EditorText> = ({ attrs: { onMount, extensions: more } }) => {
    let editor = null as null | Editor,
        link = "",
        cleanFloating = () => {},
        toolbar = null as null | {
            state: unknown;
            is: Record<string, boolean>;
            can: Record<string, boolean>;
        };
    return {
        onremove: ({ attrs: { onUnmount } }) => {
            onUnmount?.();
            editor?.destroy();
            editor = null;
        },
        view: ({ attrs: { content, disabled, controls, inserts, className = "", float } }) => {
            // Toolbar state runs dozens of ProseMirror dry-run commands; cache it per
            // editor state so redraws from unrelated UI don't recompute the whole thing.
            if (editor && toolbar?.state !== editor.state) {
                const editorCan = editor.can();
                toolbar = {
                    state: editor.state,
                    is: {
                        bold: editor.isActive("bold"),
                        italic: editor.isActive("italic"),
                        strike: editor.isActive("strike"),
                        underline: editor.isActive("underline"),
                        paragraph: editor.isActive("paragraph"),
                        heading1: editor.isActive("heading", { level: 1 }),
                        heading2: editor.isActive("heading", { level: 2 }),
                        heading3: editor.isActive("heading", { level: 3 }),
                        bulletList: editor.isActive("bulletList"),
                        orderedList: editor.isActive("orderedList"),
                        taskList: editor.isActive("taskList"),
                        code: editor.isActive("code"),
                        codeBlock: editor.isActive("codeBlock"),
                        blockquote: editor.isActive("blockquote"),
                        subscript: editor.isActive("subscript"),
                        superscript: editor.isActive("superscript"),
                        alignLeft: editor.isActive({ textAlign: "left" }),
                        alignRight: editor.isActive({ textAlign: "right" }),
                        alignCenter: editor.isActive({ textAlign: "center" }),
                        alignJustify: editor.isActive({ textAlign: "justify" }),
                        nodeSelection: editor.state.selection instanceof NodeSelection, //Image or other selections
                    },
                    can: {
                        bold: editorCan.toggleBold(),
                        italic: editorCan.toggleItalic(),
                        strike: editorCan.toggleStrike(),
                        underline: editorCan.toggleUnderline(),
                        clearMarks: editorCan.unsetAllMarks(),
                        undo: editorCan.undo(),
                        redo: editorCan.redo(),
                        heading1: editorCan.toggleHeading({ level: 1 }),
                        heading2: editorCan.toggleHeading({ level: 2 }),
                        heading3: editorCan.toggleHeading({ level: 3 }),
                        bulletList: editorCan.toggleBulletList(),
                        orderedList: editorCan.toggleOrderedList(),
                        taskList: editorCan.toggleTaskList(),
                        code: editorCan.toggleCode(),
                        codeBlock: editorCan.toggleCodeBlock(),
                        blockquote: editorCan.toggleBlockquote(),
                        horizontalRule: editorCan.setHorizontalRule(),
                        subscript: editorCan.toggleSubscript(),
                        superscript: editorCan.toggleSuperscript(),
                        alignLeft: editorCan.toggleTextAlign("left"),
                        alignRight: editorCan.toggleTextAlign("right"),
                        alignCenter: editorCan.toggleTextAlign("center"),
                        alignJustify: editorCan.toggleTextAlign("justify"),
                    },
                };
            }
            const is: Record<string, boolean> = toolbar?.is ?? {},
                can: Record<string, boolean> = toolbar?.can ?? {};
            return (
                <div class={`EditorText ${className}`.trim()}>
                    {editor && (
                        <fieldset
                            data-editor-tools
                            disabled={disabled}
                            oncreate={({ dom }) =>
                                float &&
                                (cleanFloating = $U.dom.float({
                                    floatingDOM: dom as HTMLElement,
                                    referenceDOM: float.anchor(dom),
                                    margin: float.margin,
                                    placement: float.placement,
                                    display: "flex",
                                }))
                            }
                            onremove={() => cleanFloating()}
                        >
                            {/** Undo */}
                            {m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button disabled={!can.undo} onclick={() => editor?.chain().focus().undo().run()}>
                                        <i class={$A.icons.ui.editorUndo} />
                                    </button>
                                ),
                                content: $L.l545,
                            })}
                            {/** Redo */}
                            {m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button disabled={!can.redo} onclick={() => editor?.chain().focus().redo().run()}>
                                        <i class={$A.icons.ui.editorRedo} />
                                    </button>
                                ),
                                content: $L.l546,
                            })}
                            {/** Clear */}
                            {m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button
                                        disabled={!can.clearMarks}
                                        onclick={() => editor?.chain().focus().unsetAllMarks().clearNodes().run()}
                                    >
                                        <i class={$A.icons.ui.editorClear} />
                                    </button>
                                ),
                                content: $L.l547,
                            })}
                            {/** Separator */}
                            <span></span>
                            {/* Text types */}
                            {m(FloatingPopper, {
                                options: { trigger: "hover", placement: "bottom-start" },
                                anchor: (
                                    <button>
                                        <i
                                            class={
                                                is.paragraph
                                                    ? $A.icons.ui.editorText //or $A.icons.ui.editorParagraph
                                                    : is.heading1
                                                      ? $A.icons.ui.editorH1
                                                      : is.heading2
                                                        ? $A.icons.ui.editorH2
                                                        : is.heading3
                                                          ? $A.icons.ui.editorH3
                                                          : is.bulletList
                                                            ? $A.icons.ui.editorList
                                                            : is.orderedList
                                                              ? $A.icons.ui.editorListNumbers
                                                              : is.taskList
                                                                ? $A.icons.ui.editorListTask
                                                                : is.blockquote
                                                                  ? $A.icons.ui.editorQuote
                                                                  : is.code
                                                                    ? $A.icons.ui.editorCode
                                                                    : is.codeBlock
                                                                      ? $A.icons.ui.editorCodeSource
                                                                      : is.subscript
                                                                        ? $A.icons.ui.editorSubscript
                                                                        : is.superscript
                                                                          ? $A.icons.ui.editorSuperscript
                                                                          : $A.icons.ui.editorText
                                            }
                                        />
                                        <i class={$A.icons.ui.chevronDown} />
                                    </button>
                                ),
                                content: (
                                    <ul class="vp:sh-menu vp:text-smx" data-menu-compact>
                                        <li data-menu-title>{$L.l534}</li>
                                        {/** Text/Paragraph */}
                                        <li>
                                            <button
                                                data-menu-active={is.paragraph}
                                                onclick={() => editor?.chain().focus().setParagraph().run()}
                                            >
                                                <i class={$A.icons.ui.editorText} />
                                                {$L.l509}
                                            </button>
                                        </li>
                                        {/** Heading 1 */}
                                        <li class={can.heading1 ? undefined : "vp:menu-disabled"}>
                                            <button
                                                data-menu-active={is.heading1}
                                                onclick={() =>
                                                    editor?.chain().focus().toggleHeading({ level: 1 }).run()
                                                }
                                            >
                                                <i class={$A.icons.ui.editorH1} />
                                                {$L.l510}
                                            </button>
                                        </li>
                                        {/** Heading 2 */}
                                        <li class={can.heading2 ? undefined : "vp:menu-disabled"}>
                                            <button
                                                data-menu-active={is.heading2}
                                                onclick={() =>
                                                    editor?.chain().focus().toggleHeading({ level: 2 }).run()
                                                }
                                            >
                                                <i class={$A.icons.ui.editorH2} />
                                                {$L.l511}
                                            </button>
                                        </li>
                                        {/** Heading 3 */}
                                        <li class={can.heading3 ? undefined : "vp:menu-disabled"}>
                                            <button
                                                data-menu-active={is.heading3}
                                                onclick={() =>
                                                    editor?.chain().focus().toggleHeading({ level: 3 }).run()
                                                }
                                            >
                                                <i class={$A.icons.ui.editorH3} />
                                                {$L.l512}
                                            </button>
                                        </li>
                                        <li></li>
                                        {/** List Bulleted */}
                                        <li class={can.bulletList ? undefined : "vp:menu-disabled"}>
                                            <button
                                                data-menu-active={is.bulletList}
                                                onclick={() => editor?.chain().focus().toggleBulletList().run()}
                                            >
                                                <i class={$A.icons.ui.editorList} />
                                                {$L.l513}
                                            </button>
                                        </li>
                                        {/** List Numbered */}
                                        <li class={can.orderedList ? undefined : "vp:menu-disabled"}>
                                            <button
                                                data-menu-active={is.orderedList}
                                                onclick={() => editor?.chain().focus().toggleOrderedList().run()}
                                            >
                                                <i class={$A.icons.ui.editorListNumbers} />
                                                {$L.l514}
                                            </button>
                                        </li>
                                        {/** List Task */}
                                        <li class={can.taskList ? undefined : "vp:menu-disabled"}>
                                            <button
                                                data-menu-active={is.taskList}
                                                onclick={() => editor?.chain().focus().toggleTaskList().run()}
                                            >
                                                <i class={$A.icons.ui.editorListTask} />
                                                {$L.l515}
                                            </button>
                                        </li>
                                        <li></li>
                                        {/** Blockquote */}
                                        <li class={can.blockquote ? undefined : "vp:menu-disabled"}>
                                            <button
                                                data-menu-active={is.blockquote}
                                                onclick={() => editor?.chain().focus().toggleBlockquote().run()}
                                            >
                                                <i class={$A.icons.ui.editorQuote} />
                                                {$L.l516}
                                            </button>
                                        </li>
                                        {/** Inline Code */}
                                        <li class={can.code ? undefined : "vp:menu-disabled"}>
                                            <button
                                                data-menu-active={is.code}
                                                onclick={() => editor?.chain().focus().toggleCode().run()}
                                            >
                                                <i class={$A.icons.ui.editorCode} />
                                                {$L.l517}
                                            </button>
                                        </li>
                                        {/** Code Block */}
                                        <li class={can.codeBlock ? undefined : "vp:menu-disabled"}>
                                            <button
                                                data-menu-active={is.codeBlock}
                                                onclick={() => editor?.chain().focus().toggleCodeBlock().run()}
                                            >
                                                <i class={$A.icons.ui.editorCodeSource} />
                                                {$L.l518}
                                            </button>
                                        </li>
                                        <li></li>
                                        {/** Horizontal Line */}
                                        <li class={can.horizontalRule ? undefined : "vp:menu-disabled"}>
                                            <button onclick={() => editor?.chain().focus().setHorizontalRule().run()}>
                                                <i class={$A.icons.ui.editorLine} />
                                                {$L.l548}
                                            </button>
                                        </li>
                                        {/** Superscript */}
                                        <li class={can.superscript ? undefined : "vp:menu-disabled"}>
                                            <button
                                                data-menu-active={is.superscript}
                                                onclick={() => editor?.chain().focus().toggleSuperscript().run()}
                                            >
                                                <i class={$A.icons.ui.editorSuperscript} />
                                                {$L.l528}
                                            </button>
                                        </li>
                                        {/** Subscript */}
                                        <li class={can.subscript ? undefined : "vp:menu-disabled"}>
                                            <button
                                                data-menu-active={is.subscript}
                                                onclick={() => editor?.chain().focus().toggleSubscript().run()}
                                            >
                                                <i class={$A.icons.ui.editorSubscript} />
                                                {$L.l527}
                                            </button>
                                        </li>
                                    </ul>
                                ),
                            })}
                            {/* Color options */}
                            {m(FloatingPopper, {
                                options: { trigger: "hover", placement: "bottom-start" },
                                anchor: (
                                    <button disabled={is.code || is.codeBlock || is.nodeSelection}>
                                        <i class={$A.icons.ui.editorColor} />
                                        <i class={$A.icons.ui.chevronDown} />
                                    </button>
                                ),
                                content: (
                                    <div data-editor-colors>
                                        {/** Text Color */}
                                        <b>{$L.l525}</b>
                                        <div class="vp:mb-2">
                                            {colors.map((color) => {
                                                const colorVar = `var(${color}) !important`;
                                                return (
                                                    <button
                                                        style={`--color:var(${color})`}
                                                        data-active={editor?.isActive("textStyle", { color: colorVar })}
                                                        onclick={() => editor?.chain().focus().setColor(colorVar).run()}
                                                    >
                                                        <i class={$A.icons.ui.editorColor} />
                                                    </button>
                                                );
                                            })}
                                        </div>
                                        {/** Highlight Color */}
                                        <b>{$L.l526}</b>
                                        <div>
                                            {colors.map((color) => {
                                                const colorVar = `oklch(from var(${color}) l c h / 0.15) !important`;
                                                return (
                                                    <button
                                                        style={`--color:var(${color})`}
                                                        data-active={editor?.isActive("textStyle", {
                                                            backgroundColor: colorVar,
                                                        })}
                                                        onclick={() =>
                                                            editor?.chain().focus().setBackgroundColor(colorVar).run()
                                                        }
                                                    ></button>
                                                );
                                            })}
                                        </div>
                                    </div>
                                ),
                            })}
                            {/* Text align */}
                            {m(FloatingPopper, {
                                options: { trigger: "hover", placement: "bottom-start" },
                                anchor: (
                                    <button
                                        disabled={
                                            !(can.alignLeft || can.alignRight || can.alignCenter || can.alignJustify)
                                        }
                                    >
                                        <i class={$A.icons.ui.editorAlignLeft} />
                                        <i class={$A.icons.ui.chevronDown} />
                                    </button>
                                ),
                                content: (
                                    <ul class="vp:sh-menu vp:text-smx">
                                        <li data-menu-title>{$L.l533}</li>
                                        {/** Left */}
                                        <li>
                                            <button
                                                data-menu-active={is.alignLeft}
                                                class={can.alignLeft ? undefined : "vp:menu-disabled"}
                                                onclick={() => editor?.chain().focus().toggleTextAlign("left").run()}
                                            >
                                                <i class={$A.icons.ui.editorAlignLeft} />
                                                {$L.l529}
                                            </button>
                                        </li>
                                        {/** Right */}
                                        <li>
                                            <button
                                                data-menu-active={is.alignRight}
                                                class={can.alignRight ? undefined : "vp:menu-disabled"}
                                                onclick={() => editor?.chain().focus().toggleTextAlign("right").run()}
                                            >
                                                <i class={$A.icons.ui.editorAlignRight} />
                                                {$L.l530}
                                            </button>
                                        </li>
                                        {/** Center */}
                                        <li>
                                            <button
                                                data-menu-active={is.alignCenter}
                                                class={can.alignCenter ? undefined : "vp:menu-disabled"}
                                                onclick={() => editor?.chain().focus().toggleTextAlign("center").run()}
                                            >
                                                <i class={$A.icons.ui.editorAlignCenter} />
                                                {$L.l531}
                                            </button>
                                        </li>
                                        {/** Justify */}
                                        <li>
                                            <button
                                                data-menu-active={is.alignJustify}
                                                class={can.alignJustify ? undefined : "vp:menu-disabled"}
                                                onclick={() => editor?.chain().focus().toggleTextAlign("justify").run()}
                                            >
                                                <i class={$A.icons.ui.editorAlignJustiied} />
                                                {$L.l532}
                                            </button>
                                        </li>
                                    </ul>
                                ),
                            })}
                            {/** Separator */}
                            <span></span>
                            {/** Bold */}
                            {m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button
                                        data-active={is.bold}
                                        disabled={!can.bold}
                                        onclick={() => editor?.chain().focus().toggleBold().run()}
                                    >
                                        <i class={$A.icons.ui.editorBold} />
                                    </button>
                                ),
                                content: $L.l519,
                            })}
                            {/** Italics */}
                            {m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button
                                        data-active={is.italic}
                                        disabled={!can.italic}
                                        onclick={() => editor?.chain().focus().toggleItalic().run()}
                                    >
                                        <i class={$A.icons.ui.editorItalic} />
                                    </button>
                                ),
                                content: $L.l520,
                            })}
                            {/** Underline */}
                            {m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button
                                        data-active={is.underline}
                                        disabled={!can.underline}
                                        onclick={() => editor?.chain().focus().toggleUnderline().run()}
                                    >
                                        <i class={$A.icons.ui.editorUnderline} />
                                    </button>
                                ),
                                content: $L.l521,
                            })}
                            {/** Strikethrough */}
                            {m(FloatingPopper, {
                                options: { mode: "tooltip" },
                                anchor: (
                                    <button
                                        data-active={is.strike}
                                        disabled={!can.strike}
                                        onclick={() => editor?.chain().focus().toggleStrike().run()}
                                    >
                                        <i class={$A.icons.ui.editorStrikethrough} />
                                    </button>
                                ),
                                content: $L.l522,
                            })}
                            {/** Separator */}
                            <span></span>
                            {/** Link */}
                            {m(FloatingPopper, {
                                anchor: (
                                    <button disabled={is.code || is.codeBlock}>
                                        <i class={$A.icons.ui.editorLink} />
                                        <i class={$A.icons.ui.chevronDown} />
                                    </button>
                                ),
                                items: [
                                    {
                                        id: "tooltip",
                                        mode: "tooltip",
                                        content: $L.l524,
                                    },
                                    {
                                        id: "setunset",
                                        arrow: true,
                                        afterClose: () => (link = ""),
                                        beforeOpen: () => (link = editor?.getAttributes("link")?.href ?? ""),
                                        content: (close) => {
                                            return (
                                                <div class="vp:join vp:p-1.5">
                                                    <input
                                                        type="text"
                                                        class="vp:input vp:input-sm vp:join-item vp:outline-0"
                                                        placeholder={$L.l544}
                                                        value={link}
                                                        oninput={(event: Event) =>
                                                            (link = (event.target as HTMLInputElement).value)
                                                        }
                                                    />
                                                    {/** Apply */}
                                                    <button
                                                        class="vp:btn vp:join-item vp:btn-square vp:text-sm vp:btn-sm"
                                                        title={$L.l419}
                                                        onclick={() => {
                                                            editor
                                                                ?.chain()
                                                                .focus()
                                                                .extendMarkRange("link")
                                                                .setLink({ href: link })
                                                                .run();
                                                            close();
                                                        }}
                                                    >
                                                        <i class={$A.icons.ui.checkCircle} />
                                                    </button>
                                                    {/** Remove */}
                                                    <button
                                                        class="vp:btn vp:join-item vp:btn-square vp:text-sm vp:btn-sm"
                                                        title={$L.l079}
                                                        onclick={() => {
                                                            editor?.chain().focus().unsetLink().run();
                                                            close();
                                                        }}
                                                    >
                                                        <i class={$A.icons.ui.delete} />
                                                    </button>
                                                </div>
                                            );
                                        },
                                    },
                                ],
                            })}
                            {/** Image */}
                            {m(FloatingPopper, {
                                anchor: (
                                    <button disabled={is.codeBlock}>
                                        <i class={$A.icons.ui.editorImage} />
                                        <i class={$A.icons.ui.chevronDown} />
                                    </button>
                                ),
                                items: [
                                    {
                                        id: "tooltip",
                                        mode: "tooltip",
                                        content: $L.l504,
                                    },
                                    {
                                        id: "setunset",
                                        arrow: true,
                                        afterClose: () => (link = ""),
                                        beforeOpen: () => (link = editor?.getAttributes("image")?.src ?? ""),
                                        content: (close) => (
                                            <div class="vp:join vp:p-1.5">
                                                <input
                                                    type="text"
                                                    class="vp:input vp:input-sm vp:join-item vp:outline-0"
                                                    placeholder={$L.l544}
                                                    value={link}
                                                    oninput={(event: Event) =>
                                                        (link = (event.target as HTMLInputElement).value)
                                                    }
                                                />
                                                {/** Apply */}
                                                <button
                                                    class="vp:btn vp:join-item vp:btn-square vp:text-sm vp:btn-sm"
                                                    title={$L.l419}
                                                    onclick={() => {
                                                        if (editor && link) {
                                                            const chain = editor.chain().focus();
                                                            editor.isActive("image")
                                                                ? chain.updateAttributes("image", { src: link }).run()
                                                                : chain.setImage({ src: link }).run();
                                                        }
                                                        close();
                                                    }}
                                                >
                                                    <i class={$A.icons.ui.checkCircle} />
                                                </button>
                                                {/** Remove */}
                                                <button
                                                    class="vp:btn vp:join-item vp:btn-square vp:text-sm vp:btn-sm"
                                                    title={$L.l079}
                                                    onclick={() => {
                                                        is.nodeSelection &&
                                                            editor?.chain().focus().deleteSelection().run();
                                                        close();
                                                    }}
                                                >
                                                    <i class={$A.icons.ui.delete} />
                                                </button>
                                            </div>
                                        ),
                                    },
                                ],
                            })}
                            {/* Table */}
                            {m(FloatingPopper, {
                                options: { trigger: "hover", placement: "bottom-start" },
                                anchor: (
                                    <button disabled={is.code || is.codeBlock || is.nodeSelection}>
                                        <i class={$A.icons.ui.editorTable} />
                                        <i class={$A.icons.ui.chevronDown} />
                                    </button>
                                ),
                                content: (
                                    <ul class="vp:sh-menu vp:text-smx" data-menu-compact>
                                        <li data-menu-title>{$L.l543}</li>
                                        {/** Add table */}
                                        <li>
                                            <button
                                                onclick={() =>
                                                    editor
                                                        ?.chain()
                                                        .focus()
                                                        .insertTable({ rows: 3, cols: 3, withHeaderRow: true })
                                                        .run()
                                                }
                                            >
                                                <i class={$A.icons.ui.editorTableAdd} />
                                                {$L.l535}
                                            </button>
                                        </li>
                                        {/** Delete table */}
                                        <li>
                                            <button onclick={() => editor?.chain().focus().deleteTable().run()}>
                                                <i class={$A.icons.ui.editorTableDelete} />
                                                {$L.l538}
                                            </button>
                                        </li>
                                        {/** Delete row */}
                                        <li>
                                            <button onclick={() => editor?.chain().focus().deleteRow().run()}>
                                                <i class={$A.icons.ui.editorRowDelete} />
                                                {$L.l539}
                                            </button>
                                        </li>
                                        {/** Delete column */}
                                        <li>
                                            <button onclick={() => editor?.chain().focus().deleteColumn().run()}>
                                                <i class={$A.icons.ui.editorColumnDelete} />
                                                {$L.l540}
                                            </button>
                                        </li>
                                        <li></li>
                                        {/** Row Before */}
                                        <li>
                                            <button onclick={() => editor?.chain().focus().addRowBefore().run()}>
                                                <i class={$A.icons.ui.editorRowBefore} />
                                                {$L.l549}
                                            </button>
                                        </li>
                                        {/** Row After */}
                                        <li>
                                            <button onclick={() => editor?.chain().focus().addRowAfter().run()}>
                                                <i class={$A.icons.ui.editorRowAfter} />
                                                {$L.l550}
                                            </button>
                                        </li>
                                        {/** Column Before */}
                                        <li>
                                            <button onclick={() => editor?.chain().focus().addColumnBefore().run()}>
                                                <i class={$A.icons.ui.editorColumnBefore} />
                                                {$L.l551}
                                            </button>
                                        </li>
                                        {/** Column After */}
                                        <li>
                                            <button onclick={() => editor?.chain().focus().addColumnAfter().run()}>
                                                <i class={$A.icons.ui.editorColumnAfter} />
                                                {$L.l552}
                                            </button>
                                        </li>
                                        <li></li>
                                        {/** Split cell */}
                                        <li>
                                            <button onclick={() => editor?.chain().focus().splitCell().run()}>
                                                <i class={$A.icons.ui.editorSplitCell} />
                                                {$L.l541}
                                            </button>
                                        </li>
                                        {/** Merge cells */}
                                        <li>
                                            <button onclick={() => editor?.chain().focus().mergeCells().run()}>
                                                <i class={$A.icons.ui.editorMergeCells} />
                                                {$L.l542}
                                            </button>
                                        </li>
                                    </ul>
                                ),
                            })}
                            {/* Insert */}
                            {!!inserts?.length &&
                                m(FloatingPopper, {
                                    options: { trigger: "click", placement: "bottom-start" },
                                    anchor: (
                                        <button type="button" data-editor-insert disabled={is.code || is.codeBlock}>
                                            <span class="vp:text-sm">Insert</span>
                                            <i class={$A.icons.ui.chevronDown} />
                                        </button>
                                    ),
                                    content: (close: () => void) => (
                                        <ul class="vp:sh-menu vp:text-smx" data-menu-compact>
                                            {inserts.map((x) => (
                                                <li>
                                                    <button
                                                        type="button"
                                                        onclick={() => {
                                                            close();
                                                            editor && x.run(editor);
                                                        }}
                                                    >
                                                        <i class={x.icon} />
                                                        {x.label}
                                                    </button>
                                                </li>
                                            ))}
                                        </ul>
                                    ),
                                })}
                            {controls?.(editor)}
                        </fieldset>
                    )}
                    {/** Workspace */}
                    <div
                        class="vp:sh-prose"
                        data-editor-workspace
                        oncreate={({ dom }) => {
                            editor = new Editor({
                                element: dom,
                                content,
                                extensions: [
                                    StarterKit.configure({
                                        heading: {
                                            levels: [1, 2, 3],
                                        },
                                        link: {
                                            openOnClick: false,
                                            autolink: true,
                                        },
                                    }),
                                    TableKit.configure({
                                        table: { resizable: true },
                                    }),
                                    EditorImage.configure({
                                        inline: true,
                                        allowBase64: true,
                                        resize: {
                                            enabled: true,
                                            minWidth: 50,
                                            minHeight: 50,
                                            alwaysPreserveAspectRatio: true,
                                        },
                                    }),
                                    TaskList,
                                    TaskItem.configure({
                                        nested: true,
                                    }),
                                    Subscript,
                                    Superscript,
                                    TextStyle,
                                    Color,
                                    BackgroundColor,
                                    TextAlign.configure({
                                        types: ["heading", "paragraph"],
                                    }),
                                    SelectionHighlight,
                                    ...(more ?? []),
                                ],
                            });
                            editor.commands.focus();
                            onMount?.(editor);
                            m.redraw();
                            editor.on("selectionUpdate", () => m.redraw());
                        }}
                    ></div>
                </div>
            );
        },
    };
};
