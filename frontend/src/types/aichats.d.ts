import type { EChartsInitOpts } from "echarts";

declare global {
    namespace VPTypeAIChats {
        type StepFlag =
            /** Query Assistant Related */
            | "analyzing_sql_structure_and_schema"
            | "ontology"
            /** Product & Repository Related */
            | "determining_user_intent"
            | "intent_data_analysis"
            | "intent_general_chat"
            | "locating_relevant_tables"
            | "no_specific_metadata_found"
            | "analyzing_request_to_generate_query"
            | "preparing_response"
            | "investigating_anomalies_and_root_causes"
            | "refining_query_level_of_detail"
            | "intent_drilldown"
            /* BI Widget Related */
            | "generatng_drill_down_strategy"
            | "executing_query"
            | "query_failed_attempting_to_fix"
            | "visualizing_results"
            /** Dashboard Related */
            | "identifying_data_sources"
            | "verifying_potential_joins_via_sql"
            | "verified_new_table_connections"
            | "scanning_semantic_similarities"
            | "no_new_relationships_found"
            | "found_relevant_models"
            | "profiling_data_distribution"
            | "refining_strategy"
            | "strategy_defined"
            | "designing_dashboard_layout"
            | "generating_sql"
            | "layout_logic"
            | "previewing_layout"
            | "generating_insights_and_validating_data"
            | "optimizing_layout"
            | "executing_queries"
            | "applying_visual_intelligence"
            | "finalizing_visuals"
            | "applying_strategic_layout";

        /**
         * Transient
         * Holds temporary chat operation internals
         */
        type Transient = {
            asking?: boolean;
            html?: VPTypeApp.HTMLMarkup;
            shadow?: VPTypeApp.HTMLMarkup;
            hidden?: boolean;
            error?: Error | null;
            /** the connection dropped mid-answer: waiting for the answer the server saves to the chat */
            recovering?: boolean;
        };

        type ChunkAction = {
            /** Fallback is "follow" for "buttons" & "cards" */
            type?: "follow" | "set" | "run" | "upsert" | "delete" | "navigate" | "create_query" | "create_dashboard" | "pivot";
            /** Prompt alternative content, if type is "follow" */
            prompt?: VPTypeApp.HTMLMarkup;
            /** Prompt id reference, if type is "follow" */
            referenece?: string;
            /** Value passed to the root thread "target" & "field", if type is not "follow" */
            value?: any;
            /** Target operation or section */
            target?: "kpi" | "bi" | "product" | "explorer" | "workflow" | "job"; //Or any
        };

        type ChunkHTML = {
            id: string;
            type: "html";
            data: VPTypeApp.HTMLMarkup;
            title?: string;
            symbol?: string;
            color?: string;
        };

        type ChunkMarkdown = {
            id: string;
            type: "markdown";
            data: VPTypeApp.MarkdownDocument;
            title?: string;
            symbol?: string;
            color?: string;
        };

        type ChunkKPIs = {
            id: string;
            type: "kpis";
            data: Array<
                VPTypeData.KPIView & {
                    name: string;
                    note?: string;
                    /** recent movement, as on the dashboard KPI widget */
                    compare?: {
                        current: number;
                        previous: number;
                        days?: number;
                        betterWhen?: string;
                        asOf?: string;
                        format?: string;
                    };
                }
            >;
            title?: string;
            symbol?: string;
            color?: string;
        };

        type ChunkList = {
            id: string;
            type: "list";
            data: Array<{
                html: VPTypeApp.HTMLMarkup;
                action?: VPTypeAIChats.ChunkAction;
                chunks?: Array<VPTypeAIChats.ChunkCompound>;
                size?: "small" | "large";
            }>;
            title?: string;
            symbol?: string;
            color?: string;
            style?: "disc" | "decimal";
            gap?: "small" | "large";
        };

        type ChunkButtons = {
            id: string;
            type: "buttons";
            data: Array<{
                html: VPTypeApp.HTMLMarkup;
                action?: VPTypeAIChats.ChunkAction;
                size?: "small" | "large" | "full";
                symbol?: string;
                color?: Exclude<VPTypeEnums.ColorNamed, "ash" | "tertiary">;
                truncate?: number;
            }>;
            justify?: "right" | "center" | "apart";
            title?: string;
            symbol?: string;
            color?: string;
        };

        type ChunkCards = {
            id: string;
            type: "cards";
            data: Array<{
                html: VPTypeApp.HTMLMarkup;
                symbol?: string;
                color?: string;
                style?: "light";
                action?: VPTypeAIChats.ChunkAction;
            }>;
            title?: string;
            symbol?: string;
            color?: string;
            chunks?: Array<VPTypeAIChats.ChunkCompound>;
        };

        type ChunkTable = {
            id: string;
            type: "table";
            data: VPTypeData.TableView;
            title?: string;
            symbol?: string;
            color?: string;
            chunks?: Array<VPTypeAIChats.ChunkCompound>;
        };

        type ChunkDisks = {
            id: string;
            type: "disks";
            data: Array<VPTypeData.DiskView>;
            title?: string;
            symbol?: string;
            color?: string;
            chunks?: Array<VPTypeAIChats.ChunkCompound>;
        };

        type ChunkChart = {
            id: string;
            type: "chart";
            data: {
                option: EChartsInitOpts;
                action?: VPTypeAIChats.ChunkAction;
                view?: VPTypeData.ChartView;
            };
            title?: string;
            symbol?: string;
            color?: string;
            chunks?: Array<VPTypeAIChats.ChunkCompound>;
        };

        type ChunkLineage = {
            id: string;
            type: "lineage";
            data: VPTypeRepositories.RepositoryCompound;
            title?: string;
            symbol?: string;
            color?: string;
            chunks?: Array<VPTypeAIChats.ChunkCompound>;
        };

        type ChunkMap = {
            id: string;
            type: "map";
            data: VPTypeData.MapView;
            title?: string;
            symbol?: string;
            color?: string;
            chunks?: Array<VPTypeAIChats.ChunkCompound>;
        };

        type ChunkSQL = {
            id: string;
            type: "sql";
            data: string;
            title?: string;
            symbol?: string;
            color?: string;
            chunks?: Array<VPTypeAIChats.ChunkCompound>;
        };

        /** Explorer SQL assistant answer card */
        type ChunkSqlInsight = {
            id: string;
            type: "sql_insight";
            headline?: string;
            summary?: string;
            steps?: Array<string>;
            tables?: Array<{ name: string; why?: string }>;
            assumptions?: Array<string>;
            fixes?: Array<string>;
            checks?: Array<{ label: string; status: "ok" | "warn" | "info"; detail?: string }>;
            /** what stands out in the result, after the query ran */
            highlights?: Array<string>;
            caveat?: string;
            /** business definitions used: KPIs, glossary terms, ontology entities and relationships, rules */
            context?: Array<{ kind: "kpi" | "term" | "entity" | "relationship" | "rule"; name: string; detail?: string }>;
        };

        type ChunkIntroduction = {
            id: string;
            type: "introduction";
            title: string;
            sub?: string;
            symbol?: string;
            color?: string;
        };

        type ChunkRecords = {
            id: string;
            type: "records";
            data: Array<VPTypeEntities.Source>;
            title?: string;
            symbol?: string;
            color?: string;
            extended?: boolean;
            chunks?: Array<VPTypeAIChats.ChunkCompound>;
        };

        /** Source, filters, definition and row count behind a number; a missing or empty field reads "Not available" */
        type Provenance = {
            product?: string;
            tables?: Array<string>;
            filters?: Array<string>;
            /** the filters could be read from the SQL (an empty list then means "no filter") */
            filtersKnown?: boolean;
            metrics?: Array<{
                name: string;
                kind: "business" | "semantic" | "composed";
                formula?: string;
                meaning?: string;
                /** "Certified" / "Not certified" as stored; absent when no KPI record backs the metric */
                certification?: string;
            }>;
            rowCount?: number;
            rowCountLabel?: string;
            sql?: string;
            /** board filters picked on screen that `sql` does not contain */
            sqlOmits?: Array<string>;
            /** result columns holding the measure: only their cells are traceable */
            measureColumns?: Array<string>;
            /** every cell of the measure columns, column by column, to match figures in the summary text */
            measureCells?: Array<{ column: string; format: string; values: Array<number | null> }>;
            /** set by the answer card: it has no Lineage / SQL tab to show, so the popover leaves that link out */
            lineageAvailable?: boolean;
            sqlAvailable?: boolean;
        };

        /** How an answer was reached: product, data products read, matched concepts, PulseBI-style stages */
        type AnswerContext = {
            question?: string;
            productId?: number;
            productName?: string;
            ontologyProductId?: number;
            assets: Array<{ id: number; name: string; tableKey?: string; table?: string; entity?: string; used: boolean }>;
            concepts: Array<string>;
            stages: Array<{ title: string; stage: Record<string, any> }>;
            /** Present only when "Certified sources only" was on for this answer */
            certified?: {
                on: boolean;
                line: string;
                refused: boolean;
                reason?: string;
                products: Array<string>;
                glossaryTerms: Array<string>;
                metrics: Array<string>;
                notUsed: Array<string>;
            };
            /** Where the answer's numbers came from (built on the server, no model call); the number popover reads it */
            provenance?: VPTypeAIChats.Provenance;
            /** What the answer measures and assumes, and how much of the entity it covers */
            basis?: {
                metric?: string;
                measure?: string;
                entity?: string;
                assumptions?: Array<string>;
                /** what an entity needs to appear ("airports with departing flights that have bookings") */
                appearsWhen?: string;
                shown?: number;
                total?: number;
                truncated?: boolean;
                /** key figures of the main measure over the full answer (computed in the warehouse) */
                figures?: {
                    measure: string;
                    format: "number" | "currency" | "percent" | "percent100";
                    rows: number;
                    total?: number;
                    average?: number;
                    min?: number;
                    max?: number;
                    minLabel?: string;
                    maxLabel?: string;
                    top5Share?: number;
                    /** a "top N" answer: the tile says "Top N" instead of the row count */
                    topN?: number;
                    /** the server's own name for the rows tile */
                    rowsLabel?: string;
                    /** the rows tile adds nothing (one row per day of a short range, etc.): leave it out */
                    hideRows?: boolean;
                    /** what the measure counts ("cancelled + diverted flights") */
                    definition?: string;
                };
            };
        };

        type ChunkContext = {
            id: string;
            type: "context";
            data: VPTypeAIChats.AnswerContext;
            title?: string;
            symbol?: string;
            color?: string;
        };

        /** Deep research evidence: supporting tables and SQL, folded */
        type ChunkEvidence = {
            id: string;
            type: "evidence";
            data: Array<VPTypeAIChats.ChunkCompound>;
            title?: string;
        };

        type ChunkQuality = {
            id: string;
            type: "quality";
            data: VPTypeRepositories.QualityInsights;
            title?: string;
            symbol?: string;
            color?: string;
            chunks?: Array<VPTypeAIChats.ChunkCompound>;
        };

        type ChunkTabs = {
            id: string;
            type: "tabs";
            data: Array<
                | VPTypeAIChats.ChunkChart
                | VPTypeAIChats.ChunkTable
                | VPTypeAIChats.ChunkSQL
                | VPTypeAIChats.ChunkMap
                | VPTypeAIChats.ChunkLineage
                | VPTypeAIChats.ChunkKPIs
                | VPTypeAIChats.ChunkQuality
                | VPTypeAIChats.ChunkContext
                | { type: undefined }
            >;
            names?: Array<string>;
            title?: string;
            symbol?: string;
            color?: string;
            /** the visual as a PulseBI widget (its SQL and chart settings) */
            widget?: VPTypeAIChats.AnswerWidget;
        };

        /** An answer's visual, ready to add to a dashboard as a live widget */
        type AnswerWidget = {
            title?: string;
            description?: string;
            sql: string;
            chartType: string;
            x?: string;
            y?: Array<string>;
            series?: string;
            size?: string;
            columns?: Array<string>;
            measures?: Array<string>;
            dimensions?: Array<string>;
            /** KPI: the last-30-days comparison computed with the answer, kept by the pinned widget */
            compare?: { current: number; previous: number; days?: number; betterWhen?: string; asOf?: string };
        };

        type ChunkCompound =
            | VPTypeAIChats.ChunkHTML
            | VPTypeAIChats.ChunkMarkdown
            | VPTypeAIChats.ChunkKPIs
            | VPTypeAIChats.ChunkList
            | VPTypeAIChats.ChunkButtons
            | VPTypeAIChats.ChunkCards
            | VPTypeAIChats.ChunkTable
            | VPTypeAIChats.ChunkDisks
            | VPTypeAIChats.ChunkChart
            | VPTypeAIChats.ChunkLineage
            | VPTypeAIChats.ChunkMap
            | VPTypeAIChats.ChunkSQL
            | VPTypeAIChats.ChunkSqlInsight
            | VPTypeAIChats.ChunkTabs
            | VPTypeAIChats.ChunkRecords
            | VPTypeAIChats.ChunkQuality
            | VPTypeAIChats.ChunkContext
            | VPTypeAIChats.ChunkEvidence
            | VPTypeAIChats.ChunkIntroduction
            | VPTypeAIChats.ChunkResearchPlan
            | VPTypeAIChats.ChunkInvestigation;

        type ResearchSource = { kind: "product" | "files" | "web"; productId?: number | null; name: string };
        type ResearchStep = {
            title: string;
            purpose: string;
            question: string;
            source: VPTypeAIChats.ResearchSource;
            query?: string | null;
            status: "waiting" | "running" | "done" | "failed" | "skipped";
            note?: string | null;
        };
        type ResearchPlan = {
            id: string;
            question: string;
            title: string;
            phase: "planned" | "approved" | "running" | "done";
            max: number;
            steps: Array<VPTypeAIChats.ResearchStep>;
            savedUrl?: string | null;
        };
        /** Deep research: the plan to review and run (mode "plan"), or the save-to-WorkIQ control under the report (mode "saved") */
        type ChunkResearchPlan = {
            id: string;
            type: "research_plan";
            mode: "plan" | "saved";
            data: VPTypeAIChats.ResearchPlan;
        };

        /** An answer traced through the product's ontology: KPI path, explanation, graph, SQL per step */
        type ChunkInvestigation = {
            id: string;
            type: "investigation";
            title?: string;
            productId: string;
            productName?: string | null;
            data: VPTypeProducts.InvestigationResult;
        };

        type ResponseAction = (chunkAction: VPTypeAIChats.ChunkAction) => void;

        type Response = {
            id?: string;
            type: "response" | "error";
            chunks: Array<VPTypeAIChats.ChunkCompound>;
            referenece?: string; //ID of prompt
            created?: VPTypeApp.DateTime;
            /** where PulseIQ's supervisor sent the question (Auto mode) */
            route?: {
                targets: Array<"product" | "enterprise" | "web" | "connectors" | "decisions" | "general">;
                /** a combined answer's one headline */
                headline?: string;
                product?: { id: string; name: string };
                reason?: string;
                /** sources the fan-out didn't ask: why, and the follow-up that asks just that one */
                skipped?: Array<{ target: string; reason: string; prompt: string }>;
                /** sources asked that found nothing */
                empty?: Array<string>;
                /** what the catalog / documents search looked for, and the question sent to the web (saved answers) */
                searchedFor?: string;
                webQuestion?: string;
                /** the hub's reasoning steps of this answer, kept with the saved route */
                steps?: Array<string>;
            };
            /** the saved thread the answer belongs to */
            thread?: string;
        };

        type Prompt = {
            id?: string;
            type: "prompt";
            html: VPTypeApp.HTMLMarkup;
            shadow?: VPTypeApp.HTMLMarkup;
            hidden?: boolean;
            owner?: VPTypeUsers.UserLight;
            created?: VPTypeApp.DateTime;
        };

        type Step = {
            id?: string;
            title: string;
            html?: VPTypeApp.HTMLMarkup;
            flag?: VPTypeAIChats.StepFlag;
            status?: "working" | "success" | "info";
            style?: "disc" | "decimal";
            items?: Array<VPTypeAIChats.Step>;
            created?: VPTypeApp.DateTime;
            /** the ontology path planned for the answer (entities, relationships, neighbours for context) */
            graph?: VPTypeAIChats.OntologyPath;
        };

        type OntologyPath = {
            reading?: string;
            ranking?: string;
            nodes: Array<{ id: string; name: string; table?: string; step?: number | null; filters?: Array<string>; symbol?: string; color?: string }>;
            edges: Array<{ from: string; to: string; label?: string; keys?: string; onPath?: boolean }>;
        };

        type Thought = {
            type: "thought";
            referenece?: string; //ID of prompt
            steps?: Array<VPTypeAIChats.Step>;
        };

        type Conversations = Array<VPTypeAIChats.Prompt | VPTypeAIChats.Response | VPTypeAIChats.Thought>;

        type ThreadLight = VPTypeEntities.Basic & {
            created?: VPTypeApp.DateTime;
            /** last question asked */
            updated?: VPTypeApp.DateTime;
            owner?: VPTypeUsers.UserLight;
            counts?: {
                conversations: number;
            };
        };

        type ThreadFull = VPTypeAIChats.ThreadLight & {
            sources?: Array<
                VPTypeApp.ExtendExcept<VPTypeEntities.Source, "from", "user" | "role" | "thread" | "platform">
            >;
            conversations?: VPTypeAIChats.Conversations;
        };

        type PayloadBuilder = (current: {
            hub: VPTypeApp.HubInstance;
            transient: VPTypeAIChats.Transient;
            chunkAction?: VPTypeAIChats.ChunkAction;
            session?: string;
        }) => Array<any>;

        type ChatAnnex = {
            source?: VPTypeApp.ExtendWithin<VPTypeEntities.Source, "from", "repository" | "product" | "biwidget">;
            mode?: "enterprise" | "websearch";
            /** no mode or source picked = PulseIQ's supervisor chooses per question (the PulseIQ page) */
            auto?: boolean;
            /** connected apps picked for this chat (the question goes to them) */
            connectors?: Array<number>;
            /** Deep research: a planned, multi-step analysis with a cited report (product chats) */
            research?: boolean;
            /** "Certified sources only" for the next question (when the company lets people choose) */
            certified?: boolean;
            /** Omit - only for UI */
            omit?: Array<
                | VPTypeAIChats.ChatAnnex["mode"]
                | VPTypeApp.ExtendWithin<VPTypeEntities.Source, "from", "repository" | "product" | "biwidget">["from"]
            >;
        };
    }
}
export {};
