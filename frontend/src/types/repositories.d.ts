import type { EChartsInitOpts } from "echarts";

declare global {
    namespace VPTypeRepositories {
        /**
         * Definition (Structure)
         * How data or logic is organized within a repository.
         * Refer `RepositoryDefinitionFull` for full implementaion.
         *
         * Catalog:	    Hierarchical structure of datasets, databases, or services it contains
         * Schema:      Definitions of tables, views, procedures, etc. within a database
         * Database:    Collection of schemas, tables, and relationships between them
         * Table:       Column names, data types, constraints, indexes
         * View:        Output structure of the view (columns, types), derived from SQL logic
         * Procedure:   Input/output parameters, return types, internal logic structure
         * Routine:     Similar to procedure; includes function signature and return type
         * File:        File format (CSV, JSON, XML), field definitions, encoding
         * Directory:   Folder structure, file types, naming conventions
         * API:         Endpoint definitions, request/response formats, authentication schema
         * Dashboard:   Layout of visual components, data sources, filters, metrics displayed
         */
        type RepositoryDefinitionLight = VPTypeEntities.Basic & {
            type: VPTypeData.DefinitionType;
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        /** One stored value of a categorical column (value dictionary). */
        type ColumnValue = {
            value: string | null;
            count: number;
            meaning?: string | null;
            /** "ai" (draft) or "person" (certified) */
            meaningBy?: string | null;
            meaningByName?: string | null;
            meaningAt?: string | null;
        };

        type RepositoryDefinitionFull = VPTypeRepositories.RepositoryDefinitionLight & {
            ordinal?: number;
            /** Value dictionary of a categorical column (stored values, counts, meanings) */
            values?: Array<VPTypeRepositories.ColumnValue> | null;
            /** Structured description: short label and rule of use (AI draft or confirmed by a person) */
            facts?: { label?: string | null; rule?: string | null; by?: string | null; byName?: string | null } | null;
            tags?: Array<string>;
            classification?: {
                /**
                 * Classification Semantic
                 * Parent or group of classification attributes
                 */
                semantic: {
                    key: string;
                    label: string;
                };
                /**
                 * Classification Attribute
                 * The actual classification value to be set
                 */
                attribute: {
                    key: string;
                    label: string;
                };
                /** identifier | measure | category | datetime | location | text | flag */
                kind?: string;
                /** for measures: years, hours, nm, seats, USD, % */
                unit?: string;
                /** public | internal | confidential | restricted */
                sensitivity?: string;
                /** PII, PCI, PHI, GDPR, CCPA */
                regulations?: Array<string>;
                /** 0..1 */
                confidence?: number;
                /** why it was classified this way */
                evidence?: string;
                /** pattern | ai | person */
                method?: string;
                /** e.g. "Numbers stored as text" */
                storageIssue?: string;
                /** for categories: the values seen */
                allowedValues?: Array<string>;
            };
            //Generated or Assigned rules
            rules?: Array<VPTypeRepositories.QualityRule>;
            //Masking regulation to be completed
            masking?: any;
        };

        type RuleConditionText = {
            id: string;
            type: "text";
            label: string;
            note?: string;
            value?: string;
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        type RuleConditionNumber = {
            id: string;
            type: "number";
            label: string;
            note?: string;
            value?: number;
            min?: number;
            max?: number;
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        type RuleConditionDate = {
            id: string;
            type: "date";
            label: string;
            note?: string;
            value?: VPTypeApp.DateTime;
            min?: VPTypeApp.DateTime;
            max?: VPTypeApp.DateTime;
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        type RuleConditionSelect = {
            id: string;
            type: "select";
            label: string;
            note?: string;
            value?: string;
            options: Array<{
                id: string;
                label: string;
            }>;
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        type RuleConditionRadio = {
            id: string;
            type: "radio";
            label: string;
            note?: string;
            value?: string;
            options: Array<{
                id: string;
                label: string;
            }>;
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        type RuleConditionCheck = {
            id: string;
            type: "check";
            label: string;
            note?: string;
            value?: Array<string>;
            options: Array<{
                id: string;
                label: string;
            }>;
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        type RuleConditionCompound =
            | VPTypeRepositories.RuleConditionText
            | VPTypeRepositories.RuleConditionNumber
            | VPTypeRepositories.RuleConditionDate
            | VPTypeRepositories.RuleConditionSelect
            | VPTypeRepositories.RuleConditionRadio
            | VPTypeRepositories.RuleConditionCheck;

        type QualityRule = {
            id: string;
            label: string;
            color?: VPTypeEnums.ColorNamed;
            note?: string;
            conditions?: Array<VPTypeRepositories.RuleConditionCompound>;
        };

        type QualityResult = {
            passed: number;
            failed: number;
            warning: number;
            suspicious: number;
        };

        /**
         * Quality Profile
         * Outlines the expected & actual quality.
         * Inherits selected fields and patches with results.
         */
        type QualityProfileLight = VPTypeEntities.Basic & {
            created: VPTypeApp.DateTime;
            owner?: VPTypeUsers.UserLight;
            schedule?: VPTypeJobs.Schedule;
        };

        type QualityProfileFull = VPTypeRepositories.QualityProfileLight & {
            /** aggregated: Aggregated results of all rules */
            aggregated: VPTypeRepositories.QualityResult;
            /** checks: List of augmented VPTypeRepositories.RepositoryDefinitionLight */
            checks: Array<
                VPTypeRepositories.RepositoryDefinitionLight & {
                    rules: Array<
                        VPTypeRepositories.QualityRule & {
                            /** Conditions augmented with corresonding results */
                            conditions: Array<
                                VPTypeRepositories.RuleConditionCompound & VPTypeRepositories.QualityResult
                            >;
                            /**
                             * Chart
                             * Visualization of aggregated
                             * or selective results of conditions.
                             */
                            chart?: {
                                title: string;
                                option: EChartsInitOpts;
                            };
                            /** Summary text */
                            summary?: string;
                        }
                    >;
                    /**
                     * Score out of 5
                     * Calculated based on gross result
                     * of conditions of each rule.
                     */
                    score: number;
                    /**
                     * Common, custom or extra findings
                     * eg. missing, distinct, mean, min, max...
                     */
                    findings?: Array<{
                        label: string;
                        value: string;
                    }>;
                }
            >;
        };

        type QualityInsights = {
            /**
             * Integrity - Multiple line charts
             * =================================
             * Freshness Score - Data Delay Index
             * How far the current data age changes from its expected delivery time.
             * (Current Time - Max(Created_At)) / Expected Sync Interval.
             * ---------------------------------
             * Deviation (Volume Drift)
             * Sudden spikes or drops in counts compared to historical averages.
             * Precentage from 30-day moving average.
             * ---------------------------------
             * Stability
             * Frequency of unplanned changes to definitions & data types.
             * Number of schema changes per month.
             */
            integrity: {
                dates: Array<string>;
                freshness: Array<number>;
                deviation: Array<number>;
                stability: Array<number>;
            };
            /** Counts over time */
            counts: {
                label: VPTypeData.FigureFlag; //Mostly "rows"
                data: Array<{
                    date: VPTypeApp.DateTime;
                    value: number;
                }>;
            };
            analyzed: Array<{
                label: VPTypeData.FigureFlag;
                value: string;
            }>;
            rules: Array<{
                label: string;
                note?: string;
                result: VPTypeRepositories.QualityResult;
            }>;
        };

        type RepositoryQuality = VPTypeRepositories.QualityInsights & {
            summary?: string; //AI generated summary
            /** the latest run: completed or failed (with why) and its counts */
            lastRun?: {
                at: string;
                status: "completed" | "failed";
                error?: string;
                passed: number;
                failed: number;
                blockingFailed: number;
                accepted?: number;
                errors: number;
                unsupported: number;
                skipped: number;
                rows: number;
            };
            /** the last runs, oldest first */
            history?: Array<{
                at: string;
                status: "completed" | "failed";
                error?: string;
                passed: number;
                failed: number;
                blockingFailed: number;
                errors: number;
                rows: number;
            }>;
            /** every check of the latest completed run, worst first */
            checks?: Array<{
                ruleId: string;
                column: string;
                type: string;
                severity: "blocking" | "warning";
                status: "Success" | "Failed" | "Skipped" | "Error" | "Unsupported" | "Accepted";
                failingRows?: number;
                detail?: string;
                ruleId?: string;
                columnId?: string;
                conditions?: Record<string, any>;
                issue?: {
                    key: string;
                    status: "Open" | "Accepted";
                    since: string;
                    ownerId?: number;
                    ownerName?: string;
                    acceptedUntil?: string;
                    acceptReason?: string;
                    acceptedBy?: string;
                };
            }>;
            definitions: Array<
                VPTypeRepositories.RepositoryDefinitionLight & {
                    minimum?: number;
                    maximum?: number;
                    mean?: number;
                    median?: number;
                    unique: {
                        count: string;
                        percentage: number; //Out of 100
                    };
                    missing: {
                        count: string;
                        percentage: number; //Out of 100
                    };
                    nulls: {
                        count: string;
                        percentage: number; //Out of 100
                    };
                }
            >;
        };

        type RepositoryBase = VPTypeEntities.Basic & {
            type: VPTypeData.Artifact;
            /** Full path (catalog.schema[db].table, disk.folder.file ...) */
            path?: string;
            /** Resource countable figures */
            figure: {
                label: VPTypeData.FigureFlag;
                value: string;
            };
            platform?: VPTypeEnums.PlatformProfile;
            /**
             * Items & Definitions, which can be substantial,
             * they are not automatically included in every instance.
             * Instead, they’re loaded dynamically based on requirement.
             * We achieve this by leveraging URL query parameters,
             * to provide access or referencing the relevant context.
             */
            items?: Array<VPTypeRepositories.RepositoryCompound>;
            /**
             * Include definitions only in repository details.
             * It is recommended to exclude in light repository.
             */
            definitions?: Array<VPTypeRepositories.RepositoryDefinitionFull>;
            /** Additonal fields specific to the repository or states for UI*/
            [key: string]: any;
        };

        type RepositoryFile = VPTypeRepositories.RepositoryBase & {
            type: "file";
            flag: VPTypeData.FileType;
            size: string;
            created?: VPTypeApp.DateTime;
            modified?: VPTypeApp.DateTime;
            items: Array<VPTypeRepositories.RepositoryFile>;
        };

        //To be completed (needed only for future)
        type RepositoryDashboard = VPTypeRepositories.RepositoryBase & {
            type: "dashboard";
            flag: VPTypeData.DashboardType;
        };

        //To be completed (needed only for future)
        type RepositoryAPI = VPTypeRepositories.RepositoryBase & {
            type: "api";
            flag: VPTypeData.APIType;
            items: Array<VPTypeRepositories.RepositoryAPI>;
        };

        type RepositoryTable = VPTypeRepositories.RepositoryBase & {
            type: "table";
        };

        type RepositoryView = VPTypeRepositories.RepositoryBase & {
            type: "view";
        };

        type RepositoryProcedure = VPTypeRepositories.RepositoryBase & {
            type: "procedure";
        };

        type RepositoryJob = VPTypeRepositories.RepositoryBase & {
            type: "job";
        };

        /**
         * RepositorySchema
         * Logical namespace inside a Database or Catalog
         */
        type RepositorySchema = VPTypeRepositories.RepositoryBase & {
            type: "schema";
            items: Array<
                | VPTypeRepositories.RepositoryTable
                | VPTypeRepositories.RepositoryView
                | VPTypeRepositories.RepositoryProcedure
            >;
        };

        type RepositoryDatabase = VPTypeRepositories.RepositoryBase & {
            type: "database";
            items: Array<
                | VPTypeRepositories.RepositoryTable
                | VPTypeRepositories.RepositoryView
                | VPTypeRepositories.RepositoryProcedure
            >;
        };

        type RepositoryCatalog = VPTypeRepositories.RepositoryBase & {
            type: "catalog";
            items: Array<VPTypeRepositories.RepositorySchema | VPTypeRepositories.RepositoryDatabase>;
        };

        type RepositoryDatalake = VPTypeRepositories.RepositoryBase & {
            type: "datalake";
            items: Array<
                | VPTypeRepositories.RepositoryCatalog
                | VPTypeRepositories.RepositorySchema
                | VPTypeRepositories.RepositoryDatabase
            >;
        };

        type RepositoryWarehouse = VPTypeRepositories.RepositoryBase & {
            type: "warehouse";
            items: Array<
                | VPTypeRepositories.RepositoryCatalog
                | VPTypeRepositories.RepositorySchema
                | VPTypeRepositories.RepositoryDatabase
            >;
        };

        type RepositoryCompound =
            | VPTypeRepositories.RepositoryDatalake
            | VPTypeRepositories.RepositoryWarehouse
            | VPTypeRepositories.RepositoryCatalog
            | VPTypeRepositories.RepositorySchema
            | VPTypeRepositories.RepositoryDatabase
            | VPTypeRepositories.RepositoryTable
            | VPTypeRepositories.RepositoryView
            | VPTypeRepositories.RepositoryProcedure
            | VPTypeRepositories.RepositoryDashboard
            | VPTypeRepositories.RepositoryAPI
            | VPTypeRepositories.RepositoryFile
            | VPTypeRepositories.RepositoryJob;

        type Lineage = {
            base: VPTypeRepositories.RepositoryCompound;
            sources: Array<VPTypeRepositories.RepositoryCompound>;
            targets: Array<VPTypeRepositories.RepositoryCompound>;
            /** Column-level lineage of the base table, from the source system */
            columns?: Array<ColumnFlow>;
            refreshedAt?: string;
            /** True when the source could not be read for lineage (empty lists do not mean "no lineage") */
            unavailable?: boolean;
        };

        type ColumnFlow = {
            direction: "upstream" | "downstream" | string;
            sourceTable: string;
            sourceColumn: string;
            targetTable: string;
            targetColumn: string;
            entityType?: string;
            lastSeen?: string;
        };
    }
}
export {};
