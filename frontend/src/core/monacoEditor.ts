import * as monaco from "monaco-editor";
import { LanguageIdEnum, TokenClassConsts, postfixTokenClass } from "monaco-sql-languages";
import { setupSQLAutocomplete } from "@core/sql";
import { monacoHost } from "@core/monacoHost";

/**
 * The code editor (Monaco) set-up: themes, SQL colouring and auto-complete, and the editor factory.
 * Only screens that show a code editor import this file, so the editor is loaded when one is first opened.
 */

/** Register monaco-sql-laguages for colorization */
export const bootstrapSQLColorizer = async () => {
    const allLanguages = monaco.languages.getLanguages(),
        sqlIDs = Object.values(LanguageIdEnum) as string[],
        loadingPromises = allLanguages
            .filter((lang) => sqlIDs.includes(lang.id))
            .map(async (lang: any) => {
                if (lang.loader) {
                    const { language, conf } = await lang.loader();
                    monaco.languages.setMonarchTokensProvider(lang.id, language);
                    monaco.languages.setLanguageConfiguration(lang.id, conf);
                }
            });
    await Promise.all(loadingPromises);
};

/** token colours meet WCAG AA (4.5:1) on the editor background in both themes */
export const defineMonacoThemes = () => {
    const vpMonacoLight = {
            base: "vs",
            inherit: true,
            rules: [
                {
                    token: postfixTokenClass(TokenClassConsts.COMMENT), //                                  Ash Italic
                    foreground: "6b7280",
                    fontStyle: "italic",
                },
                {
                    token: postfixTokenClass(TokenClassConsts.DELIMITER), //                                Black Bold
                    foreground: "000000",
                    fontStyle: "bold",
                },
                { token: postfixTokenClass(TokenClassConsts.IDENTIFIER), foreground: "093248" }, //         Dark Blue
                { token: postfixTokenClass(TokenClassConsts.KEYWORD), foreground: "005ce6" }, //            Blue
                { token: postfixTokenClass(TokenClassConsts.OPERATOR_KEYWORD), foreground: "1f7a50" }, //   Green
                { token: postfixTokenClass(TokenClassConsts.KEYWORD_SCOPE), foreground: "5a6f00" }, //      Lemon Dark
                { token: postfixTokenClass(TokenClassConsts.PREDEFINED), foreground: "9a2fc0" }, //         Purple
                { token: "number", foreground: "c81010" }, //                                               Red
                { token: "string.sql", foreground: "b45309" }, //                                           Orange
            ],
            colors: {
                "editor.background": "#fbfbfb00", //Transparent(last 00)
                "editorLineNumber.foreground": "#7c8699",
                "editorLineNumber.activeForeground": "#000000",
            },
        } as monaco.editor.IStandaloneThemeData,
        vpMonacoDark = {
            base: "vs-dark",
            inherit: true,
            rules: [
                {
                    token: postfixTokenClass(TokenClassConsts.COMMENT), //                                  Ash Italic
                    foreground: "8b95a8",
                    fontStyle: "italic",
                },
                {
                    token: postfixTokenClass(TokenClassConsts.DELIMITER), //                                White Bold
                    foreground: "ffffff",
                    fontStyle: "bold",
                },
                { token: postfixTokenClass(TokenClassConsts.IDENTIFIER), foreground: "b7e6ff" }, //         Light Blue
                { token: postfixTokenClass(TokenClassConsts.KEYWORD), foreground: "4aa8f5" }, //            Blue
                { token: postfixTokenClass(TokenClassConsts.OPERATOR_KEYWORD), foreground: "2ab589" }, //   Green
                { token: postfixTokenClass(TokenClassConsts.KEYWORD_SCOPE), foreground: "aab32d" }, //      Lemon Light
                { token: postfixTokenClass(TokenClassConsts.PREDEFINED), foreground: "c77fe0" }, //         Purple
                { token: "number", foreground: "ef6b6b" }, //                                               Red
                { token: "string.sql", foreground: "ffb637" }, //                                           Orange
            ],
            colors: {
                "editor.background": "#1b202600", //Transparent(last 00)
                "editorLineNumber.foreground": "#7a8396",
                "editorLineNumber.activeForeground": "#ffffff",
            },
        } as monaco.editor.IStandaloneThemeData;

    monaco.editor.defineTheme("vp-light", vpMonacoLight);
    monaco.editor.defineTheme("vp-dark", vpMonacoDark);
};

export const setMonacoTheme = (dark: boolean) => monaco.editor.setTheme(dark ? "vp-dark" : "vp-light");

/** A code editor inside a resizing container. */
export const createCodeEditor = () => {
    const codeEditorContainer = document.createElement("div"),
        codeEditorInstance = monaco.editor.create(codeEditorContainer as HTMLElement, {
            minimap: { maxColumn: 60 },
            wordBasedSuggestions: "off",
            quickSuggestions: {
                other: true, // as user types
                comments: true,
                strings: true,
            },
            suggest: {
                snippetsPreventQuickSuggestions: false,
            },
            stickyScroll: {
                enabled: false,
            },
            scrollbar: {
                verticalSliderSize: 8,
                verticalScrollbarSize: 8,
                horizontalSliderSize: 8,
                horizontalScrollbarSize: 8,
                useShadows: false,
                alwaysConsumeMouseWheel: false,
            },
        }),
        resizeObserver = new ResizeObserver(() => requestAnimationFrame(() => codeEditorInstance.layout()));
    resizeObserver.observe(codeEditorContainer);
    Object.assign(codeEditorContainer.style, { "flex-grow": "1" });
    return {
        resizeObserver,
        codeEditorInstance,
        codeEditorContainer,
    };
};

// First load of the editor: what the app used to do at start-up
monacoHost.register({ defineThemes: defineMonacoThemes, setTheme: setMonacoTheme });
defineMonacoThemes();
setMonacoTheme(document.documentElement.dataset.theme === "dark");
void bootstrapSQLColorizer();
setupSQLAutocomplete();
