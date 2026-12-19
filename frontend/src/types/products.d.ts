import type { EChartsInitOpts } from "echarts";

declare global {
    namespace VPTypeProducts {
        type Kit = "asset" | "360";

        type Lifecycle = "certified" | "archived" | "draft";

        type Deprecation = {
            at: string;
            reason: string;
            retireOn?: string | null;
            replacementId?: string | number | null;
            replacementName?: string | null;
        };

        type Usage = { queries: number; boards: number; people: number; days?: number };

        type BaseLight = VPTypeEntities.Basic & {
            status: VPTypeEntities.Status;
            kit: VPTypeProducts.Kit;
            department: VPTypeCompanies.Department;
            certification?: VPTypeEntities.Operation & {
                /** set while the product is deprecated: why, when, retire date and what to use instead */
                deprecated?: Deprecation;
            };
            /** use over the last 30 days as counts only (never names) */
            usage?: Usage;
            /** internal (default), confidential or restricted */
            sensitivity?: "internal" | "confidential" | "restricted";
            archival?: VPTypeEntities.Operation;
            symbol?: string;
            color?: string;
        };

        type BaseFull = VPTypeProducts.BaseLight & {
            sla: number;
            created: VPTypeApp.DateTime;
            owner: VPTypeUsers.UserLight;
            /** Approval tiers */
            approvals: Array<{
                step: number;
                /** Request approval min hours */
                sla: number;
                signatory: VPTypeUsers.UserLight;
            }>;
            /** Custodians (owners) */
            custodians: Array<VPTypeUsers.UserLight>;
        };

        type AssetLight = VPTypeProducts.BaseLight & {
            kit: "asset";
            connection: VPTypeConnections.ConnectionLight;
            repository: VPTypeRepositories.RepositoryCompound;
        };

        type AssetFull = VPTypeProducts.AssetLight & VPTypeProducts.BaseFull;

        type ThreeSixtyLight = VPTypeProducts.BaseLight & {
            kit: "360";
            assets: Array<VPTypeProducts.AssetLight>;
        };

        type ThreeSixtyFull = VPTypeProducts.ThreeSixtyLight & VPTypeProducts.BaseFull;

        type CompoundLight = VPTypeProducts.AssetLight | VPTypeProducts.ThreeSixtyLight;
        type CompoundFull = VPTypeProducts.AssetFull | VPTypeProducts.ThreeSixtyFull;

        type Glossary = {
            id: string;
            content: VPTypeApp.MarkdownDocument;
            governance?: any;
            reviewers?: Array<{ id: number; name: string; email?: string }>;
            me?: number;
        };

        type Insights = {
            sla: number;
            kpis: Array<{
                label: string;
                value: string;
            }>;
            metrics: Array<{
                label: string;
                value: string;
            }>;
            charts: Array<{
                id: string;
                name: string;
                option: EChartsInitOpts;
            }>;
        };

        type OntologyEdge = {
            source: string;
            target: string;
            label: string;
            description?: string;
            /** Join columns set on the relationship: source = a column of the source entity's table */
            join?: Array<{ source: string; target: string }> | null;
        };

        type OntologyEntityNode = {
            key: string;
            name: string;
            type: string;
            attributes: Array<{
                name: string;
                type: string;
                description?: string;
                /** Physical column of the entity's table this attribute reads */
                column?: string | null;
                /** false: matches no real column (always empty, likely hallucinated); null/undefined: entity has no table to check */
                grounded?: boolean | null;
                /** "owners": only the product's owner, custodians and approvers see the values */
                access?: "owners" | null;
            }>;
            /** "owners": only the product's owner, custodians and approvers see this entity's rows */
            access?: "owners" | null;
            /** Columns of the entity's mapped table; absent when the entity isn't mapped to a table */
            columns?: Array<{ name: string; type?: string; label?: string | null }> | null;
            /** Source table the entity reads (catalog full name), when it is mapped. */
            table?: string | null;
            /** Names of the entity's computed properties (usable as automation conditions) */
            computed?: Array<string> | null;
            color?: string;
            symbol?: string;
            description?: string;
            instances?: number;
            /** Human review state of this AI-generated entity */
            review?: { status: "ai" | "reviewed" | "edited"; by?: string | null; at?: VPTypeApp.DateTime | null };
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        /**
         * OntologyItemValues
         * Index based values of the corresponding entity attributes
         * VPTypeProducts.OntologyEntityNode["attributes"][i]
         */
        type OntologyItemValues = Array<string | number | boolean | null>;

        type OntologyItemNode = {
            key: string;
            name: string;
            values: VPTypeProducts.OntologyItemValues;
            /** The source row: every column of the table by its physical name (the source of truth) */
            fields?: Record<string, unknown> | null;
            /**
             * Entity
             * Key of the corresponding entity node
             * VPTypeProducts.OntologyEntityNode["key"]
             */
            entity?: string;
        };

        type OntologyEntitiesGraph = {
            /** Ontology version; sent back with every change so stale edits are rejected */
            version?: number;
            certification?: {
                status: "draft" | "certified";
                by?: string | null;
                at?: VPTypeApp.DateTime | null;
                version?: number | null;
            };
            /** Most recent human changes, newest first */
            history?: Array<{ at: VPTypeApp.DateTime; by?: string | null; action: string; summary: string }>;
            description: string;
            entities: Array<VPTypeProducts.OntologyEntityNode>;
            edges: Array<VPTypeProducts.OntologyEdge>;
            /** Decision rules (crew duty limits, driver hours, labor rules) certified with the ontology */
            rules?: Array<VPTypeProducts.OntologyRule>;
        };

        /** A decision rule DecisionIQ enforces when it plans (see OntologyRules). */
        type OntologyRule = {
            id: string;
            name: string;
            description?: string | null;
            /** Rule shape the solver knows: qualification, max_duty_span, min_rest_before_duty, max_work_rolling, ... */
            kind: string;
            /** Entity key the rule applies to */
            appliesTo: string;
            severity: "hard" | "soft";
            penalty?: number | null;
            enabled: boolean;
            pack?: string | null;
            citation?: string | null;
            source?: string | null;
            params?: Record<string, any> | null;
            updatedBy?: string | null;
            updatedAt?: VPTypeApp.DateTime | null;
        };

        /** A question answered as a path through the ontology (see OntologyInvestigation). */
        type InvestigationStep = {
            index: number;
            entity: string;
            entityName: string;
            /** How this step is reached from the previous one, e.g. "Disruption impacts Flight" */
            via?: string | null;
            purpose?: string | null;
            filters: Array<string>;
            count?: number | null;
            /** All rows in this entity's table, to read the count as a share */
            tableTotal?: number | null;
            /** Data-quality caveat, e.g. ids reused in the source -> upper bound */
            caveat?: string | null;
            /** The count is only the linked part (rows missing on one side of the join), never a total */
            coverage?: string | null;
            measures: Array<{ label: string; value?: number | null; recorded?: number | null }>;
            breakdowns: Array<{ attribute: string; values: Array<{ value: string; count: number }> }>;
            columns: Array<string>;
            examples: Array<VPTypeProducts.OntologyItemNode>;
            rankedBy?: string | null;
            /** The SQL behind this step (read-only), shown under "Show how" */
            sql?: string | null;
        };

        type InvestigationResult = {
            id?: string | null;
            question: string;
            /** How the question was read (makes ambiguity and proxies visible) */
            reading?: string | null;
            /** Bottom line in 1-2 sentences */
            headline?: string | null;
            highlights?: Array<string>;
            nextStep?: string | null;
            /** Questions the user can click to ask next */
            followUps?: Array<string>;
            /** Same answer as Markdown (plain renderers) */
            summary?: string | null;
            steps: Array<VPTypeProducts.InvestigationStep>;
            notInData: Array<string>;
            warnings: Array<string>;
            error?: string | null;
            /** "Which X have the most Y": X ranked by a count or total of their Y */
            ranking?: {
                step: number;
                by: number;
                entityName: string;
                label: string;
                agg: string;
                rows: Array<{
                    key: string;
                    name: string;
                    value?: number | null;
                    fields?: Record<string, unknown> | null;
                }>;
                sql?: string | null;
            } | null;
            /** The answer as a graph: the rows it is based on, linked by the path's joins */
            graph?: VPTypeProducts.InvestigationGraph | null;
            /** Where the queries ran, e.g. "BigQuery · retail" */
            source?: string | null;
            /** Where the time went (ms): plan, queries, ranking, summary, graph, total */
            timings?: Record<string, number> | null;
            /** Answered from memory (same question, same data, last few minutes) */
            cached?: boolean;
        };

        type InvestigationGraph = {
            nodes: Array<{
                key: string;
                name: string;
                entity: string;
                entityName: string;
                step: number;
                rank?: number | null;
                measure?: number | null;
                columns: Array<string>;
                values: Array<unknown>;
                fields?: Record<string, unknown> | null;
                /** "group": a value the answer breaks its rows down by (e.g. a disruption type) */
                kind?: "row" | "group";
                count?: number | null;
            }>;
            edges: Array<{ source: string; target: string; label?: string | null }>;
        };

        type OntologyItemsGraph = {
            nodes: Array<VPTypeProducts.OntologyItemNode>;
            edges: Array<VPTypeProducts.OntologyEdge>;
            summary?: string;
        };

        type OntologyItemsData = Array<{
            key: string;
            values: VPTypeProducts.OntologyItemValues;
        }>;
    }
}
export {};
