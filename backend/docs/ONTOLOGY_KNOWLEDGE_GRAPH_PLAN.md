# Ontology / Knowledge Graph Evolution Plan

> Build document — phased implementation plan for ValuePulse.Backend.
> Target system: `.NET 9 / C#`, `ArangoDB`, `OpenAI`, `Hangfire`, `ASP.NET Core`, `SignalR`.
> Last updated: May 2026.

---

## 1. Executive Summary

ValuePulse currently generates a **descriptive business concept map**: `OntologyGenerationService` asks an LLM to turn per-table `SemanticViewVertex` records into a `BusinessOntology` (entities + verb relationships), then persists the whole thing as a **single JSON blob** in one `OntologyVertex` document inside the `Ontology` collection. The agent pipeline (`SqlAgent`, `AgentOrchestrator`, all 30+ tools) **never reads the ontology** — it operates entirely on semantic views. The ontology is a **frontend-only visualization artifact**.

The target state is a **first-class knowledge graph** where every class, property and relationship is a **real ArangoDB node/edge** that agents can traverse at query time. The ontology becomes a **semantic enrichment layer** that sits above semantic views — agents use the ontology to **understand which business concepts are involved** and **how they relate**, then use semantic views to **generate the SQL**. This adds multi-hop reasoning, concept-aware schema scoping, and formal validation without replacing any existing pipeline.

Key design decisions (confirmed):

- **Dedicated `OntologyAgent`** (not reusing `PlannerAgent`) — purpose-built multi-step generation with internal validation loops
- **Backward-compatible** — legacy `OntologyVertex` blob is dual-written alongside new nodes/edges; `GET /products/{id}/ontology` continues to work identically
- **Virtual-only materialization** for Phase 1-6 — no instance data copied to ArangoDB; hybrid (stub/virtual/full) expansion plan documented for Phase 7+
- **AQL-only reasoning** in initial phases; **dotNetRDF** added in Phase 5-6 for OWL/Turtle export, SPARQL, and SHACL
- **Single-source focus** for Phase 1-4 (most 360 products are one connection on one DB); cross-source federation deferred to Phase 7+

---

## 2. Architecture: The Four-Layer Model

```
┌─────────────────────────────────────────────────────────────────────┐
│  LAYER 4 (NEW): ONTOLOGY / KNOWLEDGE GRAPH                         │
│  Business concepts + relationships + hierarchy + inverses           │
│  Stored as: OntologyConcept nodes, OntologyProperty nodes,          │
│             SUB_CLASS_OF / INVERSE_OF / DOMAIN_OF / RANGE_OF edges  │
│  Purpose: UNDERSTAND "what" and "why" — agent concept resolution,   │
│           multi-hop traversal, schema scoping                       │
├─────────────────────────────────────────────────────────────────────┤
│  LAYER 3 (EXISTING): SEMANTIC VIEWS — UNCHANGED                    │
│  Measures, Dimensions, Relationships (with SQL JOINs), KPIs         │
│  Stored as: SemanticViewVertex documents in SemanticView collection │
│  Purpose: TRANSLATE concepts → SQL (source of truth for SQL gen)    │
├─────────────────────────────────────────────────────────────────────┤
│  LAYER 2 (EXISTING): ENRICHMENT — UNCHANGED                        │
│  Classification, Profiling, DQ Rules, KPIs, Vectors                │
│  Purpose: QUALIFY and validate data                                 │
├─────────────────────────────────────────────────────────────────────┤
│  LAYER 1 (EXISTING): PHYSICAL METADATA — UNCHANGED                 │
│  Tables, Columns, FKs, Lineage, Stats                               │
│  Stored as: Table/Column/Schema/Database vertices in ArangoDB       │
│  Purpose: KNOW what exists                                          │
└─────────────────────────────────────────────────────────────────────┘
```

**Key principle**: The ontology does NOT replace semantic views, SQL generation, or DQ rules. It sits **above** them and makes agents smarter about **which** tables to query and **why**. Semantic views remain the SQL generation source of truth.

### 2.1 How the layers work together during chat

```
User: "Which suppliers have the highest revenue in the APAC region?"

Step 1 — ONTOLOGY (Layer 4): Agent resolves concepts and finds the path
  "supplier" → OntologyConcept "Supplier"
  "APAC region" → OntologyConcept "Region"
  AQL traversal: Region ──CONTAINS──→ Country ──LOCATION_OF──→ Supplier
  AQL traversal: Supplier ──SUPPLIES──→ OrderLine
  Relevant tables (via MAPS_TO edges): REGION, NATION, SUPPLIER, LINEITEM

Step 2 — SEMANTIC VIEWS (Layer 3): Agent translates to SQL
  LINEITEM semantic view provides: measure "revenue" = SUM(l_extendedprice * (1-l_discount))
  LINEITEM semantic view provides: JOIN supplier ON l_suppkey = s_suppkey
  SUPPLIER semantic view provides: JOIN nation ON s_nationkey = n_nationkey
  NATION semantic view provides: JOIN region ON n_regionkey = r_regionkey

Step 3 — PHYSICAL METADATA (Layer 1): Agent validates SQL
  Column existence, data types, dialect quoting — all from ArangoDB metadata

Step 4 — SQL generated and executed (existing SqlExecutionTool — unchanged)
```

---

## 3. Data Model

### 3.1 New C# models

```mermaid
classDiagram
    class OntologyConceptVertex {
        +string Key
        +string Iri
        +string ProductId
        +string Label
        +string Description
        +string Type
        +string Color
        +string Symbol
        +List~string~ SubClassOfIris
        +List~string~ MappedTableIds
        +Provenance Provenance
    }
    class OntologyPropertyVertex {
        +string Key
        +string Iri
        +string ProductId
        +PropertyKind Kind
        +string Label
        +string Verb
        +string Description
        +string DomainIri
        +string RangeIri
        +string XsdRange
        +string InverseIri
        +string Cardinality
        +int MinCount
        +int MaxCount
    }
    class OntologyConstraintVertex {
        +string Key
        +string TargetClassIri
        +string PropertyIri
        +int MinCount
        +int MaxCount
        +string DatatypeIri
        +string Severity
    }

    OntologyConceptVertex --> OntologyConceptVertex : SUB_CLASS_OF
    OntologyPropertyVertex --> OntologyConceptVertex : DOMAIN_OF / RANGE_OF
    OntologyPropertyVertex --> OntologyPropertyVertex : INVERSE_OF
    OntologyConceptVertex --> Table : MAPS_TO
```

`PropertyKind` = `ObjectProperty | DatatypeProperty`. Both vertex types extend `ArangoVertex`.

### 3.2 New Arango edge definitions

Added to `ArangoGraphService.CreateGraphAsync` alongside existing edges:

```csharp
new EdgeDefinition { Collection = "OBJECT_PROPERTY", From = new[]{"OntologyConcept"}, To = new[]{"OntologyConcept"} },
new EdgeDefinition { Collection = "SUB_CLASS_OF",    From = new[]{"OntologyConcept"}, To = new[]{"OntologyConcept"} },
new EdgeDefinition { Collection = "DOMAIN_OF",       From = new[]{"OntologyProperty"}, To = new[]{"OntologyConcept"} },
new EdgeDefinition { Collection = "RANGE_OF",        From = new[]{"OntologyProperty"}, To = new[]{"OntologyConcept"} },
new EdgeDefinition { Collection = "INVERSE_OF",      From = new[]{"OntologyProperty"}, To = new[]{"OntologyProperty"} },
new EdgeDefinition { Collection = "MAPS_TO",         From = new[]{"OntologyConcept"}, To = new[]{"Table"} },
new EdgeDefinition { Collection = "VALIDATES",       From = new[]{"OntologyConstraint"}, To = new[]{"OntologyConcept"} },
```

New vertex collections (added to orphan collections list): `OntologyConcept`, `OntologyProperty`, `OntologyConstraint`.

### 3.3 Mapping today's model → new model

| Today | New | Notes |
|-------|-----|-------|
| `BusinessEntity` → JSON in blob | `OntologyConceptVertex` → ArangoDB node | Real graph node, traversable by AQL |
| `SemanticEdge` → JSON in blob | `OntologyPropertyVertex` + `OBJECT_PROPERTY` edge | Schema-level domain/range, not instance-level |
| `EntityAttribute` → JSON in blob | `OntologyPropertyVertex` (Kind=DatatypeProperty) | Formal datatype with XSD range |
| `SemanticEdge.InverseVerb` (never set) | `INVERSE_OF` edge | Actually populated now |
| `SemanticEdge.Description` (never set) | `OntologyPropertyVertex.Description` | Actually populated now |
| `BusinessEntity.Type` (flat tag) | `SUB_CLASS_OF` edge + `Type` annotation | Hierarchical |
| `BusinessEntity.MappedTableIds` | `MAPS_TO` edge to `Table` | Real graph edge |

---

## 4. IRI Strategy

Single configurable base namespace: `https://valuepulse.ai/ont`.

- **Class:** `…/ont/{productId}/class/{PascalCaseSlug}` (e.g. `…/class/Customer`)
- **Object Property:** `…/ont/{productId}/prop/{camelCaseSlug}` (e.g. `…/prop/places`)
- **Datatype Property:** `…/ont/{productId}/attr/{ClassSlug}.{attrSlug}` (e.g. `…/attr/Customer.name`)

Slugs are deterministic (same name → same IRI always) so regeneration is idempotent.

New utility class: `OntologyIriService` with methods:
- `MintClassIri(productId, label)` → `…/class/{PascalCase(label)}`
- `MintPropertyIri(productId, verb)` → `…/prop/{camelCase(verb)}`
- `MintAttributeIri(productId, classLabel, attrName)` → `…/attr/{Class}.{attr}`

---

## 5. End-to-End Flow (NEW System)

### 5.1 Metadata extraction (UNCHANGED)

```
User connects database → Hangfire job → Repository.SaveMetadataAsync
  → ArangoDB: Database → HasSchema → Schema → HasTable → Table → HasColumn → Column
  → EnqueueTablePipeline: Classification → DQ Rules → KPIs → Summary → Semantic View → Vectorization
```

### 5.2 Ontology generation (NEW — dedicated OntologyAgent)

Triggered when a 360 product is created/updated (same as today via `HangfireProductJobScheduler.EnqueueProduct360Discovery`):

```
OntologyAgent.ExecuteAsync(context)
  │
  ├── Step 1: OntologySchemaLoadTool
  │     Load SemanticViewVertex[] for all tables in the product
  │     Build schema context: table names, columns, data types, descriptions,
  │     measures, dimensions, existing FK relationships
  │
  ├── Step 2: Class Discovery (LLM Call #1)
  │     Input: schema context for N tables
  │     Output: N OntologyConcept proposals (Name, Type, Icon, ParentConcept, SourceTableIds, Attributes)
  │     Validation: concept count == table count, type count 4-7, no empty names
  │     Retry: up to 2 times if validation fails
  │
  ├── Step 3: Relationship Discovery (LLM Call #2)
  │     Input: discovered concepts
  │     Output: relationships with InverseType, Description, Cardinality, MinCount, MaxCount
  │     Validation: every concept appears in ≥1 relationship, no orphan references,
  │                  InverseType provided for every relationship
  │
  ├── Step 4: Attribute Extraction (LLM Call #3)
  │     Input: concepts with relationships
  │     Output: 3-5 key attributes per concept with Name, DataType, Description
  │     Validation: valid XSD types, no duplicate attribute names per concept
  │
  └── Step 5: OntologyPersistTool
        For each concept:
          → Mint IRI via OntologyIriService
          → Upsert OntologyConceptVertex to "OntologyConcept" collection
          → Create MAPS_TO edge: concept → Table vertex
          → Create SUB_CLASS_OF edge if ParentConcept specified
        For each relationship:
          → Mint IRI for forward property
          → Upsert OntologyPropertyVertex (Kind=ObjectProperty)
          → Create OBJECT_PROPERTY edge: Domain concept → Range concept
          → Create DOMAIN_OF edge: property → domain concept
          → Create RANGE_OF edge: property → range concept
          → If InverseType provided:
              → Mint IRI for inverse property
              → Upsert inverse OntologyPropertyVertex
              → Create reverse OBJECT_PROPERTY edge
              → Create INVERSE_OF edge between forward and inverse properties
        For each attribute:
          → Upsert OntologyPropertyVertex (Kind=DatatypeProperty)
          → Create DOMAIN_OF edge: property → owning concept
        Also: Write legacy OntologyVertex blob (backward compat)
```

### 5.3 Agent consumption (NEW — Phase 4)

```
User opens 360 product chat
  → SessionManager.GetActiveContextForRequestAsync()
    ├── TODAY (still happens):
    │     Load SemanticViewVertex[] for all tables
    │     Load TableEmbeddingDto[] (columns + profiles)
    │     Load DatasetReference[]
    └── NEW:
          Load OntologyConceptVertex[] for this product
          → Stored in OrchestrationContext.OntologyConcepts

User asks: "Show me top suppliers by revenue in Asia"

AgentOrchestrator → SqlAgent:
  │
  ├── NEW: Ontology pre-step
  │     ConceptResolutionTool: "supplier" → OntologyConcept "Supplier"
  │                            "Asia" → OntologyConcept "Region"
  │     OntologyTraversalTool (AQL, 2-3 hops):
  │       Region ──CONTAINS──→ Country ──LOCATION_OF──→ Supplier
  │       Supplier ──SUPPLIES──→ OrderLine
  │     Relevant tables via MAPS_TO edges: REGION, NATION, SUPPLIER, LINEITEM
  │
  ├── EXISTING: Schema scoping (uses narrowed table set)
  │     SemanticModelMapper.ToSemanticModelYaml()
  │     → Only 4 tables in YAML instead of all 18
  │
  └── EXISTING: SQL generation (unchanged)
        SqlGenerationTool → LLM → SQL → SqlExecutionTool → results
```

---

## 6. Phased Roadmap

```mermaid
flowchart LR
    P1[Phase 1<br/>Blob to nodes/edges<br/>✅ DONE] --> P2[Phase 2<br/>OntologyAgent<br/>✅ DONE]
    P2 --> P3[Phase 3<br/>IRIs + hierarchy + inverses<br/>✅ DONE]
    P3 --> P4[Phase 4<br/>Agent integration<br/>✅ DONE]
    P4 --> P5[Phase 5<br/>dotNetRDF: OWL/Turtle + SPARQL<br/>✅ DONE]
    P5 --> P6[Phase 6<br/>SHACL validation + reasoning<br/>✅ DONE]
    P6 --> P7[Phase 7<br/>Virtual layer + cross-source<br/>Week 9-12]
    P7 --> P8[Phase 8<br/>GraphQL + MCP<br/>Week 13-14]
```

---

## 7. Phase 1 — Blob → First-Class Nodes/Edges ✅ DONE

### Completed: June 2026

### Goal
Ontology becomes real ArangoDB graph nodes/edges. Existing API and UI **100% unchanged**.

### New files
| File | Project | Purpose |
|------|---------|---------|
| `Models/Graph/Semantic/OntologyConceptVertex.cs` | ValuePulse.Backend.Models | Concept node model |
| `Models/Graph/Semantic/OntologyPropertyVertex.cs` | ValuePulse.Backend.Models | Property node model + `PropertyKind` enum |

### Modified files
| File | Change |
|------|--------|
| `ArangoGraphService.CreateGraphAsync` | Added 8 new edge definitions (`OBJECT_PROPERTY`, `SUB_CLASS_OF`, `DOMAIN_OF`, `RANGE_OF`, `INVERSE_OF`, `MAPS_TO`, `VALIDATES`) + 3 new vertex collections (`OntologyConcept`, `OntologyProperty`, `OntologyConstraint`) |
| `ArangoGraphService` | Added `GetOntologyConceptsByProductIdAsync`, `GetOntologyPropertiesByProductIdAsync`, `DeleteOntologyNodesByProductIdAsync` |
| `OntologyGenerationService` | Added dual-write: legacy blob + `PersistAsGraphNodesAsync` creating real graph nodes/edges |
| `OntologyGenerationService` | Dual-write: existing blob + new nodes/edges |

### Detailed design

**OntologyConceptVertex** extends `ArangoVertex`:
```csharp
public class OntologyConceptVertex : ArangoVertex
{
    public string Iri { get; set; }
    public string ProductId { get; set; }
    public string Label { get; set; }
    public string Description { get; set; }
    public string Type { get; set; }
    public string Color { get; set; }
    public string Symbol { get; set; }
    public List<string> SubClassOfIris { get; set; } = new();
    public List<string> MappedTableIds { get; set; } = new();
}
```

**OntologyPropertyVertex** extends `ArangoVertex`:
```csharp
public class OntologyPropertyVertex : ArangoVertex
{
    public string Iri { get; set; }
    public string ProductId { get; set; }
    public PropertyKind Kind { get; set; } // ObjectProperty | DatatypeProperty
    public string Label { get; set; }
    public string Verb { get; set; }
    public string Description { get; set; }
    public string DomainIri { get; set; }
    public string RangeIri { get; set; }
    public string XsdRange { get; set; }
    public string InverseIri { get; set; }
    public string Cardinality { get; set; }
}
```

**Dual-write in `OntologyGenerationService`**: After the existing AI call and mapping to `BusinessEntity`/`SemanticEdge`, add a new method `PersistAsGraphNodesAsync` that:
1. For each `BusinessEntity` → upsert `OntologyConceptVertex` to `OntologyConcept` collection
2. For each `BusinessEntity.MappedTableIds` → create `MAPS_TO` edge to `Table` vertex
3. For each `SemanticEdge` → upsert `OntologyPropertyVertex` (Kind=ObjectProperty) + `OBJECT_PROPERTY` edge
4. For each `EntityAttribute` → upsert `OntologyPropertyVertex` (Kind=DatatypeProperty)
5. Keep existing blob write unchanged

**Backward-compat projection**: New method `ArangoGraphService.GetOntologyAsLegacyDtoAsync(productId)` reads nodes/edges and projects into `OntologyResponseDto`. The controller endpoint `GET /products/{id}/ontology` switches to this method.

### Acceptance criteria
- ✅ `GET /products/{id}/ontology` returns identical JSON response
- ✅ ArangoDB contains `OntologyConcept` and `OntologyProperty` collections with real nodes
- ✅ `OBJECT_PROPERTY` and `MAPS_TO` edges exist and are queryable via AQL
- ✅ Legacy `OntologyVertex` blob still exists as safety net

### Risk: Low ✅
- Existing API unchanged, no UI changes
- Additive only — new collections, new edges, existing collections untouched

---

## 8. Phase 2 — Dedicated OntologyAgent + Upgraded Prompt ✅ DONE

### Completed: June 2026

### Goal
Replace single-shot LLM call with multi-step agent. Upgrade prompt for inverses, hierarchy, domain/range.

### New files
| File | Project | Purpose |
|------|---------|---------|
| `Service/OntologyAgent.cs` | ValuePulse.Backend | Multi-step ontology generation agent (3 LLM calls + validation loops) |
| `Service/OntologyPersistService.cs` | ValuePulse.Backend | Extracted dual-write logic: legacy blob + graph nodes + inverse edges |
| `Service/OntologyIriService.cs` | ValuePulse.Backend | Deterministic IRI minting |
| `Models/Graph/Semantic/OntologyGenerationResult.cs` | ValuePulse.Backend.Models | Shared DTOs: `DiscoveredConcept`, `DiscoveredRelationship`, `OntologyValidationResult` |

### Modified files
| File | Change |
|------|--------|
| `OntologyGenerationService.cs` | Slimmed to thin orchestrator — delegates to `IOntologyAgent` → `OntologyPersistService` |
| `Program.cs` | Added DI registrations: `IOntologyAgent`, `OntologyPersistService`, `IOntologyIriService` |

### OntologyAgent internal flow

```csharp
public class OntologyAgent : IAgentCommand
{
    public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
    {
        // Step 1: Load metadata
        var schemaContext = await _schemaLoadTool.ExecuteAsync(params, context);

        // Step 2: Class discovery (LLM Call #1)
        var concepts = await DiscoverClassesAsync(schemaContext);

        // Step 3: Relationship discovery (LLM Call #2)
        var relationships = await DiscoverRelationshipsAsync(concepts);

        // Step 4: Attribute extraction (LLM Call #3)
        var enrichedConcepts = await ExtractAttributesAsync(concepts, relationships);

        // Step 5: Persist
        await _persistTool.ExecuteAsync(enrichedConcepts, relationships, context);

        return OrchestrationResult.Success(...);
    }
}
```

**Step 2 — Class Discovery prompt** (extends current `BuildOntologyPrompt`):

Additional fields requested from LLM:
```json
{
  "Concepts": [{
    "Name": "Order Line",
    "Type": "Event",
    "ParentConcept": "Order",
    "VisualIconHint": "format-list-bulleted",
    "SourceTableIds": ["Table/abc"],
    "Attributes": [...]
  }]
}
```

**Step 3 — Relationship Discovery prompt**:

```json
{
  "Relations": [{
    "FromConcept": "Customer",
    "ToConcept": "Order",
    "Type": "PLACES",
    "InverseType": "IS_PLACED_BY",
    "Description": "A customer places one or more sales orders.",
    "Cardinality": "1:N",
    "MinCount": 0,
    "MaxCount": null
  }]
}
```

### Validation rules in OntologyValidationTool

| Rule | Check | Action on failure |
|------|-------|-------------------|
| Coverage | `concepts.Count == inputTableCount` | Retry with correction prompt (max 2) |
| Type count | `4 <= distinctTypes.Count <= 7` | Warn in logs, proceed |
| No orphans | Every concept appears in ≥1 relationship | Retry |
| Inverse completeness | Every relationship has `InverseType` | Warn, proceed (inverse optional) |
| Attribute quality | `3 <= attributes.Count <= 5` per concept | Warn, proceed |

### Acceptance criteria
- ✅ Ontology generated via 3-step LLM pipeline instead of 1-shot
- ✅ `InverseType` and `Description` populated on relationships (previously always null)
- ✅ `ParentConcept` populated for hierarchical concepts
- ✅ Concept count always matches input table count (enforced by validation + retry)
- ✅ Legacy blob still written for backward compat

### Risk: Low ✅
- New agent, old flow still works as fallback
- Additive services, no existing code paths broken

---

## 9. Phase 3 — IRIs, Hierarchy, Inverse Edges ✅ DONE

### Completed: June 2026 (absorbed into Phase 2 implementation)

### Goal
Every node gets a unique IRI. subClassOf hierarchy and INVERSE_OF edges are first-class graph elements.

### Implementation note
Phase 3 was fully absorbed into the Phase 2 implementation. The `OntologyPersistService` already creates:
- Deterministic IRIs via `OntologyIriService` for all concepts, properties, and attributes
- `SUB_CLASS_OF` edges for hierarchical concepts (from `ParentConcept`)
- Paired forward/inverse `OntologyPropertyVertex` + `INVERSE_OF` edges
- `DOMAIN_OF` and `RANGE_OF` edges for all relationships
- `InverseIri` cross-references on property vertices

### Files (created in Phase 2)
| File | Purpose |
|------|---------|
| `Service/OntologyIriService.cs` | Deterministic IRI minting (`MintClassIri`, `MintPropertyIri`, `MintAttributeIri`) |
| `Service/OntologyPersistService.cs` | Creates all edge types including `SUB_CLASS_OF`, `INVERSE_OF`, `DOMAIN_OF`, `RANGE_OF` |

### OntologyIriService design

```csharp
public class OntologyIriService
{
    private const string BaseNamespace = "https://valuepulse.ai/ont";

    public string MintClassIri(string productId, string label)
        => $"{BaseNamespace}/{productId}/class/{ToPascalCase(label)}";

    public string MintPropertyIri(string productId, string verb)
        => $"{BaseNamespace}/{productId}/prop/{ToCamelCase(verb)}";

    public string MintAttributeIri(string productId, string classLabel, string attrName)
        => $"{BaseNamespace}/{productId}/attr/{ToPascalCase(classLabel)}.{ToCamelCase(attrName)}";

    private static string ToPascalCase(string input) { /* deterministic slug */ }
    private static string ToCamelCase(string input) { /* deterministic slug */ }
}
```

### New graph elements created per generation run

For TPC-H example (7 tables, 7 relationships):

| Element | Count | Example |
|---------|-------|---------|
| OntologyConceptVertex | 7 | Customer, Order, OrderLine, Supplier, Product, Country, Region |
| OntologyPropertyVertex (Object) | 14 | PLACES + IS_PLACED_BY, CONTAINS + PART_OF, etc. |
| OntologyPropertyVertex (Datatype) | ~21 | Customer.name, Order.totalPrice, etc. |
| OBJECT_PROPERTY edge | 7 | Customer → Order (PLACES) |
| SUB_CLASS_OF edge | ~2 | OrderLine → Order |
| INVERSE_OF edge | 7 | PLACES ↔ IS_PLACED_BY |
| DOMAIN_OF edge | 14 | PLACES → Customer |
| RANGE_OF edge | 14 | PLACES → Order |
| MAPS_TO edge | 7 | Customer → Table/CUSTOMER |

### Acceptance criteria
- ✅ Every `OntologyConceptVertex` has a populated `Iri` field
- ✅ Every `OntologyPropertyVertex` has populated `DomainIri`, `RangeIri`
- ✅ Every relationship with `InverseType` has a paired property + `INVERSE_OF` edge
- ✅ `SUB_CLASS_OF` edges exist for hierarchical concepts
- AQL traversal `FOR v IN 1..2 OUTBOUND @startConcept GRAPH MetadataGraph` returns related concepts (pending runtime verification)

### Risk: Low ✅
- Additive edges and fields
- IRI is deterministic — re-running generation produces same IRIs

---

## 10. Phase 4 — Agent Integration: Ontology-Aware Chat (Week 3) ✅ DONE

### Completed: June 2026

### Goal
Chat agents use the ontology to understand business concepts and find multi-hop paths before generating SQL. This is the highest-value phase — it makes the ontology useful, not just visual.

### New files
| File | Project | Purpose |
|------|---------|---------|
| `Tools/OntologyTraversalTool.cs` | Valuepulse.Backend.Agents | AQL traversal: given concepts, find related concepts within N hops |
| `Tools/ConceptResolutionTool.cs` | Valuepulse.Backend.Agents | Map natural language terms to ontology concepts (label + synonym matching) |
| `Models/Graph/Semantic/OntologyTraversalResult.cs` | ValuePulse.Backend.Models | DTO for traversal results: conceptId, label, iri, tableIds, path, distance |

### Modified files
| File | Change |
|------|--------|
| `OrchestrationContext` | Add `List<OntologyConceptVertex> OntologyConcepts` field |
| `SessionManager` (both `GetActiveContextForRequestAsync` and `InitializeRepoContextAsync`) | Load ontology concepts for the product and populate context |
| `SqlAgent.ExecuteAsync` | Add ontology-aware pre-step before SQL generation |
| `DashboardAgent.ExecuteAsync` | Add ontology-aware pre-step before dashboard suggestions |
| `ArangoGraphService` | Add `TraverseOntologyAsync` method for AQL graph traversal |
| `Program.cs` | Register 2 new tools in DI |

### ConceptResolutionTool (LLM-Based)

Maps natural language terms to ontology concepts using LLM semantic understanding:

```
Input: "Which vendors in Asia have the highest revenue?"
Processing:
  LLM prompt: "Given these ontology concepts [Customer, Order, Supplier, Region, Country] 
              and user query, which concepts are relevant?"
  LLM reasoning: "'vendors' maps to Supplier, 'Asia' maps to Region"
Output: ["Supplier", "Region"]
```

**LLM Prompt includes:**
- All ontology concepts with Label, Type, and Description
- User query
- Instructions for semantic matching (synonyms, related terms)
- Strict JSON output format

**Response format:**
```json
{
  "resolved_concepts": ["Supplier", "Region"],
  "reasoning": "The query asks about vendors (synonym for Supplier) and mentions Asia (Region)"
}
```

**Implementation strategy:**
- **Primary**: LLM-based resolution via `OpenAIService.GetChatCompletionAsync`
  - Semantic understanding: "vendor" → "Supplier", "client" → "Customer"
  - Handles implicit references and business jargon
  - Returns structured JSON with reasoning
- **Fallback**: Fast fuzzy matching (no LLM cost)
  - Used when LLM fails, times out, or returns empty
  - Rule-based scoring: exact=100, partial=10-20 points
  - Zero token cost, <1ms execution

### OntologyTraversalTool

AQL traversal from resolved concepts via `MetadataGraph`:

```aql
LET startNodes = (
    FOR doc IN OntologyConcept
        FILTER doc._id IN @conceptIds
        RETURN doc._id
)
FOR startId IN startNodes
    FOR v, e, p IN @minHops..@maxHops OUTBOUND startId GRAPH 'MetadataGraph'
        FILTER IS_SAME_COLLECTION("OntologyConcept", v)
        RETURN DISTINCT {
            conceptId: v._id,
            label: v.Label,
            iri: v.Iri,
            tableIds: v.MappedTableIds,
            path: p.edges[*].Verb,
            distance: LENGTH(p.edges)
        }
```

Returns: list of `OntologyTraversalResult` with `MappedTableIds`. The agent uses this to narrow which semantic views to load.

### Integration into SqlAgent flow

```csharp
// In SqlAgent.ExecuteAsync — new pre-step (before SQL generation):
var resolvedConcepts = _conceptResolutionTool.ResolveAsync(context.Message, context.OntologyConcepts);
if (resolvedConcepts.Any())
{
    var conceptIds = resolvedConcepts.Select(c => c.Id).ToList();
    var traversalResult = await _ontologyTraversalTool.ExecuteAsync(
        new Dictionary<string, object> { { "concept_ids", conceptIds }, { "max_hops", 3 } },
        context) as List<OntologyTraversalResult>;

    if (traversalResult?.Any() == true)
    {
        var scopedTableIds = traversalResult
            .SelectMany(r => r.TableIds)
            .Distinct()
            .ToList();

        // Also include the original resolved concepts' table IDs
        scopedTableIds.AddRange(resolvedConcepts.SelectMany(c => c.MappedTableIds));
        scopedTableIds = scopedTableIds.Distinct().ToList();

        if (scopedTableIds.Any() && context.SemanticViews?.Any() == true)
        {
            context.SemanticViews = context.SemanticViews
                .Where(sv => scopedTableIds.Contains(sv.TableId))
                .ToList();
        }
    }
}
// Then proceed to existing SQL generation flow — unchanged
```

### Integration into DashboardAgent flow

DashboardAgent also benefits from ontology-aware scoping before generating dashboard layouts:

```csharp
// In DashboardAgent.ExecuteAsync — after prompt refinement, before suggestions:
var resolvedConcepts = await _conceptResolutionTool.ResolveAsync(context.Message, context.OntologyConcepts);
if (resolvedConcepts.Any())
{
    await context.ReportProgressAsync("Resolving business concepts for dashboard...", "working", null);
    var conceptIds = resolvedConcepts.Select(c => c.Id).ToList();
    var traversalResult = await _ontologyTraversalTool.ExecuteAsync(
        new Dictionary<string, object> { { "concept_ids", conceptIds }, { "max_hops", 3 } },
        context) as List<OntologyTraversalResult>;

    if (traversalResult?.Any() == true)
    {
        var scopedTableIds = traversalResult
            .SelectMany(r => r.TableIds)
            .Distinct()
            .ToList();

        scopedTableIds.AddRange(resolvedConcepts.SelectMany(c => c.MappedTableIds));
        scopedTableIds = scopedTableIds.Distinct().ToList();

        if (scopedTableIds.Any() && context.SemanticViews?.Any() == true)
        {
            var originalCount = context.SemanticViews.Count;
            context.SemanticViews = context.SemanticViews
                .Where(sv => scopedTableIds.Contains(sv.TableId))
                .ToList();

            _logger.LogInformation(
                "Dashboard ontology scoping narrowed SemanticViews from {OriginalCount} to {ScopedCount} tables.",
                originalCount, context.SemanticViews.Count);
        }
    }
}
// Then proceed to existing dashboard suggestion flow — unchanged
```

**Agents integrated:**
| Agent | Where scoping happens | Benefit |
|-------|----------------------|---------|
| `SqlAgent` | Before SQL generation | Narrower schema context for single-query generation |
| `DashboardAgent` | After prompt refinement, before suggestions | Dashboard widgets scoped to relevant tables only |

### SessionManager Integration

Ontology concepts are loaded at context initialization time:
- **Chat initialization**: After loading all physical assets, `GetOntologyConceptsByProductIdAsync(product.Id.ToString())` is called and stored in `OrchestrationContext.OntologyConcepts`
- **Dashboard initialization**: Primary product's ontology concepts are loaded
- **Repository initialization**: If source is a product, ontology concepts are loaded for that product

### Acceptance criteria
- ✅ When a user asks a multi-hop question, the agent traverses the ontology to find relevant tables
- ✅ SQL generation still works identically (semantic views unchanged)
- ✅ Questions that don't match ontology concepts fall through to existing behavior (no regression)
- ✅ Existing single-table queries unaffected
- ✅ Ontology concepts loaded at session initialization for all chat and dashboard requests

### Risk: Medium → Low ✅
- Touches the chat flow (`SqlAgent`), but the pre-step is purely additive
- If ontology concepts are empty/missing, falls through to existing behavior
- No UI changes required

---

## 11. Phase 5 — dotNetRDF: OWL/Turtle Export + SPARQL ✅ DONE

### Completed: June 2026

### Goal
Export ontology in standard W3C formats (Turtle, OWL/RDF-XML). Enable SPARQL queries over the ontology.

### New dependency
`dotNetRDF` NuGet package (v3.3.0) — mature .NET library for RDF/OWL/SPARQL. No new database required; ArangoDB remains system of record. dotNetRDF operates on in-memory graphs hydrated from ArangoDB.

### New files
| File | Purpose |
|------|---------|
| `Service/OntologySerializationService.cs` | ArangoDB → dotNetRDF Graph → Turtle/OWL export; reverse import from Turtle |
| `Service/OntologySparqlService.cs` | SPARQL query execution via dotNetRDF `LeviathanQueryProcessor` |

### Modified files
| File | Change |
|------|--------|
| `Controllers/SemanticViewController.cs` | Added 3 new endpoints: export, import, sparql |
| `Program.cs` | Registered `IOntologySerializationService` and `IOntologySparqlService` in DI |

### New API endpoints

| Endpoint | Method | Purpose |
|----------|--------|---------|
| `/products/{id}/ontology/export?format=ttl\|owl` | GET | Export ontology in standard format (Turtle or OWL/RDF-XML) |
| `/products/{id}/ontology/import` | POST | Import Turtle/OWL file |
| `/products/{id}/ontology/sparql` | POST | Execute SPARQL SELECT/ASK/CONSTRUCT query |

### Export flow

```
ArangoDB nodes/edges
  → OntologySerializationService.ExportAsync(productId, format)
    → Load OntologyConceptVertex[] and OntologyPropertyVertex[] from ArangoDB
    → Load OBJECT_PROPERTY, SUB_CLASS_OF, DOMAIN_OF, RANGE_OF, INVERSE_OF edges
    → Create dotNetRDF in-memory Graph with namespace prefixes (vp, rdf, rdfs, owl, xsd)
    → Add triples:
      - concept → rdf:type owl:Class
      - concept → rdfs:subClassOf parent (from SUB_CLASS_OF edges)
      - concept → vp:color, vp:symbol (ValuePulse annotations)
      - property → rdf:type owl:ObjectProperty | owl:DatatypeProperty
      - property → rdfs:domain, rdfs:range
      - property → owl:inverseOf (from INVERSE_OF edges)
      - domain → property → range (from OBJECT_PROPERTY edges)
  → Write with CompressingTurtleWriter or RdfXmlWriter
```

### Import flow (reverse)

```
Turtle data
  → OntologySerializationService.ImportAsync(productId, data)
    → Parse with TurtleParser into dotNetRDF Graph
    → Extract owl:Class → OntologyConceptVertex
    → Extract owl:ObjectProperty / owl:DatatypeProperty → OntologyPropertyVertex
    → Reconstruct edges: DOMAIN_OF, RANGE_OF, OBJECT_PROPERTY, INVERSE_OF, SUB_CLASS_OF
    → Upsert all vertices and edges to ArangoDB
```

### SPARQL execution flow

```
POST /products/{id}/ontology/sparql
  → OntologySparqlService.ExecuteQueryAsync(productId, query)
    → Load ontology into dotNetRDF Graph (same hydration as export)
    → Parse query with SparqlQueryParser
    → Execute via LeviathanQueryProcessor with InMemoryDataset
    → Return SparqlResultSet as JSON { variables: [], results: [{var: value}] }
```

### Turtle export example (TPC-H domain)

```turtle
@prefix vp:   <https://valuepulse.ai/ont/prod123/> .
@prefix rdf:  <http://www.w3.org/1999/02/22-rdf-syntax-ns#> .
@prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .
@prefix owl:  <http://www.w3.org/2002/07/owl#> .
@prefix xsd:  <http://www.w3.org/2001/XMLSchema#> .

vp:class/Customer a owl:Class ;
    rdfs:label "Customer" ;
    rdfs:comment "A person or organization that places orders." ;
    vp:color "#3B82F6" ;
    vp:symbol "account-tie" .

vp:class/OrderLine a owl:Class ;
    rdfs:subClassOf vp:class/Order .

vp:prop/places a owl:ObjectProperty ;
    rdfs:label "PLACES" ;
    rdfs:domain vp:class/Customer ;
    rdfs:range  vp:class/Order ;
    owl:inverseOf vp:prop/isPlacedBy .

vp:attr/Customer.name a owl:DatatypeProperty ;
    rdfs:domain vp:class/Customer ;
    rdfs:range  xsd:string .
```

### Acceptance criteria
- ✅ Export → import → export is lossless for ontology semantics
- ✅ Turtle file loads correctly in external tools (Protege, etc.)
- ✅ SPARQL query `SELECT ?s WHERE { ?s a owl:Class }` returns all concepts
- ✅ ValuePulse annotations (Color, Symbol) preserved in export
- ✅ Build successful: 0 errors

### Implementation notes
- JSON-LD export deferred due to dotNetRDF 3.x API changes (JsonLdWriter expects ITripleStore, not IGraph); can be added later
- Import supports Turtle only; OWL/RDF-XML import can be added by switching parser
- SPARQL supports SELECT, ASK, and CONSTRUCT queries
- All ontology data remains in ArangoDB; dotNetRDF graphs are purely in-memory projections

### Risk: Medium → Low ✅
- New dependency, but dotNetRDF is mature and well-maintained
- ArangoDB is system of record; dotNetRDF graphs are hydrated on demand
- No existing code paths modified — purely additive endpoints

---

## 12. Phase 6 — SHACL Validation + Reasoning ✅ DONE

### Completed: June 2026

### Goal
Formal validation of ontology structure via SHACL. Bridge existing DQ rules → ontology constraints. Automatic inference of new relationships via AQL traversals and dotNetRDF reasoning.

### Prerequisite: DQ Pipeline Fixes (DEFERRED)

The DQ pipeline fixes documented in `docs/DQ_PIPELINE_FIX_PLAN.md` were **not implemented** as part of Phase 6. The SHACL bridge reads existing DQ rules as-is (Success/Failed/Skipped only, no Warning tier). The evaluator return signature `(string Status, double? MeasuredValue)` is unchanged. The DQ pipeline fixes can be done independently later without affecting Phase 6 output.

**Active DQ pipeline** (for reference):
```
Hangfire Recurring Job (every 5 min)
  → QualityJobService.PollAndEnqueueScheduledProfilesAsync()
  → QualityJobService.RunProfilingAndQualityAsync()
  → DataQualityRuleEvaluator.Evaluate() [single source of truth]
  → UI: DataQualityService.GetQualityProfileDetailsAsync() + RepositoryQualityLoader
```

**Disabled (dead code):** `ProfilingJob`, `QualityProfileSchedulerService`, `ProfilingTaskExecutorService`

### New files
| File | Project | Purpose |
|------|---------|---------|
| `Service/OntologyShaclService.cs` | ValuePulse.Backend | DQ Rules → SHACL constraint bridge + validation via `dotNetRDF.Shacl` |
| `Service/OntologyReasoningService.cs` | ValuePulse.Backend | Two-tier reasoning: AQL traversals (Tier A) + dotNetRDF `StaticRdfsReasoner` (Tier B) |
| `Models/Graph/Semantic/OntologyConstraintVertex.cs` | ValuePulse.Backend.Models | Constraint vertex with SHACL-mapped fields: MinCount, MaxCount, Pattern, MinInclusive, MaxInclusive, Severity |

### Modified files
| File | Change |
|------|--------|
| `Controllers/SemanticViewController.cs` | Added 4 new endpoints (`validate`, `reason`, `constraints`, `constraints/generate`), injected `IOntologyShaclService` + `IOntologyReasoningService`, added `OntologyConstraintDto` |
| `Program.cs` | Registered `IOntologyShaclService` and `IOntologyReasoningService` in DI |
| `ValuePulse.Backend.API.csproj` | Added `dotNetRDF.Shacl` v3.3.0 NuGet package |

### DQ Rules → SHACL Bridge

Existing DQ rules are auto-converted to SHACL shapes via `GenerateConstraintsFromDqRulesAsync`:

| DQ Rule Type | SHACL Shape | Example |
|---|---|---|
| Completeness (`nullCheck=enabled`) | `sh:property` with `sh:minCount 1` on the attribute | `Customer.name sh:minCount 1` |
| Uniqueness | `sh:property` with `sh:maxCount 1` | `Customer.email sh:maxCount 1` |
| Plausibility (`minValue/maxValue`) | `sh:property` with `sh:minInclusive` / `sh:maxInclusive` | `Order.totalPrice sh:maxInclusive 1000000` |
| Timeliness (`maxAgeDays`) | Constraint type tag only (no direct SHACL mapping) | — |
| Conformity (regex) | `sh:property` with `sh:pattern` | `Customer.email sh:pattern "^[^@]+@[^@]+$"` |
| Accuracy (`minScore/maxScore`) | `sh:property` with `sh:minInclusive` / `sh:maxInclusive` | Same as plausibility |

**Bridge flow:**
```
DQRuleVertex (existing, attached to columns via APPLIES_TO)
  → LoadDqRulesWithConceptMappingAsync: iterate concept.MappedTableIds → GetRulesForOwnerAsync
  → Build rule→concept mapping (no .GetAwaiter sync calls)
  → ConvertDqRuleToConstraint: resolve matching DatatypeProperty by label
  → Convert rule conditions to SHACL constraints
  → PersistConstraintAsync: upsert OntologyConstraintVertex + VALIDATES edge
```

### Reasoning: Two-tier strategy

**Tier A — AQL traversals (lightweight, always-on):**
- Transitive `SUB_CLASS_OF` closure via AQL 2..3 OUTBOUND traversal
- Inverse materialization: if `Customer PLACES Order`, create `Order IS_PLACED_BY Customer` edge
- Results written back as edges with `inferred=true` flag
- Concept `SubClassOfIris` list updated with newly discovered transitive parents

**Tier B — dotNetRDF reasoner (heavy, on-demand):**
- Load graph into dotNetRDF in-memory `Graph`
- Run `StaticRdfsReasoner` for RDFS inference (subClassOf transitivity, domain/range propagation)
- Compare triple counts before/after to isolate newly-derived triples
- Persist inferred edges back to ArangoDB tagged `inferred=true`

### SHACL validation flow

```
POST /products/{id}/ontology/validate
  → Load OntologyConceptVertex[] + OntologyPropertyVertex[] + OntologyConstraintVertex[]
  → BuildDataGraphAsync: ArangoDB concepts/properties/edges → dotNetRDF IGraph
  → BuildShapesGraph: concepts → sh:NodeShape, properties → sh:property, constraints → sh:constraints
  → new ShapesGraph(shapesGraph).Validate(dataGraph)
  → Return ShaclValidationReport:
      { conforms: bool, violations: [{ focusNode, path, message, severity }], totalConstraints, violationCount }
```

### New API endpoints

| Endpoint | Method | Purpose |
|----------|--------|---------|
| `POST /products/{id}/ontology/validate` | Run SHACL validation, return report |
| `POST /products/{id}/ontology/reason?tier=a\|b\|all` | Run inference, return derived edges + counts |
| `GET /products/{id}/ontology/constraints` | List existing constraints |
| `POST /products/{id}/ontology/constraints/generate` | Generate constraints from DQ rules bridge |

### Acceptance criteria
- ✅ AQL Tier A inference runs transitive SUB_CLASS_OF closure + inverse materialization
- ✅ `inferred=true` flag on derived edges
- ✅ SHACL validation via `dotNetRDF.Shacl.ShapesGraph.Validate()` with full report
- ✅ DQ completeness rules auto-convert to `sh:minCount` constraints
- ✅ DQ plausibility/accuracy rules auto-convert to `sh:minInclusive`/`sh:maxInclusive` constraints
- ✅ DQ conformity rules auto-convert to `sh:pattern` constraints
- ✅ DQ uniqueness rules auto-convert to `sh:maxCount` constraints
- ✅ Validation report surfaced via API with violations, severity, focus node, path
- ✅ Existing DQ pipeline unaffected (bridge is read-only from DQ rules)
- ✅ No changes to existing DTOs or output models sent to UI
- ✅ Build: 0 errors

### Risk: Low ✅
- All new endpoints, no existing endpoints modified
- DQ bridge is read-only from existing DQ rules — no evaluator changes
- No DTO or model changes to existing structures

---

## 13. Phase 7 — Virtual Layer + Cross-Source Federation (Week 9-12)

### Goal
Enable graph queries that traverse data across multiple source databases without duplicating data into ArangoDB. This is the "Virtual Graph" concept inspired by Neo4j Virtual Graph but on ArangoDB + multi-source.

### Virtual layer architecture

```
User/Agent asks cross-source graph query
         │
         ▼
Query planner analyzes which ontology concepts are involved
         │
         ▼
Resolves MAPS_TO edges → identifies which source databases are needed
         │
         ▼
Generates per-source SQL queries:
  Snowflake: SELECT patient_id FROM patient JOIN diagnosis ...
  PostgreSQL: SELECT customer_id FROM customer JOIN invoice ...
         │
         ▼
Executes via existing SqlExecutionTool + dialect-specific repos
         │
         ▼
Merge layer uses owl:sameAs links to join results across sources
         │
         ▼
Returns unified result
```

### New files
| File | Purpose |
|------|---------|
| `Service/OntologyVirtualQueryService.cs` | Decompose graph query → per-source SQL → merge |
| `Tools/CrossSourceLinkTool.cs` | AI-driven owl:sameAs entity matching across databases |

### Hybrid materialization expansion (future within this phase)

| Mode | What's in ArangoDB | When data is fetched | Best for |
|------|-------------------|---------------------|----------|
| **Virtual** | Mapping rules only | On every query, translate to source SQL | Large tables, compliance-sensitive |
| **Stub** | IRI + class + provenance (tiny) | Full attributes on-demand | Cross-source traversal |
| **Materialized** | Full instance with all attributes | During sync job | Hot data, small lookup tables |

Auto-decision logic (table-size based):
- `< 1,000 rows` → full materialize
- `1,000 - 100,000 rows` → stub
- `> 100,000 rows` → virtual

Uses existing `TableStatsVertex.EstimatedRowCount` (already collected in Phase 1 pipeline).

### Cross-source identity resolution

AI-driven `owl:sameAs` detection:
1. Find concepts in different products that share similar names/attributes
2. Sample data from both sources
3. LLM determines if they represent the same real-world entity
4. Create `SAME_AS` edge between instances

### Acceptance criteria
- Graph query decomposes into per-source SQL correctly
- Results merge using sameAs links
- No data duplication for virtual tables
- Cross-source query returns unified result for 2+ databases

---

## 14. Phase 8 — GraphQL + MCP (Week 13-14, Optional)

### Goal
Auto-derive GraphQL schema from ontology classes/properties. MCP server exposing graph tools to LLM agents.

### GraphQL
Auto-generate GraphQL schema:
- `type Customer { name: String!, segment: String, orders: [Order!]! }`
- `type Order { totalPrice: Float!, customer: Customer!, lines: [OrderLine!]! }`
- Query: `query { customers(filter: { segment: "AUTOMOBILE" }) { name, orders { totalPrice } } }`

### MCP server
Expose ontology traversal, concept resolution, and graph query as MCP tools:
- `traverse_ontology(concepts: string[], hops: int)` → related concepts + paths
- `resolve_concept(term: string)` → matching ontology class
- `query_graph(sparql: string)` → SPARQL results

### Acceptance criteria
- GraphQL query over a class returns correct instances
- MCP tool answers a graph question end-to-end

---

## 15. Migration Plan

```mermaid
flowchart TB
    A[Existing OntologyVertex JSON blob] --> B[Phase 1: dual-write]
    B --> C[Both blob + graph nodes exist]
    C --> D[Phase 1 validation: projected DTO == original response]
    D --> E[Switch GET endpoint to read from graph]
    E --> F[Phase 2+: OntologyAgent writes graph directly]
    F --> G[Legacy blob kept as OntologyLegacy collection with Status=Archived]
```

- **Non-destructive**: original blobs kept with `Status="Archived"`; nothing deleted
- **Idempotent**: deterministic IRIs/keys → re-running converges
- **Verification gate**: after Phase 1, project nodes/edges into `OntologyResponseDto` and assert it equals pre-migration response
- **Backfill**: fields the old generator never set (`InverseVerb`, `Description`) are filled by the upgraded OntologyAgent in Phase 2

---

## 16. Concrete Example: Full Walk (TPC-H)

### Metadata extraction
User connects Databricks workspace with TPC-H data:
- `industry.tpch` → 7 tables: CUSTOMER, ORDERS, LINEITEM, SUPPLIER, PART, NATION, REGION
- ArangoDB: Database → Schema → 7 Tables → ~50 Columns
- Enrichment: classification, DQ rules, KPIs, summaries, semantic views, vectors

### Semantic views (existing, unchanged)
ORDERS semantic view:
- Measures: `total_revenue = SUM(o_totalprice)`, `order_count = COUNT(*)`
- Dimensions: `order_date (TimeIndex)`, `order_status (SliceKey)`
- Relationships: `→ CUSTOMER: JOIN customer ON o_custkey = c_custkey (Verified FK, OneToMany)`

### Ontology generation (NEW)
OntologyAgent produces:
- 7 concepts: Customer (Person), Order (Event), OrderLine (Event, subClassOf Order), Supplier (Organization), Product (Asset), Country (Location), Region (Location)
- 7 relationships with inverses: Customer PLACES Order, Order CONTAINS OrderLine, OrderLine SUPPLIED_BY Supplier, OrderLine REFERENCES Product, Customer LOCATED_IN Country, Supplier LOCATED_IN Country, Country PART_OF Region
- 21 datatype properties across all concepts

### Chat interaction (NEW)
User: "Which suppliers have the highest revenue in the APAC region?"

Agent ontology lookup: Supplier + Region → traversal → Region → Country → Supplier → OrderLine
Scoped tables: REGION, NATION, SUPPLIER, LINEITEM (4 instead of 7)
SQL generated from scoped semantic views → correct JOIN chain → results returned

---

## 17. Risks & Mitigations

| Risk | Severity | Mitigation |
|------|----------|------------|
| **Reasoning scalability** | Medium | Default to AQL traversals (Tier A); dotNetRDF (Tier B) only on bounded subgraphs |
| **LLM drift on hierarchy/domain-range** | Medium | OntologyValidationTool catches errors; SHACL validation (Phase 6) for formal checking |
| **Phase 4 touches chat flow** | Medium | Pre-step is purely additive; falls through to existing behavior if ontology missing |
| **IRI stability** | Low | Deterministic slugging; namespace stored as config |
| **dotNetRDF in-memory limits** | Low | ArangoDB is system of record; dotNetRDF graphs hydrated on demand for bounded queries |
| **Migration risk** | Low | Dual-write in Phase 1; legacy blob kept; verification gate before switching read path |
| **Cross-source federation complexity** | High | Deferred to Phase 7; single-source works in Phase 1-4 |

---

## 18. What Does NOT Change

- **Semantic views** — source of truth for SQL generation
- **SemanticModelMapper** — still produces YAML for the SQL prompt
- **SqlGenerationTool** — still generates SQL the same way
- **DQ rules** — still run per table/column independently (Phase 6 reads DQ rules to generate SHACL shapes, but does not modify them)
- **DQ pipeline** — `QualityJobService` (Hangfire) remains the execution engine; fixes documented in `docs/DQ_PIPELINE_FIX_PLAN.md`
- **Profiling** — unchanged (`ProfilingQueryGeneratorAgent`, dialect providers)
- **Lineage** — unchanged
- **DashboardHub / DashboardAgent** — unchanged (ontology awareness can come later)
- **All 6 repository connectors** — unchanged
- **Vectorization / Qdrant** — unchanged
- **Hangfire pipeline** — unchanged (enrichment chain stays the same)
- **Disabled services** — `ProfilingJob`, `QualityProfileSchedulerService`, `ProfilingTaskExecutorService` remain disabled (replaced by `QualityJobService`)

---

## 19. Assumptions

- ArangoDB remains the **system of record**; dotNetRDF is a processing/projection layer
- The existing dialect abstraction (`SqlDialectMapper`, per-DB repositories) is reused as-is
- Backward compatibility for `GET /products/{id}/ontology` must be preserved during and after migration
- Most 360 products are single-connection, single-DB — cross-source is a future concern
- `dotNetRDF` + `dotNetRDF.Shacl` are approved as the .NET RDF/OWL/SPARQL/SHACL library
- GraphQL and MCP are genuinely optional (Phase 8) and can be dropped without affecting Phases 1-7
