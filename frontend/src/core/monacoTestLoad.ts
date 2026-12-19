// Unit tests call the synchronous theme helpers with the editor mocked, so they need it loaded up front.
// import.meta.env.MODE is a build-time constant: the production bundle drops this line, and with it the editor
// (about 1 MB of script) from the first load.
if (import.meta.env.MODE === "test") await import("./monacoEditor");

export {};
