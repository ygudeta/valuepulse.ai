import { $L } from "@core/locales";
import { type WorkIqMenuItem } from "@modules/workiq/WorkIqMenu";

/**
 * Google Docs / Sheets / Slides menu depth for WorkIQ's editors: every item maps to a command the editor already has
 * (WordCraft, GridCraft, DeckCraft) or to a WorkIQ action (download formats, import, email collaborators, smart chips,
 * PulseIQ). Merged into the base menus: an item with the same label replaces the base one, the rest are added.
 */
export interface GoogleActions {
    run: (command: string, params?: unknown) => unknown;
    ask: (title: string, value?: string, multiline?: boolean) => Promise<string | null>;
    rank: number;
    /** an editor (also while in Viewing mode): can switch Editing / Suggesting / Viewing */
    canSwitch: boolean;
    canDownload: boolean;
    canCreate: boolean;
    download: (ext: string) => void;
    importFile: () => void;
    emailCollaborators: () => void;
    nameVersion: () => void;
    versions: () => void;
    share: () => void;
    searchMenus: () => void;
    mode: "editing" | "suggesting" | "viewing";
    setMode: (m: "editing" | "suggesting" | "viewing") => void;
    image: () => void;
    imageUrl: () => void;
    media: (kind: "video" | "audio") => void;
    mediaFromFiles: () => void;
    mention: () => void;
    fileChip: () => void;
    dataChip: () => void;
    activeCell: () => string | null;
    pulse: (prompt?: string) => void;
    pulseBar: () => void;
    present: () => void;
    themes: () => Array<string>;
    shortcuts: () => void;
    comments: () => void;
    toggleTabs: () => void;
    tabsOpen: boolean;
    /** Docs: the document's tabs (Download offers "This tab only" when there are several) */
    tabCount: number;
}

type Item = WorkIqMenuItem | false;
type Menus = Array<[string, Array<Item>]>;

export const googleMenus = (app: string, a: GoogleActions, base: Menus): Menus => {
    const run = (command: string, params?: unknown) => () => a.run(command, params);
    const ed = a.rank >= 3;
    const isWord = app == "wordcraft",
        isSheet = app == "gridcraft",
        isDeck = app == "deckcraft",
        isPdf = app == "pdfcraft";
    const sub = (label: string, icon: string | undefined, items: Array<Item>): Item =>
        items.some((i) => i && i != "divider")
            ? ({ label, icon, items: items.filter(Boolean) as Array<WorkIqMenuItem> } as WorkIqMenuItem)
            : false;
    const askRun =
        (title: string, command: string, build: (v: string) => unknown, value = "") =>
        async () => {
            const v = await a.ask(title, value);
            if (v) a.run(command, build(v));
        };
    const zoom = (cmd: string, key: string) =>
        [50, 75, 90, 100, 125, 150, 200].map((z) => ({ label: `${z}%`, run: run(cmd, { [key]: z }) }));
    const colors: Array<[string, string]> = [
        [$L.l4700, "FFFFFF"],
        [$L.l4701, "F1F3F4"],
        [$L.l4702, "E8F0FE"],
        [$L.l4703, "E6F4EA"],
        [$L.l4704, "FEF7E0"],
        [$L.l4705, "FCE8E6"],
        [$L.l4706, "1F3864"],
        [$L.l4707, "000000"],
    ];

    // ---------------------------------------------------------------- File (all)
    const formats: Array<[string, string]> = isWord
        ? [
              [$L.l4708, "docx"],
              [$L.l4709, "pdf"],
              [$L.l4710, "odt"],
              [$L.l4711, "rtf"],
              [$L.l4712, "txt"],
              [$L.l4713, "html"],
              [$L.l4714, "md"],
          ]
        : isSheet
          ? [
                [$L.l4715, "xlsx"],
                [$L.l4716, "pdf"],
                [$L.l4717, "csv"],
                [$L.l4718, "tsv"],
                [$L.l4713, "html"],
                [$L.l4719, "json"],
            ]
          : isDeck
            ? [
                  [$L.l4720, "pptx"],
                  [$L.l4709, "pdf"],
                  [$L.l4721, "png"],
                  [$L.l4722, "jpeg"],
                  [$L.l4723, "txt"],
              ]
            : [[$L.l4709, "pdf"]];
    const file: Array<Item> = [
        a.canCreate && { label: $L.l4065, icon: "vp:i-[solar--import-linear]", run: a.importFile },
        sub($L.l1976, "vp:i-[solar--user-plus-linear]", [
            ed && { label: $L.l4724, run: a.share },
            ed && { label: $L.l4725, run: a.share },
            { label: $L.l4726, run: a.emailCollaborators },
        ]),
        a.canDownload &&
            sub($L.l2036, "vp:i-[solar--download-linear]", [
                ...formats.map(([l, ext]) => ({ label: l, run: () => a.download(ext) })),
                isWord && a.tabCount > 1 && { label: $L.l5029, run: () => a.download("tab-docx") },
            ]),
        sub($L.l2140, "vp:i-[solar--history-linear]", [
            ed && { label: $L.l4727, run: a.nameVersion },
            ed && { label: $L.l2141, run: a.versions },
        ]),
        isWord &&
            ed &&
            sub($L.l2142, "vp:i-[solar--document-linear]", [
                { label: $L.l2210, run: run("layout.orientation", { value: "portrait" }) },
                { label: $L.l2211, run: run("layout.orientation", { value: "landscape" }) },
                "divider",
                { label: $L.l4728, run: run("layout.size", { name: "Letter" }) },
                { label: $L.l4729, run: run("layout.size", { name: "A4" }) },
                { label: $L.l4730, run: run("layout.size", { name: "Legal" }) },
                "divider",
                { label: $L.l4731, run: run("layout.margins", { preset: "normal" }) },
                { label: $L.l4732, run: run("layout.margins", { preset: "narrow" }) },
                { label: $L.l4733, run: run("layout.margins", { preset: "wide" }) },
                "divider",
                ...colors.slice(0, 6).map(([l, c]) => ({
                    label: `${$L.l4734}: ${l}`,
                    run: run("design.pageColor", { color: c == "FFFFFF" ? null : c }),
                })),
            ]),
        isDeck &&
            ed &&
            sub($L.l2142, "vp:i-[solar--document-linear]", [
                { label: $L.l4735, run: run("design.slideSize", { preset: "widescreen" }) },
                { label: $L.l4736, run: run("design.slideSize", { preset: "standard" }) },
            ]),
    ];

    // ---------------------------------------------------------------- Edit
    const edit: Array<Item> = isSheet
        ? [
              ed &&
                  sub($L.l4737, "vp:i-[solar--clipboard-linear]", [
                      { label: $L.l4738, run: run("edit.pasteSpecial", { what: "values" }) },
                      { label: $L.l4739, run: run("edit.pasteSpecial", { what: "formats" }) },
                      { label: $L.l4740, run: run("edit.pasteSpecial", { what: "formulas" }) },
                      { label: $L.l4741, run: run("edit.pasteSpecial", { what: "validation" }) },
                      { label: $L.l4742, run: run("edit.pasteSpecial", { what: "allExceptBorders" }) },
                      { label: $L.l4743, run: run("edit.pasteSpecial", { what: "columnWidths" }) },
                  ]),
              ed &&
                  sub($L.l045, "vp:i-[solar--trash-bin-minimalistic-linear]", [
                      { label: $L.l2610, run: run("edit.clearContents") },
                      { label: $L.l4744, run: run("home.deleteRows") },
                      { label: $L.l4745, run: run("home.deleteColumns") },
                      { label: $L.l4746, run: run("home.deleteCells", { shift: "up" }) },
                      { label: $L.l4747, run: run("home.deleteCells", { shift: "left" }) },
                      { label: $L.l3449, run: run("edit.clearComments") },
                  ]),
              ed &&
                  sub($L.l4748, "vp:i-[solar--arrow-down-linear]", [
                      { label: $L.l4749, run: run("edit.fillDown") },
                      { label: $L.l530, run: run("edit.fillRight") },
                      { label: $L.l4750, run: run("edit.fillSeries", { type: "autofill" }) },
                  ]),
          ]
        : isDeck
          ? [
                ed && { label: $L.l1970, icon: "vp:i-[solar--copy-linear]", run: run("edit.duplicate") },
                ed && { label: $L.l045, icon: "vp:i-[solar--trash-bin-minimalistic-linear]", run: run("edit.delete") },
            ]
          : [];

    // ---------------------------------------------------------------- View
    const modes: Array<Item> = [
        a.canSwitch && {
            label: $L.l4660,
            badge: a.mode == "editing" ? "✓" : undefined,
            run: () => a.setMode("editing"),
        },
        a.canSwitch &&
            isWord && {
                label: $L.l2152,
                badge: a.mode == "suggesting" ? "✓" : undefined,
                run: () => a.setMode("suggesting"),
            },
        a.canSwitch && {
            label: $L.l4662,
            badge: a.mode == "viewing" ? "✓" : undefined,
            run: () => a.setMode("viewing"),
        },
    ];
    const view: Array<Item> = isWord
        ? [
              {
                  label: $L.l5026,
                  icon: "vp:i-[solar--list-linear]",
                  badge: a.tabsOpen ? "✓" : undefined,
                  run: a.toggleTabs,
              },
              sub($L.l371, "vp:i-[solar--pen-linear]", modes),
              sub($L.l4656, "vp:i-[solar--document-linear]", [
                  { label: $L.l4751, run: run("view.printLayout") },
                  { label: $L.l4752, run: run("view.webLayout") },
                  { label: $L.l2119, run: run("view.outline") },
                  { label: $L.l403, run: run("view.draft") },
              ]),
              sub($L.l4619, "vp:i-[solar--magnifer-zoom-in-linear]", [
                  ...zoom("view.zoom", "value"),
                  { label: $L.l4756, run: run("view.zoom", { value: "pageWidth" }) },
              ]),
          ]
        : isSheet
          ? [
                sub($L.l371, "vp:i-[solar--pen-linear]", modes),
                sub($L.l324, "vp:i-[solar--eye-linear]", [
                    { label: $L.l2160, run: run("view.formulaBar") },
                    { label: $L.l2159, run: run("view.gridlines") },
                    { label: $L.l4757, run: run("formulas.showFormulas") },
                    { label: $L.l2161, run: run("view.headings") },
                ]),
                sub($L.l4758, "vp:i-[solar--snowflake-linear]", [
                    { label: $L.l4759, run: run("view.unfreezePanes") },
                    { label: $L.l4760, run: run("view.freezeTopRow") },
                    { label: $L.l4761, run: run("view.freezePanes", { cell: "A3" }) },
                    { label: $L.l4762, run: run("view.freezeFirstColumn") },
                    { label: $L.l4763, run: run("view.freezePanes", { cell: "C1" }) },
                    {
                        label: $L.l4764,
                        run: () => a.activeCell() && a.run("view.freezePanes", { cell: a.activeCell() }),
                    },
                ]),
                ed &&
                    sub($L.l2728, "vp:i-[solar--folder-linear]", [
                        { label: $L.l4765, run: run("data.group", { by: "rows" }) },
                        { label: $L.l4766, run: run("data.group", { by: "cols" }) },
                        { label: $L.l4767, run: run("data.ungroup", { by: "rows" }) },
                        { label: $L.l4768, run: run("data.ungroup", { by: "cols" }) },
                    ]),
                { label: $L.l4755, icon: "vp:i-[solar--chat-round-line-linear]", run: a.comments },
                sub($L.l4619, "vp:i-[solar--magnifer-zoom-in-linear]", zoom("view.zoom", "percent")),
            ]
          : isDeck
            ? [
                  sub($L.l371, "vp:i-[solar--pen-linear]", modes),
                  { label: $L.l2392, icon: "vp:i-[solar--play-circle-linear]", run: a.present },
                  { label: $L.l4769, icon: "vp:i-[solar--widget-4-linear]", run: run("view.sorter") },
                  { label: $L.l4770, icon: "vp:i-[solar--monitor-linear]", run: run("view.normal") },
                  sub($L.l4771, "vp:i-[solar--ruler-linear]", [
                      { label: $L.l4772, run: run("view.guides") },
                      { label: $L.l4773, run: run("view.gridlines") },
                      { label: $L.l4774, run: run("view.gridOptions", { snap: true }) },
                      { label: $L.l4775, run: run("view.gridOptions", { smartGuides: true }) },
                  ]),
                  { label: $L.l4776, icon: "vp:i-[solar--notes-linear]", run: run("view.notes") },
                  { label: $L.l4755, icon: "vp:i-[solar--chat-round-line-linear]", run: a.comments },
                  sub($L.l4619, "vp:i-[solar--magnifer-zoom-in-linear]", [
                      { label: $L.l4620, run: run("view.fit") },
                      ...zoom("view.zoom", "percent"),
                  ]),
              ]
            : [];

    // ---------------------------------------------------------------- Insert
    const chips = sub($L.l4777, "vp:i-[solar--tag-linear]", [
        { label: $L.l4778, run: a.mention },
        { label: $L.l057, run: a.fileChip },
        { label: $L.l873, run: a.dataChip },
        isWord && { label: $L.l2630, run: run("insert.dateField") },
    ]);
    // Insert › Symbols: the base item called the editor with no character (it needs one)
    const symbols = sub(
        $L.l2169,
        "vp:i-[solar--star-linear]",
        [
            "©",
            "®",
            "™",
            "°",
            "±",
            "×",
            "÷",
            "€",
            "£",
            "¥",
            "§",
            "¶",
            "•",
            "…",
            "—",
            "→",
            "←",
            "↑",
            "↓",
            "≤",
            "≥",
            "≠",
            "∞",
            "√",
            "∑",
            "π",
            "Ω",
            "µ",
            "✓",
            "★",
        ].map((c) => ({
            label: c,
            run: run("insert.symbol", isDeck ? { text: c } : { char: c }),
        })),
    );
    const emoji = sub(
        $L.l3359,
        "vp:i-[solar--smile-circle-linear]",
        ["😀", "👍", "🎉", "✅", "⚠️", "❌", "📈", "📉", "💡", "🔥", "🚀", "📌"].map((e) => ({
            label: e,
            run: run("insert.symbol", isWord ? { char: e } : isSheet ? { char: e } : { text: e }),
        })),
    );
    const insert: Array<Item> = !ed
        ? []
        : isWord
          ? [
                sub($L.l504, "vp:i-[solar--gallery-linear]", [
                    { label: $L.l4779, run: a.image },
                    { label: $L.l4780, run: a.imageUrl },
                ]),
                sub($L.l12813, "vp:i-[solar--videocamera-record-linear]", [
                    { label: $L.l12814, run: () => a.media("video") },
                    { label: $L.l12815, run: () => a.media("audio") },
                    { label: $L.l12816, run: a.mediaFromFiles },
                ]),
                sub($L.l4781, "vp:i-[solar--pen-new-square-linear]", [
                    ...(
                        [
                            [$L.l4670, "rectangle"],
                            [$L.l4671, "roundedRectangle"],
                            [$L.l4672, "ellipse"],
                            [$L.l4673, "triangle"],
                            [$L.l4674, "arrow"],
                            [$L.l283, "line"],
                            [$L.l1288, "star"],
                        ] as Array<[string, string]>
                    ).map(([l, kind]) => ({ label: l, run: run("insert.shape", { kind }) })),
                    { label: $L.l2184, run: run("insert.textBox", { text: $L.l509 }) },
                ]),
                chips,
                emoji,
                symbols,
                sub($L.l4782, "vp:i-[solar--scissors-linear]", [
                    { label: $L.l2172, run: run("layout.break", { kind: "page" }) },
                    { label: $L.l4783, run: run("layout.break", { kind: "column" }) },
                    { label: $L.l4784, run: run("layout.break", { kind: "nextPage" }) },
                    { label: $L.l4785, run: run("layout.break", { kind: "continuous" }) },
                ]),
                sub($L.l2175, "vp:i-[solar--document-text-linear]", [
                    { label: $L.l2176, run: run("references.toc", { levels: 3, pageNumbers: true }) },
                    { label: $L.l4786, run: run("references.updateToc") },
                    { label: $L.l2178, run: run("insert.header", { preset: "blank" }) },
                    { label: $L.l2179, run: run("insert.footer", { preset: "blank" }) },
                    { label: $L.l4787, run: run("insert.pageNumber", { position: "bottom", align: "center" }) },
                    { label: $L.l4788, run: run("insert.pageNumber", { position: "top", align: "right" }) },
                    { label: $L.l4789, run: run("references.footnote") },
                    { label: $L.l4790, run: run("references.endnote") },
                    { label: $L.l4791, run: run("references.caption", { label: "Figure" }) },
                    { label: $L.l4792, run: run("references.tableOfFigures", { label: "Figure" }) },
                    {
                        label: $L.l4793,
                        run: askRun($L.l4794, "design.watermark", (text) => ({ text, diagonal: true }), "DRAFT"),
                    },
                    { label: $L.l4795, run: run("design.watermark", { remove: true }) },
                ]),
                {
                    label: $L.l4796,
                    icon: "vp:i-[solar--calendar-linear]",
                    run: run("insert.dateTime", { format: "MMMM d, yyyy" }),
                },
            ]
          : isSheet
            ? [
                  sub($L.l4797, "vp:i-[solar--widget-linear]", [
                      { label: $L.l4798, run: run("home.insertCells", { shift: "right" }) },
                      { label: $L.l4799, run: run("home.insertCells", { shift: "down" }) },
                  ]),
                  sub($L.l146, "vp:i-[solar--align-vertical-spacing-linear]", [
                      { label: $L.l4800, run: run("home.insertRows") },
                      {
                          label: $L.l4801,
                          run: () => {
                              const r = Number((a.activeCell() ?? "A1").replace(/^[A-Z]+/, "")) + 1;
                              a.run("home.insertRows", { rows: `${r}:${r}` });
                          },
                      },
                  ]),
                  sub($L.l147, "vp:i-[solar--align-horizontal-spacing-linear]", [
                      { label: $L.l4802, run: run("home.insertColumns") },
                      {
                          label: $L.l4803,
                          run: () => {
                              const col = (a.activeCell() ?? "A1").replace(/\d+$/, "");
                              const n = [...col].reduce((s, c) => s * 26 + c.charCodeAt(0) - 64, 0) + 1;
                              let s = "";
                              for (let x = n; x > 0; x = Math.floor((x - 1) / 26))
                                  s = String.fromCharCode(65 + ((x - 1) % 26)) + s;
                              a.run("home.insertColumns", { cols: `${s}:${s}` });
                          },
                      },
                  ]),
                  sub($L.l2530, "vp:i-[solar--document-add-linear]", [
                      { label: $L.l4804, run: run("home.insertSheet") },
                      { label: $L.l4805, run: askRun($L.l4806, "sheet.rename", (name) => ({ name })) },
                      { label: $L.l4807, run: run("sheet.move", { to: 999, copy: true }) },
                      { label: $L.l4808, run: run("sheet.hide") },
                      { label: $L.l4809, run: run("home.deleteSheet") },
                      ...colors.slice(2, 6).map(([l, c]) => ({
                          label: `${$L.l4810}: ${l}`,
                          run: run("sheet.tabColor", { color: `#${c}` }),
                      })),
                  ]),
                  sub($L.l504, "vp:i-[solar--gallery-linear]", [
                      { label: $L.l4811, run: a.image },
                      { label: $L.l4780, run: a.imageUrl },
                  ]),
                  sub($L.l4812, "vp:i-[solar--calculator-linear]", [
                      ...[
                          "SUM",
                          "AVERAGE",
                          "COUNT",
                          "MAX",
                          "MIN",
                          "IF",
                          "VLOOKUP",
                          "XLOOKUP",
                          "SUMIF",
                          "COUNTIF",
                          "CONCAT",
                          "TODAY",
                      ].map((name) => ({
                          label: name,
                          run: run("formulas.insertFunction", { name }),
                      })),
                      { label: $L.l4813, run: run("formulas.insertFunction") },
                  ]),
                  { label: $L.l4814, icon: "vp:i-[solar--check-square-linear]", run: run("insert.checkbox") },
                  {
                      label: $L.l4815,
                      icon: "vp:i-[solar--list-down-linear]",
                      run: askRun(
                          $L.l4816,
                          "data.validation",
                          (v) => ({ type: "list", formula1: `"${v}"`, dropdown: true }),
                          "Yes,No",
                      ),
                  },
                  {
                      label: $L.l4817,
                      icon: "vp:i-[solar--notes-linear]",
                      run: askRun($L.l4818, "review.newNote", (text) => ({ text }), ""),
                  },
                  chips,
                  emoji,
                  symbols,
              ]
            : isDeck
              ? [
                    sub($L.l504, "vp:i-[solar--gallery-linear]", [
                        { label: $L.l4779, run: a.image },
                        { label: $L.l4780, run: a.imageUrl },
                    ]),
                    sub($L.l1205, "vp:i-[solar--figma-linear]", [
                        ...(
                            [
                                [$L.l4670, "rect"],
                                [$L.l4671, "roundRect"],
                                [$L.l4672, "ellipse"],
                                [$L.l4673, "triangle"],
                                [$L.l4819, "diamond"],
                                [$L.l4820, "hexagon"],
                                [$L.l1288, "star5"],
                                [$L.l4821, "rightArrow"],
                                [$L.l4822, "leftArrow"],
                                [$L.l4823, "upArrow"],
                                [$L.l4824, "wedgeRectCallout"],
                                [$L.l4825, "cloudCallout"],
                            ] as Array<[string, string]>
                        ).map(([l, preset]) => ({ label: l, run: run("shape.insert", { preset }) })),
                    ]),
                    sub($L.l283, "vp:i-[solar--pen-linear]", [
                        { label: $L.l283, run: run("shape.insert", { preset: "line" }) },
                        { label: $L.l4674, run: run("shape.insert", { preset: "straightConnector1" }) },
                        { label: $L.l4826, run: run("shape.insert", { preset: "bentConnector3" }) },
                        { label: $L.l4827, run: run("shape.insert", { preset: "curvedConnector3" }) },
                    ]),
                    sub($L.l4828, "vp:i-[solar--diagram-down-linear]", [
                        ...(
                            [
                                [$L.l312, "list"],
                                [$L.l4829, "process"],
                                [$L.l4830, "cycle"],
                                [$L.l4831, "hierarchy"],
                                [$L.l4832, "pyramid"],
                                [$L.l4833, "matrix"],
                            ] as Array<[string, string]>
                        ).map(([l, kind]) => ({
                            label: l,
                            run: run("insert.smartArt", { kind, items: ["One", "Two", "Three"] }),
                        })),
                    ]),
                    {
                        label: $L.l4834,
                        icon: "vp:i-[solar--text-bold-linear]",
                        run: askRun($L.l4835, "insert.wordArt", (text) => ({ text })),
                    },
                    { label: $L.l3226, icon: "vp:i-[solar--videocamera-record-linear]", run: () => a.media("video") },
                    { label: $L.l4836, icon: "vp:i-[solar--music-note-linear]", run: () => a.media("audio") },
                    { label: $L.l4837, icon: "vp:i-[solar--hashtag-linear]", run: run("insert.slideNumber") },
                    {
                        label: $L.l4796,
                        icon: "vp:i-[solar--calendar-linear]",
                        run: run("insert.dateTime", { format: "datetime1" }),
                    },
                    chips,
                    emoji,
                    symbols,
                ]
              : [];

    // ---------------------------------------------------------------- Format
    const format: Array<Item> = !ed
        ? []
        : isWord
          ? [
                sub($L.l244, "vp:i-[solar--text-linear]", [
                    { label: $L.l4617, run: run("format.growFont") },
                    { label: $L.l4616, run: run("format.shrinkFont") },
                ]),
                sub($L.l4838, "vp:i-[solar--text-square-linear]", [
                    { label: $L.l4839, run: run("format.changeCase", { mode: "lower" }) },
                    { label: $L.l4840, run: run("format.changeCase", { mode: "upper" }) },
                    { label: $L.l4841, run: run("format.changeCase", { mode: "title" }) },
                    { label: $L.l4842, run: run("format.changeCase", { mode: "sentence" }) },
                    { label: $L.l4843, run: run("format.smallCaps") },
                ]),
                sub($L.l2196, "vp:i-[solar--text-field-linear]", [
                    { label: $L.l2197, run: run("para.normal") },
                    { label: $L.l3190, run: run("para.style", { style: "Title" }) },
                    { label: $L.l4624, run: run("para.style", { style: "Subtitle" }) },
                    ...[1, 2, 3].map((n) => ({ label: `${$L.l4844} ${n}`, run: run(`para.heading${n}`) })),
                    ...[4, 5, 6].map((n) => ({
                        label: `${$L.l4844} ${n}`,
                        run: run("para.style", { style: `Heading ${n}` }),
                    })),
                    "divider",
                    { label: $L.l4845, run: run("styles.updateToMatch") },
                ]),
                sub($L.l4846, "vp:i-[solar--widget-2-linear]", [
                    { label: $L.l4643, run: run("para.borders", { kind: "bottom" }) },
                    { label: $L.l4847, run: run("para.borders", { kind: "outside" }) },
                    { label: $L.l4644, run: run("para.borders", { kind: "none" }) },
                    ...colors.slice(1, 6).map(([l, c]) => ({
                        label: `${$L.l4848}: ${l}`,
                        run: run("para.shading", { color: c, paragraph: true }),
                    })),
                    { label: $L.l4849, run: run("para.shading", { color: null, paragraph: true }) },
                ]),
                sub($L.l4632, "vp:i-[solar--sort-vertical-linear]", [
                    { label: $L.l4633, run: run("para.single") },
                    { label: "1.15", run: run("para.lineSpacing", { value: 1.15 }) },
                    { label: "1.5", run: run("para.oneAndHalf") },
                    { label: $L.l4634, run: run("para.double") },
                    "divider",
                    { label: $L.l4850, run: run("para.spacing", { before: 12 }) },
                    { label: $L.l4851, run: run("para.spacing", { after: 12 }) },
                    { label: $L.l4852, run: run("para.spacing", { before: 0, after: 0 }) },
                    "divider",
                    { label: $L.l4853, run: run("para.keepNext") },
                    { label: $L.l4854, run: run("para.keepLines") },
                    { label: $L.l4855, run: run("para.pageBreakBefore") },
                ]),
                sub(
                    $L.l147,
                    "vp:i-[solar--column-linear]",
                    [1, 2, 3].map((n) => ({
                        label: `${n} ${n == 1 ? $L.l2757 : $L.l2758}`,
                        run: run("layout.columns", { count: n }),
                    })),
                ),
                sub($L.l4856, "vp:i-[solar--list-linear]", [
                    ...["•", "○", "■", "➢", "✓", "–"].map((c) => ({
                        label: `${$L.l4857} ${c}`,
                        run: run("para.bullets", { kind: c == "•" ? "bullet" : c }),
                    })),
                    ...(
                        [
                            ["1. 2. 3.", "numbered"],
                            ["1) 2) 3)", "numberedParen"],
                            ["A. B. C.", "upperLetter"],
                            ["a. b. c.", "lowerLetter"],
                            ["i. ii. iii.", "lowerRoman"],
                        ] as Array<[string, string]>
                    ).map(([l, kind]) => ({ label: `${$L.l1667} ${l}`, run: run("para.numbering", { kind }) })),
                    { label: $L.l4858, run: run("para.bullets", { kind: "☐" }) },
                    { label: $L.l4859, run: run("para.restartNumbering") },
                ]),
                sub($L.l2209, "vp:i-[solar--smartphone-rotate-angle-linear]", [
                    { label: $L.l2210, run: run("layout.orientation", { value: "portrait" }) },
                    { label: $L.l2211, run: run("layout.orientation", { value: "landscape" }) },
                ]),
            ]
          : isSheet
            ? [
                  sub($L.l494, "vp:i-[solar--hashtag-linear]", [
                      ...(
                          [
                              [$L.l2687, "General"],
                              [$L.l4860, "Text"],
                              [$L.l494, "Number"],
                              [$L.l1159, "Percentage"],
                              [$L.l4861, "Scientific"],
                              [$L.l4862, "Accounting"],
                              [$L.l232, "Currency"],
                              [$L.l2630, "Short Date"],
                              [$L.l4863, "Long Date"],
                              [$L.l107, "Time"],
                              [$L.l4864, "Fraction"],
                          ] as Array<[string, string]>
                      ).map(([l, f]) => ({ label: l, run: run("home.numberFormat", { format: f }) })),
                      { label: $L.l4865, run: askRun($L.l4866, "home.numberFormat", (code) => ({ code }), "#,##0.00") },
                  ]),
                  sub($L.l509, "vp:i-[solar--text-bold-linear]", [
                      { label: $L.l519, run: run("home.bold") },
                      { label: $L.l2191, run: run("home.italic") },
                      { label: $L.l521, run: run("home.underline") },
                      { label: $L.l522, run: run("home.strikethrough") },
                  ]),
                  sub($L.l4867, "vp:i-[solar--align-left-linear]", [
                      { label: $L.l529, run: run("home.alignLeft") },
                      { label: $L.l531, run: run("home.alignCenter") },
                      { label: $L.l530, run: run("home.alignRight") },
                      { label: $L.l1151, run: run("home.alignTop") },
                      { label: $L.l4648, run: run("home.alignMiddle") },
                      { label: $L.l1152, run: run("home.alignBottom") },
                  ]),
                  sub($L.l4868, "vp:i-[solar--text-field-linear]", [
                      { label: $L.l4869, run: run("home.wrapText", { on: false }) },
                      { label: $L.l4870, run: run("home.wrapText", { on: true }) },
                  ]),
                  sub($L.l4871, "vp:i-[solar--restart-linear]", [
                      { label: $L.l2550, run: run("home.orientation", { angle: 0 }) },
                      { label: $L.l4653, run: run("home.orientation", { angle: 45 }) },
                      { label: $L.l4654, run: run("home.orientation", { angle: -45 }) },
                      { label: $L.l4655, run: run("home.orientation", { angle: "vertical" }) },
                      { label: $L.l4872, run: run("home.orientation", { angle: 90 }) },
                      { label: $L.l4873, run: run("home.orientation", { angle: -90 }) },
                  ]),
                  sub(
                      $L.l4626,
                      "vp:i-[solar--text-linear]",
                      [8, 9, 10, 11, 12, 14, 18, 24, 36].map((size) => ({
                          label: String(size),
                          run: run("home.fontSize", { size }),
                      })),
                  ),
                  sub($L.l4645, "vp:i-[solar--maximize-square-minimalistic-linear]", [
                      { label: $L.l4874, run: run("home.mergeCells") },
                      { label: $L.l4875, run: run("home.mergeCenter") },
                      { label: $L.l4876, run: run("home.mergeAcross") },
                      { label: $L.l4877, run: run("home.unmergeCells") },
                  ]),
                  {
                      label: $L.l4878,
                      icon: "vp:i-[solar--widget-4-linear]",
                      run: run("home.formatAsTable", { style: "TableStyleMedium2", header: true }),
                  },
                  sub($L.l4879, "vp:i-[solar--palette-linear]", [
                      {
                          label: $L.l4880,
                          run: run("home.conditionalFormat", {
                              rule: { type: "colorScale", colors: ["#F8696B", "#FFEB84", "#63BE7B"] },
                          }),
                      },
                      {
                          label: $L.l2695,
                          run: run("home.conditionalFormat", { rule: { type: "dataBar", color: "#5B9BD5" } }),
                      },
                      {
                          label: $L.l4881,
                          run: askRun(
                              $L.l4882,
                              "home.conditionalFormat",
                              (v) => ({
                                  rule: { type: "cellIs", operator: "greaterThan", value: v, preset: "greenFill" },
                              }),
                              "100",
                          ),
                      },
                      {
                          label: $L.l4883,
                          run: askRun(
                              $L.l4884,
                              "home.conditionalFormat",
                              (v) => ({
                                  rule: {
                                      type: "cellIs",
                                      operator: "lessThan",
                                      value: v,
                                      preset: "lightRedFillDarkRedText",
                                  },
                              }),
                              "0",
                          ),
                      },
                      {
                          label: $L.l4885,
                          run: askRun($L.l4886, "home.conditionalFormat", (text) => ({
                              rule: { type: "containsText", text, preset: "yellowFill" },
                          })),
                      },
                      {
                          label: $L.l4887,
                          run: run("home.conditionalFormat", { rule: { type: "duplicate", preset: "lightRedFill" } }),
                      },
                      {
                          label: $L.l4888,
                          run: run("home.conditionalFormat", {
                              rule: { type: "top10", rank: 10, preset: "greenFill" },
                          }),
                      },
                      {
                          label: $L.l4889,
                          run: run("home.conditionalFormat", { rule: { type: "iconSet", set: "3Arrows" } }),
                      },
                  ]),
                  sub($L.l4890, "vp:i-[solar--layers-linear]", [
                      { label: $L.l4891, run: run("home.formatAsTable", { style: "TableStyleMedium2", header: true }) },
                      { label: $L.l4892, run: run("home.formatAsTable", { style: "TableStyleMedium7", header: true }) },
                      { label: $L.l4893, run: run("home.formatAsTable", { style: "TableStyleMedium3", header: true }) },
                      { label: $L.l4894, run: run("home.formatAsTable", { style: "TableStyleLight1", header: true }) },
                  ]),
                  { label: $L.l2186, icon: "vp:i-[solar--eraser-linear]", run: run("edit.clearFormats") },
              ]
            : isDeck
              ? [
                    sub($L.l509, "vp:i-[solar--text-bold-linear]", [
                        { label: $L.l519, run: run("format.bold") },
                        { label: $L.l2191, run: run("format.italic") },
                        { label: $L.l521, run: run("format.underline") },
                        { label: $L.l522, run: run("format.strikethrough") },
                        { label: $L.l528, run: run("format.superscript") },
                        { label: $L.l4895, run: run("format.grow") },
                        { label: $L.l4896, run: run("format.shrink") },
                    ]),
                    sub($L.l4897, "vp:i-[solar--align-left-linear]", [
                        { label: $L.l529, run: run("format.alignLeft") },
                        { label: $L.l531, run: run("format.alignCenter") },
                        { label: $L.l530, run: run("format.alignRight") },
                        { label: $L.l2202, run: run("format.align", { align: "justify" }) },
                        { label: $L.l4636, run: run("format.indent") },
                    ]),
                    sub(
                        $L.l4632,
                        "vp:i-[solar--sort-vertical-linear]",
                        [1, 1.15, 1.5, 2].map((lines) => ({
                            label: String(lines),
                            run: run("format.lineSpacing", { lines }),
                        })),
                    ),
                    sub($L.l4856, "vp:i-[solar--list-linear]", [
                        ...["•", "○", "■", "➢", "✓", "–"].map((char) => ({
                            label: `${$L.l4857} ${char}`,
                            run: run("format.bullets", { on: true, char }),
                        })),
                        { label: $L.l2207, run: run("format.numbering", { on: true, scheme: "arabicPeriod" }) },
                        { label: $L.l4898, run: run("format.bullets", { on: false }) },
                    ]),
                    sub(
                        $L.l147,
                        "vp:i-[solar--column-linear]",
                        [1, 2, 3].map((count) => ({
                            label: `${count} ${count == 1 ? $L.l2757 : $L.l2758}`,
                            run: run("format.columns", { count }),
                        })),
                    ),
                ]
              : [];

    // ---------------------------------------------------------------- Data (sheets)
    const data: Array<Item> =
        isSheet && ed
            ? [
                  {
                      label: $L.l4899,
                      icon: "vp:i-[solar--sort-from-top-to-bottom-linear]",
                      run: () =>
                          a.run("data.sort", {
                              header: true,
                              keys: [{ column: (a.activeCell() ?? "A1").replace(/\d+$/, ""), order: "asc" }],
                          }),
                  },
                  {
                      label: $L.l4900,
                      icon: "vp:i-[solar--sort-from-bottom-to-top-linear]",
                      run: () =>
                          a.run("data.sort", {
                              header: true,
                              keys: [{ column: (a.activeCell() ?? "A1").replace(/\d+$/, ""), order: "desc" }],
                          }),
                  },
                  { label: $L.l4901, icon: "vp:i-[solar--filter-linear]", run: run("data.advancedFilter") },
                  "divider",
                  sub($L.l4902, "vp:i-[solar--shield-check-linear]", [
                      {
                          label: $L.l4903,
                          run: askRun(
                              $L.l4816,
                              "data.validation",
                              (v) => ({ type: "list", formula1: `"${v}"`, dropdown: true }),
                              "Yes,No",
                          ),
                      },
                      {
                          label: $L.l4904,
                          run: askRun(
                              $L.l4905,
                              "data.validation",
                              (v) => {
                                  const [lo, hi] = v.split(",").map((x) => x.trim());
                                  return { type: "whole", operator: "between", formula1: lo, formula2: hi ?? lo };
                              },
                              "1,100",
                          ),
                      },
                      {
                          label: $L.l2630,
                          run: run("data.validation", { type: "date", operator: "greater", formula1: "1" }),
                      },
                      { label: $L.l4906, run: run("data.validation", { type: "any", clear: true }) },
                  ]),
                  sub($L.l4907, "vp:i-[solar--tag-linear]", [
                      { label: $L.l4908, run: askRun($L.l4909, "formulas.defineName", (name) => ({ name })) },
                      { label: $L.l4910, run: run("formulas.nameManager") },
                  ]),
                  sub($L.l4911, "vp:i-[solar--lock-keyhole-minimalistic-linear]", [
                      { label: $L.l4912, run: run("review.protectSheet") },
                      { label: $L.l4913, run: run("review.protectWorkbook", { on: true }) },
                      { label: $L.l4914, run: run("review.allowEditRanges", { action: "add", title: "Editable" }) },
                  ]),
                  "divider",
                  sub($L.l4915, "vp:i-[solar--broom-linear]", [
                      { label: $L.l4916, run: run("data.removeDuplicates", { header: true }) },
                      { label: $L.l4917, run: run("data.flashFill") },
                  ]),
                  sub($L.l4918, "vp:i-[solar--column-linear]", [
                      { label: $L.l4919, run: run("data.textToColumns", { delimiters: [","] }) },
                      { label: $L.l4920, run: run("data.textToColumns", { delimiters: [";"] }) },
                      { label: $L.l4921, run: run("data.textToColumns", { delimiters: [" "] }) },
                      { label: $L.l4922, run: run("data.textToColumns", { delimiters: ["\t"] }) },
                  ]),
                  { label: $L.l4923, icon: "vp:i-[solar--chart-square-linear]", run: () => a.pulse($L.l4924) },
                  sub($L.l2728, "vp:i-[solar--folder-linear]", [
                      { label: $L.l4765, run: run("data.group", { by: "rows" }) },
                      { label: $L.l4767, run: run("data.ungroup", { by: "rows" }) },
                  ]),
              ]
            : [];

    // ---------------------------------------------------------------- Slide / Arrange (decks)
    const slide: Array<Item> =
        isDeck && ed
            ? [
                  { label: $L.l4925, icon: "vp:i-[solar--eye-closed-linear]", run: run("slide.hide") },
                  sub($L.l4926, "vp:i-[solar--sort-vertical-linear]", [
                      { label: $L.l4927, run: run("slide.move", { to: 0 }) },
                      { label: $L.l4928, run: run("slide.move", { to: 9999 }) },
                  ]),
                  sub($L.l4929, "vp:i-[solar--palette-linear]", [
                      ...colors.map(([l, c]) => ({ label: l, run: run("design.background", { color: `#${c}` }) })),
                      { label: $L.l1850, run: run("design.background", { reset: true }) },
                      { label: $L.l4930, run: run("design.background", { all: true }) },
                  ]),
                  sub($L.l4931, "vp:i-[solar--pallete-2-linear]", [
                      ...[0, 1, 2, 3].map((i) => ({
                          label: `${$L.l4932} ${i + 1}`,
                          run: run("design.variant", { index: i }),
                      })),
                      ...a.themes().map((name) => ({ label: name, run: run("design.theme", { name }) })),
                  ]),
              ]
            : [];
    const arrange: Array<Item> =
        isDeck && ed
            ? [
                  sub($L.l4933, "vp:i-[solar--align-horizontal-center-linear]", [
                      { label: $L.l4684, run: run("arrange.align", { edge: "center", to: "slide" }) },
                      { label: $L.l4685, run: run("arrange.align", { edge: "middle", to: "slide" }) },
                  ]),
              ]
            : [];

    // ---------------------------------------------------------------- Tools
    const tools: Array<Item> = [
        ed && { label: $L.l4934, icon: "vp:i-[solar--text-field-focus-linear]", run: run("review.spelling") },
        { label: $L.l4935, icon: "vp:i-[octicon--sparkle-fill-24]", run: () => a.pulse($L.l4936) },
        isWord &&
            ed &&
            sub($L.l4937, "vp:i-[solar--book-linear]", [
                {
                    label: $L.l4938,
                    run: askRun($L.l4939, "references.citation", (title) => ({
                        source: { type: "Book", title, author: "" },
                    })),
                },
                { label: $L.l4940, run: run("references.bibliography", { title: "Bibliography" }) },
                ...["APA", "Chicago", "Harvard (Anglia)", "IEEE", "MLA"].map((style) => ({
                    label: `${$L.l1350}: ${style}`,
                    run: run("references.citationStyle", { style }),
                })),
            ]),
        isWord &&
            ed &&
            sub($L.l4941, "vp:i-[solar--hashtag-linear]", [
                { label: $L.l4942, run: run("layout.lineNumbers", { value: "continuous" }) },
                { label: $L.l4943, run: run("layout.lineNumbers", { value: "restartPage" }) },
                { label: $L.l2550, run: run("layout.lineNumbers", { value: "none" }) },
            ]),
        isSheet &&
            sub($L.l3053, "vp:i-[solar--calculator-linear]", [
                { label: $L.l4944, run: run("formulas.calculateNow") },
                { label: $L.l4945, run: run("formulas.calculateSheet") },
            ]),
    ];

    // ---------------------------------------------------------------- PulseIQ (Gemini's menu, on your data)
    const pulse: Array<Item> = [
        isWord && ed && { label: $L.l4946, run: () => a.pulse($L.l4947) },
        isWord && ed && { label: $L.l4948, run: () => a.pulse($L.l4949) },
        isWord && { label: $L.l2090, run: () => a.pulse($L.l4950) },
        isWord && ed && { label: $L.l4951, run: () => a.pulse($L.l4560) },
        isSheet && { label: $L.l4952, run: () => a.pulse($L.l4953) },
        isSheet && ed && { label: $L.l4954, run: () => a.pulse($L.l4955) },
        isSheet && ed && { label: $L.l4956, run: () => a.pulse($L.l4957) },
        isSheet && ed && { label: $L.l4958, run: () => a.pulse($L.l4959) },
        isSheet && ed && { label: $L.l4960, run: () => a.pulse($L.l4961) },
        isSheet && { label: $L.l4962, run: () => a.pulse($L.l4963) },
        isSheet && ed && { label: $L.l4964, run: () => a.pulse($L.l4965) },
        isSheet && ed && { label: $L.l4966, run: () => a.pulse($L.l4967) },
        isDeck && ed && { label: $L.l4968, run: () => a.pulse($L.l4969) },
        isDeck && ed && { label: $L.l4970, run: () => a.pulse($L.l4971) },
        isDeck && ed && { label: $L.l4972, run: () => a.pulse($L.l4973) },
        isDeck && { label: $L.l4974, run: () => a.pulse($L.l4975) },
        isDeck && ed && { label: $L.l4976, run: () => a.pulse($L.l4607) },
        "divider",
        { label: $L.l4977, run: a.pulseBar },
        { label: $L.l2224, run: () => a.pulse() },
    ];

    // ---------------------------------------------------------------- Help
    const help: Array<Item> = [
        { label: $L.l4659, icon: "vp:i-[solar--magnifer-linear]", shortcut: "⌘K", run: a.searchMenus },
        isSheet && { label: $L.l4978, icon: "vp:i-[solar--calculator-linear]", run: run("formulas.insertFunction") },
        { label: $L.l4979, icon: "vp:i-[octicon--sparkle-fill-24]", run: () => a.pulse($L.l4980) },
    ];

    // ---------------------------------------------------------------- PDF: the annotation and page tools as menus
    const pdfInsert: Array<Item> =
        isPdf && ed
            ? [
                  ...(
                      [
                          [$L.l4698, "note", "vp:i-[solar--notes-linear]"],
                          [$L.l4602, "freetext", "vp:i-[solar--text-square-linear]"],
                          [$L.l5032, "callout", "vp:i-[solar--chat-square-linear]"],
                      ] as Array<[string, string, string]>
                  ).map(([label, id, icon]) => ({ label, icon, run: run(`comment.${id}`) })),
                  sub($L.l5033, "vp:i-[solar--pen-2-linear]", [
                      { label: $L.l4567, run: run("comment.highlight") },
                      { label: $L.l4566, run: run("comment.underline") },
                      { label: $L.l4639, run: run("comment.strikeout") },
                      { label: $L.l5034, run: run("comment.squiggly") },
                      { label: $L.l5035, run: run("comment.freehand_highlight") },
                  ]),
                  sub($L.l5036, "vp:i-[solar--pen-new-square-linear]", [
                      { label: $L.l4697, run: run("comment.ink") },
                      { label: $L.l5004, run: run("comment.line") },
                      { label: $L.l4674, run: run("comment.arrow") },
                      { label: $L.l5037, run: run("comment.square") },
                      { label: $L.l5038, run: run("comment.circle") },
                      { label: $L.l5039, run: run("comment.polygon") },
                      { label: $L.l5040, run: run("comment.cloud") },
                  ]),
                  { label: $L.l5041, icon: "vp:i-[solar--stamp-linear]", run: run("comment.stamp") },
                  { label: $L.l5042, icon: "vp:i-[solar--document-add-linear]", run: run("page.insert_blank") },
              ]
            : [];
    const pdfPages: Array<Item> =
        isPdf && ed
            ? [
                  { label: $L.l5043, icon: "vp:i-[solar--restart-linear]", run: run("page.rotate") },
                  { label: $L.l5044, icon: "vp:i-[solar--undo-left-round-linear]", run: run("page.rotate_ccw") },
                  { label: $L.l5045, icon: "vp:i-[solar--copy-linear]", run: run("page.duplicate") },
                  { label: $L.l5042, icon: "vp:i-[solar--document-add-linear]", run: run("page.insert_blank") },
                  { label: $L.l5046, icon: "vp:i-[solar--trash-bin-minimalistic-linear]", run: run("page.delete") },
              ]
            : [];
    const pdfEdit: Array<Item> =
        isPdf && ed ? [{ label: $L.l4699, icon: "vp:i-[solar--eraser-linear]", run: run("comment.eraser") }] : [];
    const pdfView: Array<Item> = isPdf
        ? [
              {
                  label: $L.l5047,
                  icon: "vp:i-[solar--arrow-to-down-right-linear]",
                  run: run("view.fit_width_scrolling"),
              },
              { label: $L.l5048, icon: "vp:i-[solar--document-linear]", run: run("view.fit_one_page") },
              {
                  label: $L.l5049,
                  icon: "vp:i-[solar--maximize-square-minimalistic-linear]",
                  run: run("view.fit_visible"),
              },
              { label: $L.l5050, icon: "vp:i-[solar--list-down-linear]", run: run("view.continuous") },
              { label: $L.l5051, icon: "vp:i-[solar--cursor-linear]", run: run("view.select_tool") },
              { label: $L.l5052, icon: "vp:i-[solar--hand-stars-linear]", run: run("view.hand_tool") },
          ]
        : [];

    // ---------------------------------------------------------------- merge into the base menus
    const extra: Record<string, Array<Item>> = {
        [$L.l2226]: file,
        [$L.l2227]: [...edit, ...pdfEdit],
        [$L.l2228]: [...view, ...pdfView],
        [$L.l2229]: [...insert, ...pdfInsert],
        [$L.l2230]: format,
        [$L.l4666]: data,
        [$L.l4665]: slide,
        [$L.l4676]: arrange,
        [$L.l2231]: tools,
        [$L.l2232]: help,
    };
    const label = (i: Item) => (i && i != "divider" ? i.label : null);
    // base items the Google-style ones replace (Page break → Insert › Break; Line spacing → Line & paragraph spacing…)
    const superseded = new Set([
        $L.l2154,
        $L.l2172,
        $L.l2203,
        $L.l2205,
        $L.l2159,
        $L.l2160,
        $L.l2161,
        $L.l2162,
        $L.l2164,
    ]);
    const merged: Menus = base
        .filter(([title]) => title != $L.l4667) // Extensions held only PulseIQ: it gets its own menu
        .map(([title, items]) => {
            const add = (extra[title] ?? []).filter((x) => x && x != "divider");
            if (!add.length) return [title, items];
            const names = new Set(add.map(label));
            const kept = items
                .filter((i) => !superseded.has(label(i) ?? ""))
                .map((i) => (names.has(label(i)) ? add.find((x) => label(x) == label(i))! : i));
            const keptNames = new Set(kept.map(label));
            const rest = add.filter((x) => !keptNames.has(label(x)));
            return [title, rest.length ? [...kept, "divider", ...rest] : kept];
        });
    // menus the base doesn't have for this editor (a PDF's View, Insert and Pages) go in Google's order
    const order = [$L.l2226, $L.l2227, $L.l2228, $L.l2229, $L.l5053];
    for (const [title, items] of [
        [$L.l2228, pdfView],
        [$L.l2229, pdfInsert],
        [$L.l5053, pdfPages],
    ] as Array<[string, Array<Item>]>) {
        if (!items.some((i) => i && i != "divider") || merged.some(([t]) => t == title)) continue;
        const before = order.slice(0, order.indexOf(title));
        let at = 0;
        merged.forEach(([t], i) => before.includes(t) && (at = i + 1));
        merged.splice(at, 0, [title, items]);
    }
    const toolsAt = merged.findIndex(([t]) => t == $L.l2231);
    merged.splice(toolsAt < 0 ? merged.length - 1 : toolsAt + 1, 0, ["PulseIQ", pulse]);
    return merged.filter(([, items]) => items.some((i) => i && i != "divider"));
};
