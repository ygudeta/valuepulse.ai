declare global {
    namespace VPTypeData {
        type Artifact =
            | "datalake"
            | "warehouse"
            | "catalog"
            | "schema"
            | "database"
            | "table"
            | "view"
            | "procedure"
            | "file"
            | "folder"
            | "dashboard"
            | "api"
            | "job";

        type FileType = "file" | "folder" | "link";

        type APIType = "collection" | "document" | "controller";

        type ColumnType =
            | "int"
            | "integer"
            | "bigint"
            | "varchar"
            | "text"
            | "date"
            | "timestamp"
            | "timestamp with time zone"
            | "boolean"
            | "decimal"
            | "float"
            | "double"
            | "primarykey"
            | "foreignkey"
            | "fixed"
            | "location";

        type ChartType =
            | "bar"
            | "line"
            | "area"
            | "combo"
            | "pie"
            | "donut"
            | "gauge"
            | "radar"
            | "scatter"
            | "tree"
            | "sankey"
            | "funnel"
            | "candle"
            | "graph"
            | "chord"
            | "heatmap"
            | "boxplot"
            | "treemap"
            | "sunburst"
            | "bubble";

        type DashboardType =
            //Chart types
            | VPTypeData.ChartType
            //Custom types
            | "kpi"
            | "map"
            | "seatmap"
            | "html"
            | "table";

        type FigureFlag =
            | "size"
            | "rows"
            | "columns"
            | "charts"
            | "queries"
            | "requests"
            | "views"
            | "transferred"
            | "storage"
            | "tables"
            | "schemas"
            | "databases"
            | "assets"
            | "checks";

        type DefinitionType =
            VPTypeData.ColumnType | VPTypeData.FileType | VPTypeData.DashboardType | VPTypeData.APIType;

        type SemanticView = VPTypeEntities.Basic & {
            flag: "dimension" | "measure" | "relationship" | "column";
            type: VPTypeData.DefinitionType;
            expression: string;
            synonym?: string;
            display?: string;
            label?: string; //Added after seeing Yon's data
            description?: string;
        };

        type SemanticsViews = VPTypeEntities.Basic & {
            /** "metric_view": a table's measures with the fields of the tables it looks up; else a table */
            type?: string;
            dimensions?: Array<VPTypeData.SemanticView>;
            measures?: Array<VPTypeData.SemanticView>;
            relationships?: Array<VPTypeData.SemanticView>;
            columns?: Array<VPTypeData.SemanticView>;
        };

        type TableView = {
            columns: Array<VPTypeApp.HTMLMarkup>;
            rows: Array<Array<VPTypeApp.HTMLMarkup>>;
            limit?: number;
        };

        type DiskView = {
            letter: string;
            name: string;
            used: {
                value: number;
                label: string;
            };
            capacity: {
                value: number;
                label: string;
            };
        };

        type MapView = {
            static?: Array<
                VPTypeEntities.Basic & {
                    color?: string;
                    symbol?: string;
                    scale?: number;
                    /** a flow's end (drawn as a small neutral dot) */
                    endpoint?: boolean;
                    /** Each measure on 0..1, in the order of `measures` */
                    m?: Array<number | null>;
                    latlon: [latitude: string, longitude: string];
                    extra?: Array<VPTypeApp.HTMLMarkup>;
                }
            >;
            /** points (default) | regions (choropleth) | flows (geo graph) */
            layer?: "points" | "regions" | "flows";
            /** Choropleth: one value per state / country, matched to outlines by code or name */
            regionLevel?: "us-state" | "country" | "province" | "us-county" | "us-zip";
            /** the column the regions come from (a click filters the board by it) */
            dimension?: string;
            regions?: Array<{ id: string; code?: string; name?: string; note?: string; m?: Array<number | null> }>;
            /** Geo graph: one line per from -> to pair */
            flows?: Array<{
                id: string;
                name?: string;
                note?: string;
                from: [number, number];
                to: [number, number];
                m?: Array<number | null>;
            }>;
            /** The numeric columns behind the points (size / colour can follow any of them) */
            measures?: Array<{ name: string; min: number; max: number; minLabel: string; maxLabel: string }>;
            moving?: Array<
                VPTypeEntities.Basic & {
                    color?: VPTypeEnums.ColorNamed;
                    symbol?: string;
                    positions: Array<{
                        latlon: [latitude: string, longitude: string];
                        time: VPTypeApp.DateTime;
                        extra?: Array<VPTypeApp.HTMLMarkup>;
                    }>;
                }
            >;
        };

        type TreeView = {
            name: string;
            value?: number;
            children?: VPTypeData.TreeView;
        };

        type KPIView = {
            value: string | number;
            trend?: "up" | "down";
            sign?: "positive" | "negative";
            color?: string;
            symbol?: string;
            chart?: EChartsInitOpts;
            type?: "currency" | "percent" | "time" | "volume";
        };

        type ChartView = {
            type: VPTypeData.ChartType;
            /**
             * Dataset
             * Major Structure.
             * Used for most chart types.
             */
            dataset: {
                dimensions: Array<{
                    name: string;
                    type?: "number" | "ordinal" | "time"; //Fallback is "number"
                }>;
                source: Array<Array<string | number> | Array<Array<string | number>>>;
            };
            /**
             * Tree
             * Special - Hierarchichal structure.
             * Only used for "tree", "treemap" & "sunburst".
             */
            tree: Array<{
                name: string;
                value?: number;
                children?: VPTypeData.ChartView["tree"];
                collapsed?: boolean;
            }>;
            /**
             * Graph
             * Special - Connection Matrix.
             * Only used for "graph".
             */
            graph: {
                categories: Array<{ name: string }>;
                links: Array<{
                    source: string;
                    target: string;
                }>;
                nodes: Array<{
                    category: number | string; //Category index or name
                    id: string;
                    name: string;
                    value: number;
                }>;
            };
            /**
             * Encode
             * Indexes or names in dataset dimensions.
             * It is not used mostly, just for mapping.
             */
            encode?: {
                /** For all types */
                tooltip?: Array<number | string>;
                /** For grid/cartesian */
                x?: Array<number | string>;
                y?: Array<number | string>;
                /** For singleAxis */
                single?: Array<number | string>;
                /** For polar */
                radius?: Array<number | string>;
                angle?: Array<number | string>;
                /** For geo */
                lng?: Array<number | string>;
                lat?: Array<number | string>;
                /** For specials -  without coordinate (pie, funnel, sankey) */
                value?: Array<number | string> | number;
                itemName?: Array<number | string>;
                source?: number;
                target?: number;
            };
        };
    }
}
export {};
