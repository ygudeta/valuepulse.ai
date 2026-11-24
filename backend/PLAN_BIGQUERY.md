# BigQuery Platform Integration Plan

## Overview
Add Google BigQuery as a fully-supported platform in ValuePulse, following the same patterns as Databricks (the most feature-rich implementation). This includes metadata extraction, lineage, SQL execution, connection testing, and wiring through all platform routing points.

**Platform Key:** `"bigquery"`

---

## Phase 1: New Connector Classes (ValuePulse.Backend.Connectors)

### 1.1 BigQueryMetadataExtractor
**File:** `ValuePulse.Backend.Connectors/Providers/BigQueryMetadataExtractor.cs`

A standalone class (not DI-registered), instantiated directly with credentials, following `DatabricksSqlMetadataExtractor` pattern.

**Constructor:** Takes `projectId`, `serviceAccountJson` (or uses Application Default Credentials), creates a `BigQueryClient` from `Google.Cloud.BigQuery.V2`.

**Methods:**
| Method | BigQuery API / Approach |
|--------|------------------------|
| `GetDatasetsAsync()` | `client.ListDatasets(projectId)` |
| `GetTablesAsync(datasetId)` | `client.ListTables(projectId, datasetId)` |
| `GetColumnsAsync(datasetId, tableId)` | `client.GetTable(projectId, datasetId, tableId)` then read `Schema.Fields` |
| `GetConstraintsAsync(datasetId, tableId)` | Query `INFORMATION_SCHEMA.TABLE_CONSTRAINTS` + `KEY_COLUMN_USAGE` + `REFERENTIAL_CONSTRAINTS` |
| `GetTableDetailsAsync(datasetId, tableId)` | `client.GetTable()` for row count metadata; fallback to `INFORMATION_SCHEMA.TABLES` |

**DTOs to create:**
- `BigQueryDataset` (Name, Location, Tables list)
- `BigQueryTable` (Name, Dataset, Project, TableType, RowCount, SizeInBytes, LastModified, Columns, Constraints)
- `BigQueryColumn` (Name, Type, Mode/Nullable, Description) — implement `IColumnMetadata`
- `BigQueryConstraint` / `BigQueryForeignKeyDetails` — mirror `DatabricksConstraint` pattern

**NuGet:** `Google.Cloud.BigQuery.V2` (add to `ValuePulse.Backend.Connectors.csproj`)

### 1.2 BigQueryLineageExtractor
**File:** `ValuePulse.Backend.Connectors/Lineage/BigQueryLineageExtractor.cs`

A standalone class, `IDisposable`, following `DatabricksLineageClient` pattern.

**Constructor:** Takes `projectId`, `credentialsPath/Json`, creates a Google Cloud Data Catalog or BigQuery client.

**Methods:**
| Method | BigQuery API / Approach |
|--------|------------------------|
| `GetTableLineageAsync(projectId, datasetId, tableId)` | Query `INFORMATION_SCHEMA.JOINS_BY_PATH` or `INFORMATION_SCHEMA.OBJECT_DEPENDENCIES` (BigQuery dataset-level lineage). Returns `TableLineageResponse` (reuses existing model). |

**Approach:** BigQuery doesn't have a REST lineage API like Databricks. Instead:
- Use `INFORMATION_SCHEMA.JOINS_BY_PATH` for table-level lineage (shows join relationships between tables queried together).
- Use `INFORMATION_SCHEMA.OBJECT_DEPENDENCIES` for view-to-table dependencies.
- Map results into the existing `TableLineageResponse` / `LineageTableReference` / `TableInfo` models.
- Notebooks/Jobs/Pipelines/Dashboards will be empty (BigQuery-specific; could add scheduled queries later).

### 1.3 BigQuerySqlExecutor
**File:** `ValuePulse.Backend.Connectors/SQLRunner/BigQuerySqlExecutor.cs`

A standalone class, following `DatabricksSqlExecutor` pattern.

**Constructor:** Takes `projectId`, `serviceAccountJson`, creates a `BigQueryClient`.

**Methods:**
| Method | Approach |
|--------|----------|
| `ExecuteQueryAsync(QueryRequestModel request)` | `client.ExecuteQuery(sql, parameters, options)` — synchronous execution (BigQuery client handles polling internally). Returns `QueryModel`. |

**Key difference from Databricks:** BigQuery .NET client returns results directly (no manual polling of statement IDs). Map `BigQueryResult` rows/columns into `OutputModel` / `ColumnInfo` / `RowDataModel`.

---

## Phase 2: BigQueryRepository (ValuePulse.Backend.Repository)

### 2.1 BigQueryRepository
**File:** `ValuePulse.Backend.Repository/Repository/BigQueryRepository.cs`

Implements `IConnectionRepository`. Mirrors `DatabricksRepository` structure exactly.

**Constructor:** Inject `AppDbContext`, `IServiceProvider`, `ArangoGraphService`, `ILogger`, `SqlGlotClient`, `IOpenSearchService`.

**Methods:**

| Method | Description |
|--------|-------------|
| `SaveMetadataAsync(connectionId, authConnection, ct)` | Full metadata extraction: Projects → Datasets → Tables → Columns → Constraints → Lineage → Stats → Enqueue pipeline jobs. Uses `BigQueryMetadataExtractor` and `BigQueryLineageExtractor`. |
| `TestConnection(ConnectionPost, ct)` | Instantiates `BigQueryMetadataExtractor`, calls `GetDatasetsAsync()`. Returns true/false. |
| `ExecuteQuery(ConnectionDB, QueryRequestModel, ct)` | Transpiles SQL via SqlGlot, adds pagination, executes via `BigQuerySqlExecutor`. Logs query. |
| `ExecuteQueryWithoutPaging(...)` | Same as above without pagination. |
| `ExecuteProfilingQuery(...)` | Same as ExecuteQuery but without safety check (for profiling jobs). |
| `LogQueryAsync(...)` | Private — same pattern as DatabricksRepository. |
| `EnrichLineageWithColumnsAsync(...)` | Private — enriches lineage refs with column metadata. |

**SaveMetadataAsync hierarchy (following Databricks pattern):**
```
Project → DatabaseVertex ("Database")
  └─ Dataset → SchemaVertex ("Schema")
       └─ Table → TableVertex ("Table")
            ├─ Column → ColumnVertex ("Column")
            ├─ Lineage → TableLineageVertex ("TableLineage")
            ├─ Stats → TableStatsVertex ("TableStats")
            └─ Pipeline Job (enqueued via ITableJobScheduler)
```

**Key implementation details:**
- Extract `projectId` from `authConnection.Resource.Project`
- Extract `datasetId` from `authConnection.Resource.Dataset` (optional, if not specified extract all datasets)
- Extract `serviceAccountJson` from `authConnection.Auth.Credentials.Password` (the JSON key content)
- Canonical keys: `bigquery|{connectionId}|{project}|{dataset}|{table}|{column}`
- Use `Parallel.ForEachAsync` with `MaxDegreeOfParallelism = 10` for table processing (same as Databricks)
- Use scoped `IServiceProvider` for DbContext-dependent services inside parallel loop
- Determine schema changes via `SchemaHashUtil.ComputeHash` (existing helper)
- Call `scopedScheduler.EnqueueTablePipeline()` for AI/profiling/vector enrichment

---

## Phase 3: Platform Registration & Auth

### 3.1 Add BigQuery to PlatformProvider
**File:** `ValuePulse.Backend.Models/API/Enum/PlatformDictionary.cs`

Add new `Platform` entry to `GetPlatforms()`:
```csharp
new Platform
{
    Key = "bigquery",
    Label = "Google BigQuery",
    Type = "database",
    Image = "/proto/images/platforms/bigquery.png",
    Auth = new List<string> { "serviceaccount" },
    Resource = new List<ResourceParameter>
    {
        new ResourceParameter { Key = "project", Label = "Project ID", Required = true },
        new ResourceParameter { Key = "dataset", Label = "Dataset", Required = false },
        new ResourceParameter { Key = "location", Label = "Location", Required = false, Fallback = "US" },
    }
}
```

### 3.2 Add Service Account Auth Method
**File:** `ValuePulse.Backend.Models/API/Enum/AuthMethodDictionary.cs`

Add to `CreateAuthMethods()`:
```csharp
new AuthMethod
{
    Method = "serviceaccount",
    Label = "Service Account",
    Credentials = new List<AuthCredential>
    {
        new AuthCredential { Key = "username", Label = "Service Account Email", Required = true },
        new AuthCredential { Key = "password", Label = "JSON Key (paste content)", Required = true }
    }
}
```

---

## Phase 4: Dialect & SQL Glot Wiring

### 4.1 SqlDialectMapper
**File:** `ValuePulse.Backend.Connectors/SqLGlot/SqlDialectMapper.cs`

Add `"bigquery"` case to three methods:

**`MapPlatformToSqlDialect`:** Add `case "bigquery" => SqlDialect.BigQuery`
**`MapPlatformToSqlDialectString`:** Add `case "bigquery" => ToSqlGlotString(SqlDialect.BigQuery)`
**`GetLlmDialectPromptName`:** Add:
```csharp
"bigquery" =>
    "Google BigQuery (Use standard SQL. Use backticks ` for identifiers. Use STRUCT, ARRAY, UNNEST for nested types. LIMIT without OFFSET for pagination.)",
```

### 4.2 QueryHelper Pagination
**File:** `ValuePulse.Backend.Repository/Helper/QueryHelper.cs`

Add to `AddPagination` switch:
```csharp
SqlDialect.BigQuery => $"{cleanedQuery} LIMIT {limit} OFFSET {offset}",
```

---

## Phase 5: DI Registration & All Routing Points

### 5.1 DI Registration
**File:** `ValuePulse.Backend/Program.cs` (line ~367)

Add:
```csharp
builder.Services.AddScoped<BigQueryRepository>();
```

### 5.2 Complete List of Routing Points to Update

Every file that has a platform switch needs a `"bigquery"` case. Here is the exhaustive list:

| # | File | Method/Location | Action |
|---|------|-----------------|--------|
| 1 | `Utility/ConnectionTester.cs` | `TestConnection()` + `UpdateConnectionStatus()` | Add `_bigQueryRepository` field, constructor param, two `else if` blocks |
| 2 | `Utility/MetadataJobRunnerService.cs` | `RunJobAsync()` switch | Add `case "bigquery":` |
| 3 | `Controllers/QueryController.cs` | `ExecuteQuery()` switch | Add `case "bigquery":` |
| 4 | `Service/ProfilingJob.cs` | `ExecuteAndProcessProfilingTaskAsync()` switch (~line 115) | Add `"bigquery" =>` |
| 5 | `Service/ProfilingTaskExecutorService.cs` | Platform switch (~line 112) | Add `"bigquery" =>` |
| 6 | `Service/Jobs/QualityJobService.cs` | Platform switch (~line 225) | Add `"bigquery" =>` |
| 7 | `Service/KpiQueryTesterJob.cs` | `RunQueryForKpiAsync()` switch (~line 160) | Add constructor param + `"bigquery" =>` |
| 8 | `Service/OntologyGraphExplorerService.cs` | `GetDialect()` (~line 761) | Add `"bigquery" => "bigquery"` |
| 9 | `Service/RepositoryService.cs` | Constructor + all query switches | Add `_bigQueryRepository` field, constructor param, all platform switches |
| 10 | `Agents/Tools/SqlExecutionTool.cs` | `ExecuteSqlAsync()` (~line 159) | Add `"bigquery" =>` |
| 11 | `Agents/Agents/Sql/SqlGenerationAgent.cs` | `ExecuteSqlAsync()` (~line 375) | Add `"bigquery" =>` |
| 12 | `Agents/Tools/DataQualityCheckTool.cs` | Platform switch (~line 109) | Add `"bigquery" =>` |
| 13 | `Agents/Agents/Profile/ProfilingAgent.cs` | Platform switch (~line 311) | Add `"bigquery" =>` |
| 14 | `Agents/Tools/ExplorationTool.cs` | Platform switch (~line 294) | Add `"bigquery" =>` |
| 15 | `Agents/Tools/Helpers/FilterHydrationService.cs` | Platform switch (~line 305) | Add `"bigquery" =>` |
| 16 | `Agents/Tools/ParallelSqlExecutionTool.cs` | Platform switch (~line 135) | Add `"bigquery" =>` |
| 17 | `Agents/Tools/ProfilingTool.cs` | Platform switch (~line 427) | Add `"bigquery" =>` |

**For each routing point, the pattern is:**
1. Add `BigQueryRepository` as a constructor parameter / field
2. Add `"bigquery" => _bigQueryRepository.ExecuteQuery(...)` to the switch expression

---

## Phase 6: NuGet & Dependencies

### 6.1 Add to `ValuePulse.Backend.Connectors.csproj`:
```xml
<PackageReference Include="Google.Cloud.BigQuery.V2" Version="3.*" />
```

This pulls in `Google.Apis` and `Google.Apis.Auth` transitively. The BigQuery client library handles authentication, query execution, result pagination, and retries.

### 6.2 No changes needed to:
- `ValuePulse.Backend.Models` (ResourceDetailPost already has `Project`, `Dataset`, `Location` properties)
- `ValuePulse.Backend.Repository` (graph models are shared)
- Database schema (ConnectionDB is flexible with JSONB columns)

---

## Implementation Order

Recommended sequence for incremental development and testing:

1. **Phase 3** — Register platform + auth method (immediate UI visibility)
2. **Phase 4** — Wire dialect mappings (small, no-impact changes)
3. **Phase 6** — Add NuGet package
4. **Phase 1.3** — `BigQuerySqlExecutor` (needed for query execution)
5. **Phase 1.1** — `BigQueryMetadataExtractor` (needed for metadata + test connection)
6. **Phase 2** — `BigQueryRepository` (test connection + metadata extraction + query execution)
7. **Phase 5.1** — DI registration
8. **Phase 5.2** — Update all 17 routing points (can be done in batch)
9. **Phase 1.2** — `BigQueryLineageExtractor` (can be deferred; lineage is non-blocking)

---

## Testing Checklist

- [ ] `GET /enums/platforms` returns BigQuery entry
- [ ] `POST /connections/test` with BigQuery config returns success
- [ ] `POST /connections` creates a BigQuery connection and triggers metadata extraction
- [ ] Metadata extraction saves Project → Dataset → Table → Column hierarchy in ArangoDB
- [ ] Lineage extraction populates TableLineage vertices
- [ ] `POST /repository/{id}/query` executes SQL against BigQuery
- [ ] Profiling pipeline works (enqueued and executes)
- [ ] AI agent SQL generation targets BigQuery dialect correctly
- [ ] SqlGlot transpilation works for BigQuery source/target dialect
