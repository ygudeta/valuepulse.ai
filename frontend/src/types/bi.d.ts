import type { EChartsInitOpts } from "echarts";

declare global {
    namespace VPTypeBI {
        type WidgetCommon = VPTypeEntities.Basic & {
            insight?: string;
            query?: string;
            type: VPTypeData.DashboardType;
            created: VPTypeApp.DateTime;
            owner: VPTypeUsers.UserLight;
            grid: {
                w: number;
                h: number;
                x: number;
                y: number;
            };
            semantic?: string; //Semantic ID from board
            /**
             * Metrics
             * Standard quantitative indicators (KPIs)
             * Created and governed within the semantic view
             */
            metrics?: {
                x?: Array<VPTypeData.SemanticView>; //For cartesian plane
                y?: Array<VPTypeData.SemanticView>; //For cartesian plane
                single?: Array<VPTypeData.SemanticView>; //For linear (KPI, Pie, Donut...)
            };
            series?: Array<{
                id: string;
                name: string;
                color?: string;
                rgb?: string; //Raw values "80, 122, 242"
                /** picked by the owner: kept when the board's palette changes */
                custom?: boolean;
            }>;
            sources?: Array<{
                from: string;
                entity: string; //ID of corresponding source entity
            }>;
            /** Yon's internal */
            config?: any;
            /** How the widget is shown, set in the widget editor (drawn client-side; never re-runs the query). */
            display?: VPTypeBI.WidgetDisplay;
            /** One-off plain-language change for the AI when the widget is re-run ("make it monthly"). */
            instruction?: string;
            /** Page (tab) id; none = the board's first page. */
            page?: string;
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        type WidgetDisplay = {
            labels?: boolean;
            legend?: "auto" | "top" | "bottom" | "none";
            sort?: "auto" | "desc" | "asc" | "label";
            top?: number | null;
            format?: "auto" | "number" | "percent" | "currency" | "compact";
            decimals?: number | null;
            goal?: number | null;
            goalLabel?: string;
            /** Target taken from another measure of the widget (its name in the data); wins over the fixed `goal`. */
            goalMeasure?: string | null;
            /** Colour rules by meaning (above / below / between), each with an icon and a text; see core/boardRules.ts */
            rules?: Array<import("@core/boardRules").Rule>;
            /** Table columns: data bars or a colour scale, by column name */
            cellStyle?: Record<string, "bars" | "scale">;
            better?: "higher" | "lower";
            compare?: boolean;
            insight?: boolean;
            /** Charts: how the marks are drawn (Tableau's Marks card) */
            marks?: VPTypeBI.MarksDisplay;
            /** Map widgets: markers and basemap */
            map?: VPTypeBI.MapDisplay;
            /** Seat maps: aircraft shown, measure, per seat */
            seat?: VPTypeBI.SeatDisplay;
            /** Time charts: the date level shown (Tableau's date drill); rolled up in the browser */
            grain?: "auto" | "day" | "week" | "month" | "quarter" | "year";
            /** Quick table calculation on the values (Tableau's quick table calcs): computed in the browser, no re-query */
            calc?: "none" | "running" | "pctTotal" | "diff" | "pctDiff" | "movingAvg" | "rank" | "index";
            /** Analytics pane: reference lines and bands, trend line, forecast */
            analytics?: VPTypeBI.AnalyticsDisplay;
            /** What a click on a mark does (filter is the default) */
            action?: VPTypeBI.WidgetAction | null;
            /** What-if: a board parameter applied to the first measure, drawn as an extra series */
            whatIf?: { param: string; mode: "percent" | "multiply" | "add"; label?: string } | null;
        };

        type AnalyticsDisplay = {
            average?: boolean;
            median?: boolean;
            /** shaded band between the 25th and 75th percentile */
            quartiles?: boolean;
            /** shaded band between the minimum and the maximum */
            minmax?: boolean;
            /** least-squares trend line over the points */
            trend?: "none" | "linear" | "exponential";
            /** periods forecast ahead on a time axis (Holt's linear exponential smoothing), 0 = none */
            forecast?: number;
            /** a reference line at a fixed value, or at a board parameter */
            constant?: number | null;
            constantLabel?: string;
            constantParam?: string | null;
        };

        type WidgetAction =
            | { type: "filter" }
            | { type: "page"; page: string }
            | { type: "url"; url: string }
            | { type: "none" };

        /** A board parameter (Tableau's parameters): a number the viewer changes with a slider; widgets use it in
         * what-if series and reference lines, redrawn in the browser without a query. */
        type BoardParameter = {
            id: string;
            name: string;
            value: number;
            min: number;
            max: number;
            step: number;
            format?: "number" | "percent" | "currency";
        };

        type MarksDisplay = {
            /** size multiplier, 0.5..2: bar thickness, line width, point size */
            size?: number;
            /** point shape on lines, scatter, bubble and radar; "none" hides points on lines */
            shape?: "auto" | "circle" | "square" | "diamond" | "triangle" | "none";
            /** fill opacity, 0.2..1 */
            opacity?: number;
            /** line and area: smooth, straight or step */
            line?: "auto" | "smooth" | "straight" | "step";
            /** bars: rounded or square ends */
            corners?: "round" | "square";
        };

        type SeatDisplay = {
            aircraft?: string;
            measure?: number;
            perSeat?: boolean;
            color?: string;
        };

        type MapDisplay = {
            /** points | regions (choropleth) | flows (geo graph); changes the query */
            layer?: "points" | "regions" | "flows";
            /** choropleth outlines */
            regionLevel?: (typeof import("@elements/MapBoard").REGION_LEVELS)[number];
            /** path map: the N biggest routes, 0 = all */
            top?: number;
            shape?: (typeof import("@elements/MapBoard").MAP_SHAPES)[number];
            /** size multiplier, 0.5..2.5 */
            size?: number;
            /** measure index for size; -1 = one size */
            sizeBy?: number;
            /** measure index for colour; -1 = one colour */
            colorBy?: number;
            /** ramp id, or a hex colour when colorBy is -1 */
            color?: string;
            opacity?: number;
            labels?: boolean;
            basemap?: (typeof import("@elements/MapBoard").MAP_BASEMAPS)[number];
            /** points as a density (heat) surface instead of marks, Tableau's density mark */
            density?: boolean;
            /** background washout 0..0.9: fades the basemap so the data stands out */
            washout?: number;
            /** place names and borders over the basemap (default on) */
            placeNames?: boolean;
            /** signed values: which side of zero is good (from the widget's "better when"; not stored here) */
            better?: "higher" | "lower";
        };

        type WidgetChart = VPTypeBI.WidgetCommon & {
            type: VPTypeData.ChartType;
            option: EChartsInitOpts;
            view?: VPTypeData.ChartView;
        };

        type WidgetKPI = VPTypeBI.WidgetCommon & {
            type: "kpi";
            option: VPTypeData.KPIView;
        };

        type WidgetMap = VPTypeBI.WidgetCommon & {
            type: "map";
            option: VPTypeData.MapView;
        };

        type WidgetSeat = VPTypeBI.WidgetCommon & {
            type: "seatmap";
            option: {
                aircraft?: Array<{ type: string; fares: Array<{ fare: string; values: Array<number | null> }> }>;
                measures?: Array<{ name: string; format?: string; additive?: boolean }>;
            };
        };

        type WidgetTable = VPTypeBI.WidgetCommon & {
            type: "table";
            option: VPTypeData.TableView;
        };

        type WidgetHTML = VPTypeBI.WidgetCommon & {
            type: "html";
            option: {
                value: VPTypeApp.HTMLMarkup;
            };
        };

        type WidgetCompound =
            | VPTypeBI.WidgetChart
            | VPTypeBI.WidgetKPI
            | VPTypeBI.WidgetMap
            | VPTypeBI.WidgetSeat
            | VPTypeBI.WidgetTable
            | VPTypeBI.WidgetHTML;

        type BoardLight = VPTypeEntities.Basic & {
            status: VPTypeEntities.Status;
            created: VPTypeApp.DateTime;
            owner: VPTypeUsers.UserLight;
            refreshed?: VPTypeApp.DateTime;
            images?: {
                light?: string;
                dark?: string;
            };
            counts?: {
                widgets?: number;
            };
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        type BoardFull = VPTypeBI.BoardLight & {
            schedule?: VPTypeJobs.Schedule;
            /** every refresh schedule, each with its own paused flag */
            schedules?: Array<VPTypeJobs.Schedule> | null;
            widgets?: Array<VPTypeBI.WidgetCompound>; //To be attached only on board details
            sources?: Array<VPTypeApp.ExtendWithin<VPTypeEntities.Source, "from", "product" | "repository" | "query">>;
            semantics?: Array<VPTypeData.SemanticsViews>;
            filters?: Array<VPTypeApp.FilterSelect | VPTypeApp.FilterRange | VPTypeApp.FilterDate>;
            /** What-if parameters: sliders on the board, used by widgets in the browser */
            parameters?: Array<VPTypeBI.BoardParameter>;
            /** Pages (tabs), in order. Empty = one page. A widget without a page is on the first page. */
            pages?: Array<VPTypeBI.BoardPage>;
            /** Colours set for values (Edit colours): the value as shown -> hex; every chart of the board follows them */
            valueColors?: Record<string, string>;
            /** Calculated fields written on the board (BICalcEditor) */
            calculations?: Array<{
                id: string;
                name: string;
                formula: string;
                sql: string;
                kind: "measure" | "dimension";
                semantic: string;
                format?: "number" | "percent" | "currency";
            }>;
            /** Chart palette id ("pulse" default, "classic", "colorblind") */
            palette?: string;
        };

        type BoardPage = { id: string; name: string };
    }
}
export {};
