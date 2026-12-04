using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ArangoDBNetStandard;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{

    public interface ISemanticViewRepository
    {
        Task<SemanticViewVertex> SaveViewAsync(SemanticViewVertex view);
        Task<SemanticViewVertex> GetLatestViewForTableAsync(string tableId);

        // Added for Search Indexing
        Task<IEnumerable<SemanticViewVertex>> GetAllLatestViewsAsync();

        /// <summary>Stores (replaces) the pending Ossie draft on a view; the live semantics are not touched.</summary>
        Task SaveDraftAsync(string viewKey, SemanticViewDraft draft);

        /// <summary>Removes the pending draft.</summary>
        Task DiscardDraftAsync(string viewKey);

        /// <summary>
        /// Certifies: replaces the live semantics with the draft's, records who certified and when, and clears the
        /// draft, in one update. Returns the updated view.
        /// </summary>
        Task<SemanticViewVertex> ApplyDraftAsync(string viewKey, SemanticViewDraft draft, long? certifiedBy, string? certifiedByName, System.DateTime certifiedAt);
    }

    public class ArangoSemanticViewRepository : ISemanticViewRepository
    {
        private readonly ArangoDBClient _client;

        public ArangoSemanticViewRepository(ArangoGraphService arangoService)
        {
            _client = arangoService._client; // Access the underlying client
        }

        public async Task<SemanticViewVertex> SaveViewAsync(SemanticViewVertex view)
        {
            var tableKey = NormalizeTableId(view.TableId);
            view.TableId = tableKey;
            view.Key = tableKey;
            view.Version = 1;

            string upsertViewQuery = @"
            UPSERT { _key: @key }
                INSERT @view
                UPDATE @view
            IN SemanticView
            RETURN NEW";

            var viewCursor = await _client.Cursor.PostCursorAsync<SemanticViewVertex>(upsertViewQuery, new Dictionary<string, object>
            {
                ["key"] = tableKey,
                ["view"] = view
            });

            var savedView = viewCursor.Result.FirstOrDefault();
            NormalizeViewTableId(savedView);

            string upsertEdgeQuery = @"
            UPSERT { _from: @fromId, _to: @toId }
                INSERT { _from: @fromId, _to: @toId }
                UPDATE { }
            IN DESCRIBES";

            await _client.Cursor.PostCursorAsync<object>(upsertEdgeQuery, new Dictionary<string, object>
            {
                ["fromId"] = savedView?.Id ?? $"SemanticView/{tableKey}",
                ["toId"] = ToGraphTableId(tableKey)
            });

            return savedView;
        }

        public async Task<SemanticViewVertex> GetLatestViewForTableAsync(string tableId)
        {
            var normalizedTableId = NormalizeTableId(tableId);

            string directLookupQuery = @"
            RETURN DOCUMENT(CONCAT('SemanticView/', @tableId))";

            var directLookupCursor = await _client.Cursor.PostCursorAsync<SemanticViewVertex>(directLookupQuery, new Dictionary<string, object>
            {
                ["tableId"] = normalizedTableId
            });

            var directView = directLookupCursor.Result.FirstOrDefault();
            if (directView != null)
            {
                NormalizeViewTableId(directView);
                return directView;
            }

            string legacyQuery = @"
            FOR view IN SemanticView
                LET rawTableId = IS_NULL(view.TableId) ? view.tableId : view.TableId
                LET normalizedViewTableId = STARTS_WITH(rawTableId, 'Table/') ? SUBSTRING(rawTableId, 6) : rawTableId
                FILTER normalizedViewTableId == @tableId
                SORT view.Version DESC, view.createdDate DESC
                LIMIT 1
                RETURN view";

            var cursor = await _client.Cursor.PostCursorAsync<SemanticViewVertex>(legacyQuery, new Dictionary<string, object>
            {
                ["tableId"] = normalizedTableId
            });
            var view = cursor.Result.FirstOrDefault();
            NormalizeViewTableId(view);
            return view;
        }

        /// <summary>
        /// Retrieves the latest semantic view version for ALL tables.
        /// Used by the Search Indexer to bulk index metrics and dimensions.
        /// </summary>
        public async Task<IEnumerable<SemanticViewVertex>> GetAllLatestViewsAsync()
        {
            string query = @"
            FOR v IN SemanticView
                LET rawTableId = IS_NULL(v.TableId) ? v.tableId : v.TableId
                LET normalizedTableId = STARTS_WITH(rawTableId, 'Table/') ? SUBSTRING(rawTableId, 6) : rawTableId
                SORT normalizedTableId, v._key == normalizedTableId DESC, v.Version DESC, v.createdDate DESC
                COLLECT tableId = normalizedTableId INTO groups = v
                RETURN groups[0]";

            // Execute without bind vars as we want everything
            var cursor = await _client.Cursor.PostCursorAsync<SemanticViewVertex>(query, null);
            var results = cursor.Result.ToList();
            foreach (var view in results)
            {
                NormalizeViewTableId(view);
            }
            return results;
        }

        public async Task SaveDraftAsync(string viewKey, SemanticViewDraft draft)
        {
            // mergeObjects:false so a new draft replaces the old one instead of merging into it
            const string q = @"
            UPDATE { _key: @key } WITH { draft: @draft } IN SemanticView OPTIONS { mergeObjects: false }
            RETURN NEW._key";
            await _client.Cursor.PostCursorAsync<string>(q, new Dictionary<string, object> { ["key"] = viewKey, ["draft"] = draft });
        }

        public async Task DiscardDraftAsync(string viewKey)
        {
            const string q = @"
            UPDATE { _key: @key } WITH { draft: null } IN SemanticView OPTIONS { keepNull: false }
            RETURN NEW._key";
            await _client.Cursor.PostCursorAsync<string>(q, new Dictionary<string, object> { ["key"] = viewKey });
        }

        public async Task<SemanticViewVertex> ApplyDraftAsync(string viewKey, SemanticViewDraft draft, System.Nullable<long> certifiedBy, string certifiedByName, System.DateTime certifiedAt)
        {
            // property names as the serializer stores them (camelCase); null values are left out of the patch
            var patch = new Dictionary<string, object>
            {
                ["measures"] = draft.Measures ?? new List<Measure>(),
                ["dimensions"] = draft.Dimensions ?? new List<Dimension>(),
                ["relationships"] = draft.Relationships ?? new List<Relationship>(),
                ["uniqueKey"] = draft.UniqueKey ?? new List<string>(),
                ["certifiedAt"] = certifiedAt,
            };
            if (draft.Description != null) patch["description"] = draft.Description;
            if (draft.RowGranularity != null) patch["rowGranularity"] = draft.RowGranularity;
            if (draft.Kpis != null) patch["kpis"] = draft.Kpis;
            if (draft.SampleQueries != null) patch["sampleQueries"] = draft.SampleQueries;
            if (certifiedBy != null) patch["certifiedBy"] = certifiedBy.Value;
            if (!string.IsNullOrWhiteSpace(certifiedByName)) patch["certifiedByName"] = certifiedByName;

            // ossie: replaced whole (or removed when the draft has none); draft: removed
            const string q = @"
            LET doc = DOCUMENT(CONCAT('SemanticView/', @key))
            FILTER doc != null
            UPDATE doc WITH MERGE(@patch, { draft: null, ossie: @hasOssie ? @ossie : null }) IN SemanticView OPTIONS { keepNull: false, mergeObjects: false }
            RETURN NEW";
            var cursor = await _client.Cursor.PostCursorAsync<SemanticViewVertex>(q, new Dictionary<string, object>
            {
                ["key"] = viewKey,
                ["patch"] = patch,
                ["ossie"] = (object)draft.Ossie ?? new Dictionary<string, object>(),
                ["hasOssie"] = draft.Ossie != null,
            });
            var saved = cursor.Result.FirstOrDefault();
            NormalizeViewTableId(saved);
            return saved;
        }

        private static string NormalizeTableId(string tableId)
        {
            if (string.IsNullOrWhiteSpace(tableId)) return tableId;
            return tableId.StartsWith("Table/") ? tableId.Substring("Table/".Length) : tableId;
        }

        private static string ToGraphTableId(string tableId)
        {
            var normalizedTableId = NormalizeTableId(tableId);
            return string.IsNullOrWhiteSpace(normalizedTableId) ? normalizedTableId : $"Table/{normalizedTableId}";
        }

        private static void NormalizeViewTableId(SemanticViewVertex view)
        {
            if (view == null) return;
            view.TableId = NormalizeTableId(view.TableId);
        }
    }
}