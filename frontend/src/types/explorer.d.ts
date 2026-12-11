import type { Placement } from "@floating-ui/dom";

declare global {
    namespace VPTypeExplorer {
        type Query = VPTypeEntities.Basic & {
            input: string;
            source: VPTypeApp.ExtendWithin<VPTypeEntities.Source, "from", "product" | "connection" | "repository">;
            pinned?: boolean;
            repository?: VPTypeRepositories.RepositoryCompound;
            created?: VPTypeApp.DateTime;
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        type Workbench = {
            entity: VPTypeExplorer.Query;
            tab?: HTMLElement;
            enter?: () => void;
            leave?: () => void;
        };

        type SQLHistory = Array<{
            start: VPTypeApp.DateTime;
            end: VPTypeApp.DateTime;
            input: string;
            limit?: number;
            repository?: VPTypeRepositories.RepositoryCompound;
            error?: Error;
            output?: VPTypeExplorer.ResultTable;
            /** rows the run returned (output keeps only the first rows, for a preview) */
            rows?: number;
        }>;

        /**
         * ResultTable structure (mainly when querying).
         * Used for all tabular data formats.
         * Table, View, Procedure & Routine
         */
        type ResultTable = {
            type: "table";
            columns: Array<{ type: VPTypeData.ColumnType; name: string }>;
            rows: Array<Array<any>>;
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        //To be completed (needed only for future)
        type ResultCatalog = {
            type: "catalog";
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        //To be completed (needed only for future)
        type ResultSchema = {
            type: "schema";
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        //To be completed (needed only for future)
        type ResultDatabase = {
            type: "database";
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        //To be completed (needed only for future)
        type ResultDashboard = {
            type: "dashboard";
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        //To be completed (needed only for future)
        type ResultAPI = {
            type: "api";
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        //To be completed
        type ResultFile = {
            type: "file";
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        type ResultCompound =
            | VPTypeExplorer.ResultAPI
            | VPTypeExplorer.ResultFile
            | VPTypeExplorer.ResultTable
            | VPTypeExplorer.ResultSchema
            | VPTypeExplorer.ResultCatalog
            | VPTypeExplorer.ResultDatabase
            | VPTypeExplorer.ResultDashboard;
    }
}
export {};
