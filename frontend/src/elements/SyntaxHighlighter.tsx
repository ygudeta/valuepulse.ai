import * as monaco from "monaco-editor";
import "@core/monacoEditor";
import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { CopyText } from "@elements/CopyText";
import { FloatingPopper } from "@elements/FloatingPopper";
import { LanguageIdEnum } from "monaco-sql-languages";

interface SyntaxHighlighter {
    value?: string;
    language?: string;
    collapsed?: boolean;
}

export const SyntaxHighlighter: m.ClosureComponent<SyntaxHighlighter> = ({ attrs: { collapsed = false } }) => {
    return {
        view: ({ attrs: { language = LanguageIdEnum.SPARK, value = "" } }) => (
            <div class="SyntaxHighlighter">
                <header>
                    <b>{(language == LanguageIdEnum.SPARK ? "sql" : language).toUpperCase()}</b>
                    <div>
                        {/** Expand/Collapse */}
                        {m(FloatingPopper, {
                            options: { mode: "tooltip" },
                            anchor: (
                                <button
                                    class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm"
                                    onclick={() => (collapsed = !collapsed)}
                                >
                                    <i class={collapsed ? $A.icons.ui.chevronDown : $A.icons.ui.chevronUp} />
                                </button>
                            ),
                            content: collapsed ? $L.l488 : $L.l489,
                        })}
                        {/** Copy */}
                        {m(CopyText, { value })}
                    </div>
                </header>
                {collapsed || (
                    <article
                        oncreate={({ dom }) =>
                            monaco.editor.colorize(value, language, {}).then((html) => {
                                dom.innerHTML = html;
                            })
                        }
                    ></article>
                )}
            </div>
        ),
    };
};
