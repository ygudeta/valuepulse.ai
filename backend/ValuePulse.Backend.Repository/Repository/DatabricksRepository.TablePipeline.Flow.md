# DatabricksRepository + TablePipelineService: High-Level System Flow

## What this flow does
This flow explains how metadata from Databricks moves from extraction to enrichment.  
`DatabricksRepository` performs metadata discovery and saves core graph objects, then schedules deeper enrichment jobs handled by `TablePipelineService`.

**Visual architecture (HTML):** [ValuePulse.Backend/wwwroot/Page/repository-metadata-architecture.html](../../ValuePulse.Backend/wwwroot/Page/repository-metadata-architecture.html) — connection triggers, platform routing, Databricks vs Snowflake lineage, and generic JDBC-style repos.

---

## Main components (simple view)
- **Databricks source systems:** catalogs, schemas, tables, columns, constraints, and lineage APIs.
- **`DatabricksRepository`:** extracts metadata, upserts graph entities, and enqueues enrichment jobs.
- **`ArangoGraphService`:** stores catalogs/schemas/tables/columns/stats/lineage as graph vertices and edges.
- **`HangfireTableJobScheduler` (`ITableJobScheduler`):** creates seven child `JobExecution` rows and chains Hangfire `Enqueue` / `ContinueJobWith` per table.
- **`TablePipelineService`:** implements each Hangfire step (classification, DQ, KPI, profiling setup, summary, semantic view, vectors).
- **AI/quality/indexing tools used by pipeline:**
  - `OpenAiConnector`,
  - `ColumnClassifierAgent`,
  - `KpiGeneratorAgent`,
  - `ProfilingQueryGeneratorAgent`,
  - `SemanticJobService`,
  - `IDqRuleSuggestionOrchestrator`,
  - `IconSelectionTool`,
  - `AzureOpenAIEmbeddingService`,
  - `QdrantVectorService`.

---

## End-to-end flow: from ingestion to searchable intelligence
1. **Connection starts metadata extraction**  
   `DatabricksRepository.SaveMetadataAsync` authenticates and initializes Databricks metadata + lineage clients.

2. **Catalog and schema structure is discovered**  
   Catalogs and schemas are fetched and saved into graph nodes/edges.

3. **Tables are processed in parallel**  
   Each table is handled in parallel with isolated DI scope to avoid shared-context concurrency issues.

4. **Core table metadata is persisted**  
   For new/changed tables, the repository stores:
   - table vertex details,
   - column vertices (+ PK/FK flags when available),
   - stats vertex,
   - lineage vertex (when lineage is available).

5. **Change detection controls work volume**  
   A schema hash and row-count checks determine whether full enrichment is needed or only a lightweight "last seen" update.

6. **Enrichment jobs are queued**  
   `HangfireTableJobScheduler.EnqueueTablePipeline(parentJobId, tableId, tableKey, connectionId)` runs when the parent metadata job id is known. It persists **seven** child `JobExecution` records, then schedules Hangfire work in a **specific dependency order** (not all in parallel).

7. **`TablePipelineService` — dependency order (see `HangfireTableJobScheduler.cs`)**  
   - **Parallel at enqueue:** `RunClassificationAsync` (root `Enqueue`) **and** `RunProfilingSetupAsync` (separate `Enqueue` — does not wait for classification).  
   - **After classification:** `RunQualityRuleGenerationAsync` and `RunKpiGenerationAsync` are both `ContinueJobWith(classificationJobId)` (siblings after class completes).  
   - **After KPI:** `RunTableSummaryGenerationAsync` → `RunSemanticViewBuildAsync` → `RunVectorizationAsync` (each `ContinueJobWith` the previous).  

   **Per job (see `TablePipelineService.cs`):**

   | Step | What it does |
   |------|----------------|
   | `RunClassificationAsync` | Semantic multi-column prompt + `ColumnClassifierAgent`; updates `ColumnVertex` fields. |
   | `RunQualityRuleGenerationAsync` | `IDqRuleSuggestionOrchestrator.SuggestAndSaveInitialRulesAsync` if `!TableHasRulesAsync`. |
   | `RunKpiGenerationAsync` | `KpiGeneratorAgent`, KPI icons, `TableKpi` vertices + `HasKpi` edges. |
   | `RunProfilingSetupAsync` | Profiling SQL via `ProfilingQueryGeneratorAgent`; `ProfilingTaskVertex` with status Pending. |
   | `RunTableSummaryGenerationAsync` | Structured table description; `TableVertex` summary / friendly name; table icon/color. |
   | `RunSemanticViewBuildAsync` | `SemanticJobService.BuildSemanticViewForTableAsync`. |
   | `RunVectorizationAsync` | Embeddings + sparse vectors; upsert table/column/KPI docs to Qdrant `metadata_collection`. |

   **Note:** the scheduler currently hardcodes SQL dialect `"databricks"` for KPI/profiling and `tenantId = 1` for vectorization — verify for your deployment.

8. **Graph + vector layers become ready for product features**  
   The enriched outputs support search, chat, KPIs, profiling follow-up, and governance.

---

## Flowchart (ingestion + Hangfire wiring)
```mermaid
flowchart TB
    C[Connection Trigger] --> D[DatabricksRepository.SaveMetadataAsync]
    D --> X[Databricks metadata extractors]
    X --> G[ArangoGraphService upsert core graph]
    G --> CH{Table new or changed?}
    CH -- No --> LS[Update LastSeen + keep links]
    CH -- Yes --> L[Constraints detail lineage stats]
    L --> J[EnqueueTablePipeline]

    subgraph hf[Hangfire chains]
      CL[RunClassificationAsync]
      PR[RunProfilingSetupAsync]
      CL --> DQ[RunQualityRuleGenerationAsync]
      CL --> KPI[RunKpiGenerationAsync]
      KPI --> SUM[RunTableSummaryGenerationAsync]
      SUM --> SEM[RunSemanticViewBuildAsync]
      SEM --> VEC[RunVectorizationAsync]
    end

    J --> CL
    J --> PR
```

Profiling runs **in parallel** with the classification branch; summary/semantic/vectors run **after KPI**.

---

## Why this design matters
- **Scalable ingestion:** fast metadata extraction stays separate from heavier AI/enrichment work.
- **Parallel and safe:** table-level processing is parallelized with scoped services for stability.
- **Incremental updates:** schema-hash checks avoid recomputing everything every run.
- **Feature-ready outputs:** final artifacts power search, assistant responses, KPI discovery, and governance workflows.

