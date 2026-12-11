# DQ Pipeline Fix Plan

> Build document — issues and fixes for the active Data Quality pipeline.
> Active code path: `QualityJobService` (Hangfire) → `DataQualityRuleEvaluator` → `RepositoryQualityLoader` / `DataQualityService`
> Last updated: June 2026.

---

## 1. Active Pipeline (What's Running)

```
Hangfire Recurring Job (every 5 min)
  → QualityJobService.PollAndEnqueueScheduledProfilesAsync()
      → GetActiveQualityProfilesAsync() — all QualityProfileRun with Status="Active"
      → IsScheduledToRun(profile) — Cronos cron check
      → Enqueue RunProfilingAndQualityAsync(jobExecId, profileId, tableId)

QualityJobService.RunProfilingAndQualityAsync()
  → GetColumnsForProfileAsync(profileId) — 1..3 OUTBOUND graph traversal
  → GetRulesForColumnAsync(col.Id) — per-column rules
  → ProfilingQueryGeneratorAgent.GenerateProfilingQuery() — SQL with conformity regex
  → ExecutePlatformQueryAsync() — runs SQL against source DB
  → ParseSnapshots() — maps rows to ColumnProfileSnapshotVertex (incl. RuleMetrics from col 14)
  → For each column:
      → CreateVertexAsync("ColumnProfileSnapshot", snapshot)
      → PROFILE_OF edge → Column
      → ExecuteColumnDQRulesAsync() → DataQualityRuleEvaluator.Evaluate()
      → CreateVertexAsync("DQExecution", execution)
      → EXECUTION_OF edge → DQRule
      → BASED_ON edge → ColumnProfileSnapshot
      → If Failed: DQViolation + TRIGGERED_BY edge
  → CreateVertexAsync("QualityProfileRun", runSummary)
  → RESULT_OF edge: runSummary → profileConfig
  → HAS_PROFILE_RUN edge: Table → runSummary
```

**Disabled (dead code, commented out in Program.cs):**
- `ProfilingJob.cs`
- `QualityProfileSchedulerService.cs`
- `ProfilingTaskExecutorService.cs`

---

## 2. Issues Found

### CRITICAL

#### C1: Completeness is binary — no gradation

**File:** `DataQualityRuleEvaluator.cs:54-73`

```csharp
bool cSuccess = maxMissing.HasValue
    ? (profile.NullCount ?? 0) <= maxMissing.Value
    : profile.NullPercentage.Value == 0; // ← ANY null = FAIL
```

**Problem:** When `maxMissing` is not configured (common), the rule fails if there's even 1 null in 10M rows. No "Warning" tier — it's pass or fail.

**Impact:** Tables with 99.99% completeness get a red "Failed" badge. Users stop trusting the system.

**Fix:** Add `maxPercentage` condition and Warning tier:
```
If maxPercentage configured:
  nullPct > maxPercentage → Failed
  nullPct > maxPercentage * 0.5 → Warning
  else → Success
If maxMissing configured:
  nulls > maxMissing → Failed
  nulls > maxMissing * 0.5 → Warning
  else → Success
If neither:
  nullPct == 0 → Success
  nullPct < 0.01 → Warning   (NEW: tolerate < 1%)
  else → Failed
```

---

#### C2: No Warning tier in any rule evaluator

**File:** `DataQualityRuleEvaluator.cs` (entire file)

**Problem:** Every rule returns only `"Success"`, `"Failed"`, or `"Skipped"`. The `"Warning"` status is never produced. Yet the entire UI is built for 4-state display:
- `QualityProfileRunVertex.WarningCount` — always 0
- `AggregatedResult.Warning` — always 0
- `IntegrityMetrics` — stability score inflated (warnings counted as passes)
- `RuleConditionCompound.Warning` — always 0
- DQViolation vertices only created on `"Failed"`

**Impact:** Warning column in every chart, badge, and summary is always empty/zero. Users have no early-warning signal.

**Fix:** Add Warning thresholds to every rule type:
| Rule | Success | Warning | Failed |
|------|---------|---------|--------|
| Completeness | nullPct ≤ threshold | nullPct ≤ threshold × 2 | above |
| Uniqueness | cardinality ≥ 0.999 | cardinality ≥ 0.95 | below |
| Plausibility | within bounds | within 10% over bounds | outside |
| Timeliness | age ≤ maxDays | age ≤ maxDays × 1.5 | above |
| Conformity | failRate = 0 | failRate < 5% | ≥ 5% |
| Accuracy | within bounds | within 10% over bounds | outside |

---

#### C3: `RepositoryQualityLoader.AggregateRuleMetrics` re-derives failures incorrectly

**File:** `RepositoryQualityLoader.cs:315-360`

```csharp
if (definitionId.Contains("complete"))
{
    failures = snapshot.NullCount ?? 0;  // ← ALL nulls counted as failures
}
if (definitionId.Contains("unique"))
{
    failures = totalRows - distinct;  // ← ALL duplicates counted as failures
}
```

**Problem:** This independently re-calculates failure counts from raw snapshot data, ignoring the actual rule conditions:
- Completeness with `maxMissing=50` means the first 50 nulls are acceptable. But the loader counts ALL nulls as failures.
- Uniqueness failures = `totalRows - distinctRows`. For a non-PK column with 80% cardinality, this counts 20% of rows as "failures" — but the rule doesn't mean every non-distinct row is a failure.

**Impact:** The "Rules" summary card on the quality page shows inflated failure counts that don't match the per-rule evaluations.

**Fix:** Use `DataQualityRuleEvaluator.Evaluate()` instead of raw snapshot math, or at minimum respect the rule's conditions when counting.

---

### HIGH

#### H1: Uniqueness requires exact 1.0 cardinality — no tolerance

**File:** `DataQualityRuleEvaluator.cs:75-82`

```csharp
bool uSuccess = Math.Abs(profile.Cardinality.Value - 1.0) < 1e-9;
```

**Problem:** For large tables, `DistinctCount / TotalCount` as double can be 0.9999999999 due to floating-point. The `1e-9` tolerance is tight. More importantly, non-PK columns may be "unique enough" at 0.99.

**Fix:** Add `minCardinality` condition (default 0.999). Warn below threshold.

---

#### H2: NullPercentage returned as ratio (0-1), UI may expect percentage (0-100)

**File:** `DataQualityRuleEvaluator.cs:71`

```csharp
return cSuccess
    ? ("Success", profile.NullPercentage.Value)  // ← 0.05 for 5%
    : ("Failed", profile.NullPercentage.Value);
```

**Problem:** `NullPercentage` is stored as a ratio (0-1). The `MeasuredValue` returned to the UI is 0.05 for 5% nulls. `DQExecutionVertex.MeasuredValue` stores 0.05. The UI might display "0.05%" or "0.05" instead of "5%".

**Fix:** Return `profile.NullPercentage.Value * 100.0` so MeasuredValue is always in 0-100 range.

---

#### H3: `RepositoryQualityLoader` snapshot matching is fragile

**File:** `RepositoryQualityLoader.cs:160-163`

```csharp
var relevantSnapshot = allSnapshots
    .Where(s => Math.Abs((s.ProfiledAt - latestRun.CreatedAt).TotalSeconds) < 600)
    .OrderByDescending(s => s.ProfiledAt)
    .FirstOrDefault();
```

**Problem:** Uses a 600-second (10-minute) time window to match snapshots to runs. If the profiling SQL takes longer than 10 minutes, or if the clock drifts, snapshots won't match. Meanwhile, `QualityJobService` writes `ExecutionBatchId` on both the run summary and snapshots — but the loader doesn't use it.

**Fix:** Use `ExecutionBatchId` matching (primary), fall back to time window.

---

#### H4: `GetColumnsForProfileAsync` traverses 1..3 hops OUTBOUND — too broad

**File:** `ArangoGraphService.cs:1836-1846`

```aql
FOR v, e, p IN 1..3 OUTBOUND @startVertex GRAPH 'MetadataGraph'
    FILTER IS_SAME_COLLECTION('Column', v)
    RETURN DISTINCT { ... }
```

**Problem:** The edge definitions are:
- `QualityProfileRun → PART_OF_PROFILE → DQRule` (1 hop)
- `DQRule → APPLIES_TO → Column` (2 hops)

So 2 hops is correct. But 1..3 means it also reaches 3-hop destinations through other edges. If a `Column` has an `APPLIES_TO` edge from a rule in a **different** profile, and that column is also reachable through some other path, it could include wrong columns.

**Impact:** Low in practice (DISTINCT helps), but the query is unnecessarily broad.

**Fix:** Change to `1..2 OUTBOUND` with explicit edge collection filters for `PART_OF_PROFILE` then `APPLIES_TO`.

---

#### H5: `RowCount` on run summary uses `snapshots.Max(TotalCount)` — not total table rows

**File:** `QualityJobService.cs:198`

```csharp
RowCount = snapshots.Count > 0 ? snapshots.Max(s => s.Item2.TotalCount) : 0,
```

**Problem:** `snapshots` is one snapshot per column. Each snapshot has its own `TotalCount` from the profiling SQL (which is the same for all columns since it's `COUNT(*)`). Taking `Max` works, but if any column's profiling returned 0 rows (error case), it still picks the max. Semantically, `RowCount` should represent the table's row count, not the max of column-level counts.

**Impact:** Low — works correctly in practice since all columns share the same query's `COUNT(*)`.

---

### MEDIUM

#### M1: Accuracy and Plausibility are identical evaluators

**File:** `DataQualityRuleEvaluator.cs:37-52` vs `84-98`

**Problem:** Both compare `profile.MinValue` >= min condition and `profile.MaxValue` <= max condition. The only difference is condition key names (`minScore/maxScore` vs `minValue/maxValue`). Semantically, "accuracy" should measure correctness of values (e.g., compared to a reference), not range bounds — that's what "plausibility" does.

**Impact:** Users who create both accuracy and plausibility rules on the same column get redundant evaluations.

**Fix:** Either document that accuracy = plausibility for now, or differentiate accuracy to use a reference dataset comparison (cross-table, future enhancement).

---

#### M2: `QualityProfileRunVertex` serves dual purpose (config + execution result)

**Problem:** The same model stores:
- **Schedule config**: `Name`, `Schedule`, `Status="Active"`, `TargetTableId`
- **Execution result**: `PassedCount`, `FailedCount`, `WarningCount`, `RowCount`, `ExecutionBatchId`

`GetActiveQualityProfilesAsync()` returns all with `Status="Active"`. Execution results don't set `Status`, so they won't appear. But `GetProfileRunsForTableAsync()` returns ALL `QualityProfileRun` documents for a table — both configs and results mixed together.

**Impact:** `RepositoryQualityLoader.CalculateIntegrityMetrics` calculates trends across all runs, but the first "run" is actually the schedule config (with `PassedCount=0`, `RowCount=0`), which corrupts the trend line.

**Fix:** Add a `Type` field: `"Configuration"` vs `"ExecutionResult"`. Filter in queries. Or use separate collections.

---

#### M3: `ProfilingTaskExecutorService` and `ProfilingJob` contain dead evaluator code

**Files:** `ProfilingTaskExecutorService.cs:324-443`, `ProfilingJob.cs`

**Problem:** Both have their own `EvaluateRule` methods that diverge from `DataQualityRuleEvaluator`. These services are commented out in `Program.cs` but the code exists and could confuse future developers.

**Fix:** Remove the dead code or mark as `[Obsolete]`.

---

#### M4: `IsScheduledToRun` silently swallows exceptions

**File:** `QualityJobService.cs:404`

```csharp
catch { return false; }
```

**Problem:** Any exception (invalid cron, bad timezone, etc.) silently returns false. No logging.

**Fix:** Add `_logger.LogWarning(ex, ...)` in the catch block.

---

#### M5: Conformity `RuleMetrics` key lookup uses `rule.Key` — but SQL generates with `rule.Key`

**File:** `ProfilingQueryGeneratorAgent.cs:98`

```csharp
var safeKey = rule.Key.Replace("'", "''");
parts.Add((safeKey, wrapped));
```

**File:** `DataQualityRuleEvaluator.cs:119`

```csharp
profile.RuleMetrics.TryGetValue(rule.Key, out long failCount)
```

**Problem:** The profiling SQL is generated at schedule time (when the `ProfilingQueryGeneratorAgent` reads rules). The `rule.Key` at that moment becomes the JSON key. Later, when evaluating rules, `rule.Key` is read again from ArangoDB. If the rule was re-created between schedule and execution (unlikely but possible), the keys won't match.

**Impact:** Very low — keys are stable in ArangoDB unless the rule is deleted and recreated.

---

### LOW

#### L1: Freshness score hardcoded 28-hour gap

**File:** `RepositoryQualityLoader.cs:487-497`

**Problem:** Assumes daily runs. `@hourly` profiles always score 100. `@weekly` profiles always score 0.

**Fix:** Derive expected gap from the profile's cron schedule.

---

#### L2: Deviation score uses simple percentage — no baseline

**File:** `RepositoryQualityLoader.cs:456-471`

**Problem:** Day-over-day % change. No statistical baseline (e.g., moving average). A 5% change on a volatile table is normal; on a stable table it's anomalous.

**Fix:** Use rolling mean + standard deviation to calculate z-score.

---

#### L3: Stability score = pass rate per run — hides column-level detail

**File:** `RepositoryQualityLoader.cs:438-454`

**Problem:** `passed / totalChecks * 100`. 3 failures on 1 critical column scores the same as 3 failures spread across 3 columns.

**Fix:** Weight by column importance or show per-column breakdown.

---

## 3. Fix Implementation Plan

### Phase A: Evaluator Enhancements (Critical + High)

**Files to modify:**

| File | Changes |
|------|---------|
| `DataQualityRuleEvaluator.cs` | Add Warning tier to all rules. Add `maxPercentage` to completeness. Add `minCardinality` to uniqueness. Fix NullPercentage scale (×100). |
| `DQRuleSuggesterAgent.cs` | Add `maxPercentage` condition to completeness definition. Add `minCardinality` condition to uniqueness definition. |
| `QualityJobService.cs` | Create DQViolation on Warning too (with `Severity="Warning"` instead of `"Info"`). |

**New return contract for evaluator:**
```csharp
public static (string Status, double? MeasuredValue, string? Detail) Evaluate(...)
// Status: "Success" | "Warning" | "Failed" | "Skipped" | "Error"
// MeasuredValue: always in 0-100 scale for percentages, or absolute for counts/days
// Detail: human-readable explanation (e.g., "5.2% nulls, threshold 5%")
```

**Warning thresholds (configurable via conditions):**

| Rule | Condition Key | Default Warning Threshold |
|------|---------------|--------------------------|
| Completeness | `warningPercentage` | `threshold * 2` or `1%` |
| Uniqueness | `warningCardinality` | `0.95` |
| Plausibility | (none) | 10% over bounds |
| Timeliness | (none) | `maxAgeDays * 1.5` |
| Conformity | `warningFailRate` | `5%` |
| Accuracy | (none) | 10% over bounds |

### Phase B: Aggregation Fix (Critical C3)

**Files to modify:**

| File | Changes |
|------|---------|
| `RepositoryQualityLoader.cs` | Replace `AggregateRuleMetrics` raw-snapshot math with `DataQualityRuleEvaluator.Evaluate()` calls. |

### Phase C: Snapshot Resolution Fix (High H3)

**Files to modify:**

| File | Changes |
|------|---------|
| `RepositoryQualityLoader.cs` | Use `ExecutionBatchId` for snapshot→run matching, fall back to time window. |

### Phase D: Cleanup (Medium)

| File | Changes |
|------|---------|
| `QualityJobService.cs:404` | Log exceptions in `IsScheduledToRun` catch block |
| `ProfilingTaskExecutorService.cs` | Mark `[Obsolete]` or remove |
| `ProfilingJob.cs` | Mark `[Obsolete]` or remove |
| `QualityProfileSchedulerService.cs` | Mark `[Obsolete]` or remove |
| `ArangoGraphService.cs:1836` | Tighten `GetColumnsForProfileAsync` to 1..2 hops with edge filters |

---

## 4. Acceptance Criteria

- [ ] Completeness rule returns "Warning" when nulls < 1% (no maxMissing configured)
- [ ] Uniqueness rule returns "Warning" when cardinality ≥ 0.95 but < 0.999
- [ ] `QualityProfileRunVertex.WarningCount` > 0 when rules produce warnings
- [ ] DQViolation created with `Severity="Warning"` on warning (not just failure)
- [ ] `RepositoryQualityLoader` rule aggregation matches evaluator results exactly
- [ ] Snapshot resolution uses `ExecutionBatchId` when available
- [ ] `MeasuredValue` for completeness returns 5.0 (not 0.05) for 5% nulls
- [ ] Build: 0 errors
- [ ] Dead code marked `[Obsolete]` or removed

---

## 5. Risk Assessment

| Risk | Severity | Mitigation |
|------|----------|------------|
| Warning thresholds change existing scores | Medium | Default thresholds are conservative; existing rules without warning conditions behave identically |
| Evaluator return signature change | Low | Add optional `Detail` parameter, don't change existing tuple position |
| Aggregation fix changes UI numbers | Medium | Numbers will be more accurate; existing "inflated" counts will decrease — this is correct behavior |
