/**
 * Door to the code editor (Monaco), which is about 1 MB of script. The editor is NOT loaded with the app: the screens
 * that use it import "@core/monacoEditor", which registers itself here when it first loads. Core code (themes) talks to
 * the editor only through this host, and does nothing while the editor is not loaded.
 */
export type MonacoApi = {
    /** Define both editor themes (idempotent). */
    defineThemes: () => void;
    /** Switch the loaded editors to the light or dark theme. */
    setTheme: (dark: boolean) => void;
};

let api: MonacoApi | undefined;

export const monacoHost = {
    api: () => api,
    register: (next: MonacoApi) => {
        api = next;
    },
};
