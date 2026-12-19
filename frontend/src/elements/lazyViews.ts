import { lazyPage } from "@core/lazyPage";
import type { ChartBoard as ChartBoardView } from "@elements/ChartBoard";
import type { MapBoard as MapBoardView } from "@elements/MapBoard";
import type { SyntaxHighlighter as SyntaxHighlighterView } from "@elements/SyntaxHighlighter";
import type { EditorText as EditorTextView } from "@elements/EditorText";
import type { GraphBoard as GraphBoardView } from "@elements/GraphBoard";
import type { OssieSemantics as OssieSemanticsView } from "@elements/OssieSemantics";
import type { BIBoardUpsert as BIBoardUpsertView } from "@modules/bi/BIBoardUpsert";
import type { DataGrid as DataGridView } from "@elements/DataGrid/DataGrid";

/**
 * Heavy parts (charts, maps, code highlighting, the rich-text editor, graphs, the dashboard builder with its code
 * editor) are downloaded the first time one is shown, not with the screen that may show it. Use these in place of
 * the real components wherever a screen that must open fast can reach them. They have the real components' types.
 */
const lazyView = <C>(load: () => Promise<unknown>) => lazyPage(load as () => Promise<any>, true) as unknown as C;

export const ChartBoard = lazyView<typeof ChartBoardView>(() => import("@elements/ChartBoard").then((x) => x.ChartBoard));
export const MapBoard = lazyView<typeof MapBoardView>(() => import("@elements/MapBoard").then((x) => x.MapBoard));
export const SyntaxHighlighter = lazyView<typeof SyntaxHighlighterView>(() => import("@elements/SyntaxHighlighter").then((x) => x.SyntaxHighlighter));
export const EditorText = lazyView<typeof EditorTextView>(() => import("@elements/EditorText").then((x) => x.EditorText));
export type GraphBoard = GraphBoardView;
export const GraphBoard = lazyView<typeof GraphBoardView>(() => import("@elements/GraphBoard").then((x) => x.GraphBoard));
export const OssieSemantics = lazyView<typeof OssieSemanticsView>(() => import("@elements/OssieSemantics").then((x) => x.OssieSemantics));
export const BIBoardUpsert = lazyView<typeof BIBoardUpsertView>(() => import("@modules/bi/BIBoardUpsert").then((x) => x.BIBoardUpsert));
// the canvas grid runs on DuckDB-WASM: both are downloaded when a grid is first shown
export type DataGrid = DataGridView;
export const DataGrid = lazyView<typeof DataGridView>(() => import("@elements/DataGrid/DataGrid").then((x) => x.DataGrid));
