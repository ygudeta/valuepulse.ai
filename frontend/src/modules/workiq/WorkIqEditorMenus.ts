import { $L } from "@core/locales";
import { type WorkIqMenuItem, isMac } from "@modules/workiq/WorkIqMenu";

const k = (mac: string, other: string) => (isMac ? mac : other);

/** What the menus can ask the editor page to do (WorkIQ actions, not editor commands). */

export interface EditorMenuActions {
    run: (command: string, params?: unknown) => void;
    ask: (label: string, fallback?: string, multiline?: boolean) => Promise<string | null>;
    newFile: (kind: "document" | "spreadsheet" | "presentation", template?: boolean) => void;
    openDrive: () => void;
    copy: () => void;
    share: () => void;
    copyLink: () => void;
    download: (format: "original" | "pdf") => void;
    rename: () => void;
    move: () => void;
    trash: () => void;
    versions: () => void;
    details: () => void;
    pulse: (prompt?: string) => void;
    pulseBar: () => void;
    shortcuts: () => void;
    canEdit: boolean;
    canManage: boolean;
    /** viewers: no download, print or export (like Drive's "viewers can't download, print or copy") */
    canDownload?: boolean;
    /** may create files in WorkIQ (New, Make a copy) */
    canCreate?: boolean;
    /** Spreadsheets: the chart gallery (every PulseBI chart type). */
    charts?: () => void;
    /** the workbook's PulseBI pictures (maps, Sankey…) live: hover for values, zoom */
    visuals?: () => void;
    /** Spreadsheets: a new sheet with a catalog table's rows (Data › Load from data source). */
    loadData?: () => void;
    /** Spreadsheets: Insert live data, a range linked to a saved query or catalog table that refreshes. */
    linkData?: () => void;
    /** Company admin: can save this file as an organization template. */
    canTemplate?: boolean;
    /** Spreadsheets: save a sheet to a database as a table (Sigma-style input table). */
    saveToDatabase?: () => void;
    saveAsTemplate?: () => void;
}

type Menus = Array<[string, Array<WorkIqMenuItem | false>]>;

/**
 * Google Docs-style menus for the open file, mapped onto the editor's own commands (WordCraft, GridCraft, DeckCraft;
 * PdfCraft gets File, View and PulseIQ). Items a role can't use are left out.
 */
export const editorMenus = (app: string, a: EditorMenuActions): Menus => {
    const run = (command: string, params?: unknown) => () => a.run(command, params);
    const ed = a.canEdit;
    const isWord = app == "wordcraft",
        isSheet = app == "gridcraft",
        isDeck = app == "deckcraft";

    const dl = a.canDownload !== false,
        mk = a.canCreate !== false;
    const file: Array<WorkIqMenuItem | false> = [
        mk && {
            label: $L.l1949,
            icon: "vp:i-[solar--add-square-linear]",
            items: [
                {
                    label: $L.l1952,
                    icon: "vp:i-[solar--document-text-bold-duotone] vp:text-info",
                    run: () => a.newFile("document"),
                },
                {
                    label: $L.l1953,
                    icon: "vp:i-[solar--chart-square-bold-duotone] vp:text-success",
                    run: () => a.newFile("spreadsheet"),
                },
                {
                    label: $L.l1954,
                    icon: "vp:i-[solar--presentation-graph-bold-duotone] vp:text-warning",
                    run: () => a.newFile("presentation"),
                },
                "divider",
                {
                    label: $L.l2064,
                    icon: "vp:i-[solar--widget-add-linear]",
                    run: () => a.newFile(isSheet ? "spreadsheet" : isDeck ? "presentation" : "document", true),
                },
            ],
        },
        { label: $L.l1968, icon: "vp:i-[solar--folder-open-linear]", shortcut: k("⌘O", "Ctrl+O"), run: a.openDrive },
        mk && { label: $L.l2058, icon: "vp:i-[solar--copy-linear]", run: a.copy },
        "divider",
        {
            label: $L.l1976,
            icon: "vp:i-[solar--user-plus-linear]",
            items: [
                { label: $L.l1976, icon: "vp:i-[solar--user-plus-linear]", run: a.share },
                { label: $L.l2000, icon: "vp:i-[solar--link-round-linear]", run: a.copyLink },
            ],
        },
        dl && {
            label: $L.l2036,
            icon: "vp:i-[solar--download-linear]",
            items: [
                {
                    label: isWord
                        ? "Word (.docx)"
                        : isSheet
                          ? "Excel (.xlsx)"
                          : isDeck
                            ? "PowerPoint (.pptx)"
                            : "PDF (.pdf)",
                    run: () => a.download("original"),
                },
                app != "pdfcraft" && { label: "PDF (.pdf)", run: () => a.download("pdf") },
            ],
        },
        "divider",
        ed && { label: $L.l1969, icon: "vp:i-[solar--pen-new-square-linear]", run: a.rename },
        a.canManage && { label: $L.l2076, icon: "vp:i-[solar--move-to-folder-linear]", run: a.move },
        a.canManage && { label: $L.l1971, icon: "vp:i-[solar--trash-bin-minimalistic-linear]", run: a.trash },
        "divider",
        ed && { label: $L.l2140, icon: "vp:i-[solar--history-linear]", items: [{ label: $L.l2141, run: a.versions }] },
        !!a.canTemplate && { label: $L.l2409, icon: "vp:i-[solar--buildings-2-linear]", run: a.saveAsTemplate },
        isSheet &&
            ed &&
            !!a.saveToDatabase && { label: $L.l2527, icon: "vp:i-[solar--database-linear]", run: a.saveToDatabase },
        "divider",
        { label: $L.l2062, icon: "vp:i-[solar--info-circle-linear]", run: a.details },
        isWord && ed && { label: $L.l2142, icon: "vp:i-[solar--document-linear]", run: run("layout.pageSetup") },
        app != "pdfcraft" &&
            dl && {
                label: $L.l2143,
                icon: "vp:i-[solar--printer-linear]",
                shortcut: k("⌘P", "Ctrl+P"),
                run: run("file.print"),
            },
    ];

    const edit: Array<WorkIqMenuItem | false> = [
        { label: $L.l2144, icon: "vp:i-[solar--undo-left-linear]", shortcut: k("⌘Z", "Ctrl+Z"), run: run("edit.undo") },
        {
            label: $L.l2145,
            icon: "vp:i-[solar--undo-right-linear]",
            shortcut: k("⌘Y", "Ctrl+Y"),
            run: run("edit.redo"),
        },
        "divider",
        { label: $L.l2146, icon: "vp:i-[solar--scissors-linear]", shortcut: k("⌘X", "Ctrl+X"), run: run("edit.cut") },
        { label: $L.l2106, icon: "vp:i-[solar--copy-linear]", shortcut: k("⌘C", "Ctrl+C"), run: run("edit.copy") },
        {
            label: $L.l2147,
            icon: "vp:i-[solar--clipboard-linear]",
            shortcut: k("⌘V", "Ctrl+V"),
            run: run("edit.paste"),
        },
        isWord && {
            label: $L.l2148,
            icon: "vp:i-[solar--clipboard-text-linear]",
            shortcut: k("⌘⇧V", "Ctrl+Shift+V"),
            run: run("edit.pasteText"),
        },
        "divider",
        {
            label: $L.l2149,
            icon: "vp:i-[solar--select-all-linear]",
            shortcut: k("⌘A", "Ctrl+A"),
            run: run(isWord ? "select.all" : "edit.selectAll"),
        },
        "divider",
        !isDeck && {
            label: $L.l2150,
            icon: "vp:i-[solar--magnifer-linear]",
            shortcut: k("⌘⇧H", "Ctrl+H"),
            run: run(isWord ? "edit.findReplace" : "edit.replace"),
        },
    ];

    const view: Array<WorkIqMenuItem | false> = isWord
        ? [
              {
                  label: $L.l2151,
                  icon: "vp:i-[solar--pen-linear]",
                  items: [
                      {
                          label: $L.l1999,
                          icon: "vp:i-[solar--pen-linear]",
                          run: run("review.trackChanges", { value: false }),
                      },
                      {
                          label: $L.l2152,
                          icon: "vp:i-[solar--chat-square-like-linear]",
                          run: run("review.trackChanges", { value: true }),
                      },
                  ],
              },
              { label: $L.l2153, icon: "vp:i-[solar--chat-line-linear]", run: run("view.commentsPane") },
              {
                  label: $L.l2154,
                  icon: "vp:i-[solar--list-linear]",
                  shortcut: k("⌃⌘A", "Ctrl+Alt+A"),
                  run: run("view.navigationPane"),
              },
              "divider",
              { label: $L.l2155, icon: "vp:i-[solar--ruler-linear]", run: run("view.ruler") },
              {
                  label: $L.l2156,
                  icon: "vp:i-[solar--text-square-linear]",
                  shortcut: k("⌘⇧P", "Ctrl+Shift+P"),
                  run: run("view.marks"),
              },
              { label: $L.l2157, icon: "vp:i-[solar--eye-linear]", run: run("view.focus") },
              "divider",
              { label: $L.l2158, icon: "vp:i-[solar--maximize-square-linear]", run: run("view.fullScreen") },
          ]
        : isSheet
          ? [
                { label: $L.l2159, icon: "vp:i-[solar--widget-linear]", run: run("view.gridlines") },
                { label: $L.l2160, icon: "vp:i-[solar--text-field-linear]", run: run("view.formulaBar") },
                { label: $L.l2161, icon: "vp:i-[solar--hashtag-linear]", run: run("view.headings") },
                ed && {
                    label: $L.l2162,
                    icon: "vp:i-[solar--lock-linear]",
                    run: async () => {
                        const c = await a.ask($L.l2163, "B2");
                        if (c) a.run("view.freezePanes", { cell: c });
                    },
                },
            ]
          : isDeck
            ? [
                  { label: $L.l2164, icon: "vp:i-[solar--notes-linear]", run: run("view.notes") },
                  { label: $L.l2155, icon: "vp:i-[solar--ruler-linear]", run: run("view.ruler") },
                  { label: $L.l2159, icon: "vp:i-[solar--widget-linear]", run: run("view.gridlines") },
              ]
            : [];

    const table = (cmd: string, extra: Record<string, unknown> = {}): WorkIqMenuItem => ({
        label: $L.l2165,
        icon: "vp:i-[solar--widget-2-linear]",
        items: [
            [2, 2],
            [3, 3],
            [4, 4],
            [5, 3],
            [6, 4],
        ].map(([r, c]) => ({ label: `${r} × ${c}`, run: run(cmd, { rows: r, cols: c, ...extra }) })),
    });
    const insert: Array<WorkIqMenuItem | false> = !ed
        ? []
        : isWord
          ? [
                table("insert.table"),
                { label: $L.l2166, icon: "vp:i-[solar--chart-2-linear]", run: run("insert.chart", {}) },
                {
                    label: $L.l2167,
                    icon: "vp:i-[solar--link-linear]",
                    shortcut: k("⌘K", "Ctrl+K"),
                    run: async () => {
                        const u = await a.ask($L.l2168, "https://");
                        if (u) a.run("insert.link", { url: u });
                    },
                },
                { label: $L.l2169, icon: "vp:i-[solar--star-linear]", run: run("insert.symbol") },
                { label: $L.l2170, icon: "vp:i-[solar--calculator-linear]", run: run("insert.equation") },
                "divider",
                { label: $L.l2171, icon: "vp:i-[solar--minus-square-linear]", run: run("insert.horizontalLine") },
                { label: $L.l2172, icon: "vp:i-[solar--document-add-linear]", run: run("insert.pageBreak") },
                {
                    label: $L.l2173,
                    icon: "vp:i-[solar--bookmark-linear]",
                    run: async () => {
                        const n = await a.ask($L.l2174, "section");
                        if (n) a.run("insert.bookmark", { name: n });
                    },
                },
                {
                    label: $L.l2175,
                    icon: "vp:i-[solar--documents-linear]",
                    badge: $L.l2077,
                    items: [
                        { label: $L.l2176, run: run("references.toc", { levels: 3 }) },
                        { label: $L.l2177, run: run("insert.pageNumber", { position: "bottom", align: "center" }) },
                        { label: $L.l2178, run: run("insert.header") },
                        { label: $L.l2179, run: run("insert.footer") },
                    ],
                },
                "divider",
                {
                    label: $L.l2180,
                    icon: "vp:i-[solar--chat-square-linear]",
                    shortcut: k("⌘⌥M", "Ctrl+Alt+M"),
                    run: async () => {
                        const t = await a.ask($L.l2180, "", true);
                        if (t) a.run("review.newComment", { text: t });
                    },
                },
            ]
          : isSheet
            ? [
                  { label: $L.l2165, icon: "vp:i-[solar--widget-2-linear]", run: run("insert.table", {}) },
                  !!a.loadData && { label: $L.l2517, icon: "vp:i-[solar--database-linear]", run: a.loadData! },
                  !!a.linkData && { label: $L.linkedInsert, icon: "vp:i-[solar--link-round-linear]", run: a.linkData! },
                  { label: $L.l2166, icon: "vp:i-[solar--chart-2-linear]", run: a.charts ?? run("insert.chart", {}) },
                  !!a.visuals && { label: $L.l3046, icon: "vp:i-[solar--cursor-square-linear]", run: a.visuals },
                  { label: $L.l2181, icon: "vp:i-[solar--pie-chart-2-linear]", run: run("insert.pivotTable", {}) },
                  {
                      label: $L.l2167,
                      icon: "vp:i-[solar--link-linear]",
                      run: async () => {
                          const u = await a.ask($L.l2168, "https://");
                          if (u) a.run("insert.link", { url: u });
                      },
                  },
                  { label: $L.l2169, icon: "vp:i-[solar--star-linear]", run: run("insert.symbol") },
                  "divider",
                  {
                      label: $L.l2180,
                      icon: "vp:i-[solar--chat-square-linear]",
                      run: async () => {
                          const t = await a.ask($L.l2180, "", true);
                          if (t) a.run("review.newComment", { text: t });
                      },
                  },
              ]
            : isDeck
              ? [
                    {
                        label: $L.l2182,
                        icon: "vp:i-[solar--add-square-linear]",
                        run: run("slide.new", { layout: "titleAndContent" }),
                    },
                    { label: $L.l2183, icon: "vp:i-[solar--copy-linear]", run: run("slide.duplicate") },
                    "divider",
                    { label: $L.l2184, icon: "vp:i-[solar--text-linear]", run: run("insert.textBox", { text: "" }) },
                    table("insert.table"),
                    { label: $L.l2166, icon: "vp:i-[solar--chart-2-linear]", run: run("insert.chart", {}) },
                    { label: $L.l2169, icon: "vp:i-[solar--star-linear]", run: run("insert.symbol") },
                    { label: $L.l2177, icon: "vp:i-[solar--hashtag-linear]", run: run("insert.slideNumber") },
                ]
              : [];

    const format: Array<WorkIqMenuItem | false> =
        !ed || !isWord
            ? isDeck && ed
                ? [
                      { label: $L.l2185, icon: "vp:i-[solar--pallete-2-linear]", run: run("design.theme") },
                      { label: $L.l2186, icon: "vp:i-[solar--eraser-linear]", run: run("format.clear") },
                  ]
                : isSheet && ed
                  ? [
                        { label: $L.l2187, icon: "vp:i-[solar--sort-vertical-linear]", run: run("data.sort", {}) },
                        { label: $L.l2188, icon: "vp:i-[solar--filter-linear]", run: run("data.filter", {}) },
                        { label: $L.l2186, icon: "vp:i-[solar--eraser-linear]", run: run("edit.clearFormats") },
                    ]
                  : []
            : [
                  {
                      label: $L.l2189,
                      icon: "vp:i-[solar--text-bold-linear]",
                      items: [
                          { label: $L.l2190, shortcut: k("⌘B", "Ctrl+B"), run: run("format.bold") },
                          { label: $L.l2191, shortcut: k("⌘I", "Ctrl+I"), run: run("format.italic") },
                          { label: $L.l2192, shortcut: k("⌘U", "Ctrl+U"), run: run("format.underline") },
                          { label: $L.l2193, shortcut: k("⌘⇧X", "Alt+Shift+5"), run: run("format.strikethrough") },
                          { label: $L.l2194, shortcut: k("⌘.", "Ctrl+."), run: run("format.superscript") },
                          { label: $L.l2195, shortcut: k("⌘,", "Ctrl+,"), run: run("format.subscript") },
                      ],
                  },
                  {
                      label: $L.l2196,
                      icon: "vp:i-[solar--text-field-focus-linear]",
                      items: [
                          { label: $L.l2197, run: run("para.normal") },
                          { label: "Title", run: run("para.style", { style: "Title" }) },
                          { label: "Subtitle", run: run("para.style", { style: "Subtitle" }) },
                          { label: "Heading 1", run: run("para.heading1") },
                          { label: "Heading 2", run: run("para.heading2") },
                          { label: "Heading 3", run: run("para.heading3") },
                      ],
                  },
                  {
                      label: $L.l2198,
                      icon: "vp:i-[solar--align-left-linear]",
                      items: [
                          { label: $L.l2199, run: run("para.alignLeft") },
                          { label: $L.l2200, run: run("para.alignCenter") },
                          { label: $L.l2201, run: run("para.alignRight") },
                          { label: $L.l2202, run: run("para.justify") },
                      ],
                  },
                  {
                      label: $L.l2203,
                      icon: "vp:i-[solar--sort-vertical-linear]",
                      items: [1, 1.15, 1.5, 2].map((v) => ({
                          label: String(v),
                          run: run("para.lineSpacing", { value: v }),
                      })),
                  },
                  {
                      label: $L.l2204,
                      icon: "vp:i-[solar--column-linear]",
                      items: [1, 2, 3].map((n) => ({ label: String(n), run: run("layout.columns", { count: n }) })),
                  },
                  {
                      label: $L.l2205,
                      icon: "vp:i-[solar--list-check-linear]",
                      items: [
                          { label: $L.l2206, run: run("para.bullets") },
                          { label: $L.l2207, run: run("para.numbering") },
                      ],
                  },
                  "divider",
                  {
                      label: $L.l2208,
                      icon: "vp:i-[solar--document-text-linear]",
                      items: [
                          { label: $L.l2178, run: run("insert.header") },
                          { label: $L.l2179, run: run("insert.footer") },
                      ],
                  },
                  {
                      label: $L.l2177,
                      icon: "vp:i-[solar--hashtag-linear]",
                      run: run("insert.pageNumber", { position: "bottom", align: "center" }),
                  },
                  {
                      label: $L.l2209,
                      icon: "vp:i-[solar--smartphone-rotate-angle-linear]",
                      items: [
                          { label: $L.l2210, run: run("layout.orientation", { value: "portrait" }) },
                          { label: $L.l2211, run: run("layout.orientation", { value: "landscape" }) },
                      ],
                  },
                  "divider",
                  {
                      label: $L.l2186,
                      icon: "vp:i-[solar--eraser-linear]",
                      shortcut: k("⌘\\", "Ctrl+\\"),
                      run: run("format.clear"),
                  },
              ];

    const tools: Array<WorkIqMenuItem | false> =
        app == "pdfcraft"
            ? []
            : [
                  { label: $L.l2212, icon: "vp:i-[solar--text-cross-linear]", run: run("review.spelling") },
                  isWord && {
                      label: $L.l2213,
                      icon: "vp:i-[solar--calculator-minimalistic-linear]",
                      shortcut: k("⌘⇧C", "Ctrl+Shift+C"),
                      run: run("review.wordCount"),
                  },
                  isWord &&
                      ed && {
                          label: $L.l2214,
                          icon: "vp:i-[solar--checklist-minimalistic-linear]",
                          run: run("review.trackChanges", { value: true }),
                      },
                  isWord && {
                      label: $L.l2215,
                      icon: "vp:i-[solar--transfer-horizontal-linear]",
                      run: run("review.compare"),
                  },
                  "divider",
                  ed && {
                      label: $L.l2216,
                      icon: "vp:i-[solar--translation-linear]",
                      run: () => a.pulse("Translate this document into "),
                  },
                  { label: "PulseIQ", icon: "vp:i-[octicon--sparkle-fill-24] vp:text-primary", run: () => a.pulse() },
                  "divider",
                  isWord && {
                      label: $L.l2217,
                      icon: "vp:i-[solar--accessibility-linear]",
                      run: run("view.accessibilityPane", { value: true }),
                  },
              ];

    const pulse: Array<WorkIqMenuItem | false> = [
        {
            label: $L.l2218,
            icon: "vp:i-[solar--document-add-linear]",
            run: () => a.newFile(isSheet ? "spreadsheet" : isDeck ? "presentation" : "document"),
        },
        ed && {
            label: $L.l2219,
            icon: "vp:i-[solar--magic-stick-3-linear]",
            run: () => a.pulse(isSheet ? "Find data about " : "Write "),
        },
        ed &&
            isWord && {
                label: $L.l2220,
                icon: "vp:i-[solar--pen-new-round-linear]",
                run: () => a.pulse("Refine the selected text: "),
            },
        ed &&
            isSheet && {
                label: $L.l2221,
                icon: "vp:i-[solar--palette-round-linear]",
                run: () => a.pulse("Format this sheet as a polished dataset"),
            },
        ed &&
            isDeck && {
                label: $L.l2222,
                icon: "vp:i-[solar--palette-round-linear]",
                run: () => a.pulse("Polish this presentation"),
            },
        "divider",
        { label: $L.l2223, icon: "vp:i-[solar--sidebar-minimalistic-linear]", run: a.pulseBar },
        "divider",
        { label: $L.l2224, icon: "vp:i-[octicon--sparkle-fill-24] vp:text-primary", run: () => a.pulse() },
    ];

    const help: Array<WorkIqMenuItem | false> = [
        { label: $L.l2225, icon: "vp:i-[solar--keyboard-linear]", run: a.shortcuts },
    ];

    // Google Sheets' Data menu
    const data: Array<WorkIqMenuItem | false> = isSheet
        ? [
              ed && {
                  label: $L.l4581,
                  icon: "vp:i-[solar--sort-from-top-to-bottom-linear]",
                  run: run("data.sortAscending"),
              },
              ed && {
                  label: $L.l4582,
                  icon: "vp:i-[solar--sort-from-bottom-to-top-linear]",
                  run: run("data.sortDescending"),
              },
              "divider",
              ed && { label: $L.l4663, icon: "vp:i-[solar--filter-linear]", run: run("data.filter") },
              ed && {
                  label: $L.l4583,
                  icon: "vp:i-[solar--widget-5-linear]",
                  run: run("insert.pivotTable", { destination: "new" }),
              },
              "divider",
              ed && !!a.loadData && { label: $L.l2517, icon: "vp:i-[solar--database-linear]", run: a.loadData! },
              ed && !!a.linkData && { label: $L.linkedInsert, icon: "vp:i-[solar--link-round-linear]", run: a.linkData! },
              ed &&
                  !!a.saveToDatabase && {
                      label: $L.l2527,
                      icon: "vp:i-[solar--upload-square-linear]",
                      run: a.saveToDatabase!,
                  },
          ]
        : [];
    // Google Slides' Slide menu
    const layouts: Array<[string, string]> = [
        [$L.l4597, "titleAndContent"],
        [$L.l4598, "title"],
        [$L.l4599, "sectionHeader"],
        [$L.l4600, "twoContent"],
    ];
    const slide: Array<WorkIqMenuItem | false> = isDeck
        ? [
              ed && {
                  label: $L.l4596,
                  icon: "vp:i-[solar--add-square-linear]",
                  items: layouts.map(([l, k]) => ({ label: l, run: run("slide.new", { layout: k }) })),
              },
              ed && { label: $L.l4601, icon: "vp:i-[solar--copy-linear]", run: run("slide.duplicate") },
              ed && { label: $L.l4664, icon: "vp:i-[solar--trash-bin-minimalistic-linear]", run: run("slide.delete") },
              "divider",
              ed && {
                  label: $L.l4656,
                  icon: "vp:i-[solar--widget-2-linear]",
                  items: layouts.map(([l, k]) => ({ label: l, run: run("slide.layout", { layout: k }) })),
              },
              ed && {
                  label: $L.l4657,
                  icon: "vp:i-[solar--transfer-horizontal-linear]",
                  items: ["none", "fade", "push", "wipe", "split", "reveal", "morph"].map((k) => ({
                      label: k == "none" ? $L.l4618 : k[0]!.toUpperCase() + k.slice(1),
                      run: run("transition.set", { kind: k }),
                  })),
              },
          ]
        : [];

    // Google Slides' Arrange menu
    const arrange: Array<WorkIqMenuItem | false> =
        isDeck && ed
            ? [
                  {
                      label: $L.l4677,
                      icon: "vp:i-[solar--layers-linear]",
                      items: [
                          { label: $L.l4678, run: run("arrange.bringToFront") },
                          { label: $L.l4679, run: run("arrange.bringForward") },
                          { label: $L.l4680, run: run("arrange.sendBackward") },
                          { label: $L.l4681, run: run("arrange.sendToBack") },
                      ],
                  },
                  {
                      label: $L.l4682,
                      icon: "vp:i-[solar--align-left-linear]",
                      items: (
                          [
                              [$L.l4629, "left"],
                              [$L.l4611, "center"],
                              [$L.l4630, "right"],
                              [$L.l4647, "top"],
                              [$L.l4648, "middle"],
                              [$L.l4649, "bottom"],
                          ] as Array<[string, string]>
                      ).map(([l, edge]) => ({ label: l, run: run("arrange.align", { edge }) })),
                  },
                  {
                      label: $L.l4683,
                      icon: "vp:i-[solar--distribute-horizontally-linear]",
                      items: [
                          { label: $L.l4684, run: run("arrange.distribute", { dir: "horizontal" }) },
                          { label: $L.l4685, run: run("arrange.distribute", { dir: "vertical" }) },
                      ],
                  },
                  {
                      label: $L.l4686,
                      icon: "vp:i-[solar--restart-linear]",
                      items: [
                          { label: $L.l4687, run: run("arrange.rotateRight") },
                          { label: $L.l4688, run: run("arrange.rotateLeft") },
                          { label: $L.l4689, run: run("arrange.flipHorizontal") },
                          { label: $L.l4690, run: run("arrange.flipVertical") },
                      ],
                  },
                  "divider",
                  { label: $L.l4691, icon: "vp:i-[solar--add-folder-linear]", run: run("arrange.group") },
                  { label: $L.l4692, icon: "vp:i-[solar--folder-error-linear]", run: run("arrange.ungroup") },
              ]
            : [];

    return (
        [
            [$L.l2226, file],
            [$L.l2227, edit],
            [$L.l2228, view],
            [$L.l2229, insert],
            [$L.l2230, format],
            ...(isDeck
                ? [
                      [$L.l4665, slide],
                      [$L.l4676, arrange],
                  ]
                : []),
            ...(isSheet ? [[$L.l4666, data]] : []),
            [$L.l2231, tools],
            [$L.l4667, [{ label: "PulseIQ", icon: "vp:i-[octicon--sparkle-fill-24] vp:text-primary", items: pulse }]],
            [$L.l2232, help],
        ] as Menus
    ).filter(([, items]) => items.some((i) => i && i != "divider"));
};
