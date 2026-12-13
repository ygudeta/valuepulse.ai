using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.GovernanceGraph;

/// <summary>
/// Synthetic metadata for the governance journey on a local slot (no rows exist anywhere): a passenger bookings table
/// in one product, a dashboard and a report on it, a restricted product sharing the table with its own dashboard, and
/// a certified KPI. Everything added carries a factory-demo key or a "(demo)" name, and RemoveAsync deletes it.
/// </summary>
public sealed class GovernanceDemoSeed
{
    private const string TableKey = "factory-demo-bookings";
    private const string KpiKey = "factory-demo-ontime-boarding";
    private const string Asset = "Airline Passenger Bookings (demo)";
    private const string Watchlist = "Border Watchlist (demo)";
    private const string OpsBoard = "Passenger Operations (demo)";
    private const string WatchBoard = "Watchlist Review (demo)";
    private const string Report = "Monthly Boarding (demo)";
    private const string Marker = "factory-test demo seed";
    private static readonly string[] Columns = { "passport_number", "boarded_at", "flight_id" };

    private readonly AppDbContext _db;
    private readonly ArangoGraphService _arango;
    private readonly BoardAccessService _boardAccess;
    public GovernanceDemoSeed(AppDbContext db, ArangoGraphService arango, BoardAccessService boardAccess) { _db = db; _arango = arango; _boardAccess = boardAccess; }

    public async Task<object> AddAsync(long companyId, long userId, long productId, long viewerId, CancellationToken ct)
    {
        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == productId && p.CompanyId == companyId, ct)
            ?? throw new ArgumentException($"Product {productId} was not found.");
        await RemoveAsync(companyId, ct);
        await _db.Entry(product).ReloadAsync(ct);

        // the table hangs under the schema of one of the product's own tables, so its connection and access checks apply
        var assetIds = product.Assets ?? new List<long> { product.Id };
        var assets = await _db.Products.AsNoTracking().Where(p => assetIds.Contains(p.Id) && p.CompanyId == companyId && p.RepositoryId != null).ToListAsync(ct);
        string? schema = null;
        ProductDB? source = null;
        foreach (var a in assets)
        {
            schema = (await _arango.QueryAsync<string>(@"
                FOR id IN [CONCAT('Table/', @k), CONCAT('Schema/', @k), CONCAT('Database/', @k)]
                  LET v = DOCUMENT(id) FILTER v != null LIMIT 1
                  LET s = IS_SAME_COLLECTION('Schema', v) ? v : FIRST(IS_SAME_COLLECTION('Table', v)
                    ? (FOR x IN 1..1 INBOUND v._id HasTable RETURN x) : (FOR x IN 1..1 OUTBOUND v._id HasSchema RETURN x))
                  FILTER s != null RETURN s._id", new Dictionary<string, object> { { "k", a.RepositoryId! } })).FirstOrDefault();
            if (schema != null) { source = a; break; }
        }
        if (schema == null || source == null) throw new ArgumentException("None of the product's assets has a schema to put the demo table in.");

        await _arango.UpsertVertexAsync("Table", TableKey, new TableVertex
        {
            Key = TableKey, Name = Asset, FriendlyName = Asset, Type = "table", TableType = "BASE TABLE", DataBaseName = "",
            FullName = "demo." + TableKey, Comment = Marker, PipelineId = "", PipelineState = "", SchemaHash = "",
            CreatedDate = DateTime.UtcNow, LastUpdatedAt = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow,
        });
        await EdgeAsync("HasTable", schema, "Table/" + TableKey);
        var position = 0;
        foreach (var name in Columns)
        {
            var key = $"{TableKey}-{name}";
            await _arango.UpsertVertexAsync("Column", key, new ColumnVertex
            {
                Key = key, Name = name, DataType = name == "boarded_at" ? "timestamp" : "string", IsNullable = "YES", OrdinalPosition = ++position,
                Description = name == "boarded_at" ? "Boarding time: when the passenger passed the gate." : "Synthetic demo column.",
                CreatedDate = DateTime.UtcNow, LastUpdatedAt = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow,
            });
            await EdgeAsync("HasColumn", "Table/" + TableKey, "Column/" + key);
        }

        ProductDB New(string name, bool restricted) => new()
        {
            CompanyId = companyId, Name = name, Kit = "asset", Status = source.Status, OwnerId = userId, ConnectionId = source.ConnectionId,
            RepositoryId = TableKey, Department = source.Department, Note = Marker,
            Audience = restricted ? "restricted" : null, GeneralAccess = restricted ? "restricted" : "company",
        };
        var bookings = New(Asset, false);
        var watch = New(Watchlist, true);
        _db.Products.AddRange(bookings, watch);
        await _db.SaveChangesAsync(ct);
        if (product.Assets != null) product.Assets = product.Assets.Append(bookings.Id).ToList();

        async Task<string> BoardAsync(string name, long on)
        {
            var board = new BoardVertex
            {
                CompanyId = companyId, Name = name, Created = DateTime.UtcNow,
                Sources = new() { new SourceRecord { ["from"] = "product", ["entity"] = new Dictionary<string, object> { ["id"] = on } } },
            };
            return (await _arango.CreateBoardAsync(board)).Split('/').Last();
        }
        var ops = await BoardAsync(OpsBoard, product.Id);
        await BoardAsync(WatchBoard, watch.Id);
        await _boardAccess.SetAsync(companyId, ops, "view", Marker);

        var file = new WorkIqFileDb { Id = Guid.NewGuid(), CompanyId = companyId, OwnerUserId = userId, Name = Report, Kind = "document" };
        _db.WorkIqFiles.Add(file);
        _db.WorkIqShares.Add(new WorkIqShareDb { Id = Guid.NewGuid(), CompanyId = companyId, FileId = file.Id, UserId = viewerId, Role = "viewer", CreatedBy = userId });
        _db.AssetLinks.Add(new AssetLinkDb { CompanyId = companyId, SourceKind = "product", SourceId = product.Id.ToString(), TargetKind = "workiq_file", TargetId = file.Id.ToString(), How = "dataset", CreatedBy = userId });
        await _db.SaveChangesAsync(ct);

        await _arango.UpsertVertexAsync("TableKpi", KpiKey, new KPIVertex
        {
            Key = KpiKey, TableId = TableKey, Title = "On-time boarding rate", Description = "Share of flights boarded before departure.",
            Sql = "", Expression = "", UsedColumns = new() { "boarded_at" }, Certified = true, CertifiedBy = product.Owner?.Name ?? "Data owner",
            CertifiedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, CreatedDate = DateTime.UtcNow, LastUpdatedAt = DateTime.UtcNow,
            NormalizedSql = "", GeneratedBy = Marker,
        });

        var ontology = await _arango.GetOntologyByProductIdAsync(product.Id.ToString());
        if (ontology != null && ontology.Certification?.Status != "certified")
        {
            ontology.Certification = new OntologyCertification { Status = "certified", CertifiedBy = Marker, CertifiedAt = DateTime.UtcNow };
            await _arango.UpsertVertexAsync("Ontology", ontology.Key, ontology);
        }

        return new
        {
            table = TableKey, asset = bookings.Id, watchlist = watch.Id, dashboard = ops, report = file.Id,
            ontology = ontology == null ? "none to certify" : "certified",
        };
    }

    private async Task EdgeAsync(string collection, string from, string to) =>
        await _arango.QueryAsync<string>("UPSERT { _from: @f, _to: @t } INSERT { _from: @f, _to: @t } UPDATE {} IN @@c RETURN NEW._key",
            new Dictionary<string, object> { { "@c", collection }, { "f", from }, { "t", to } });

    public async Task<object> RemoveAsync(long companyId, CancellationToken ct)
    {
        var products = await _db.Products.Where(p => p.CompanyId == companyId && p.RepositoryId == TableKey && p.Note == Marker).ToListAsync(ct);
        var ids = products.Select(p => p.Id).ToHashSet();
        foreach (var holder in await _db.Products.Where(p => p.CompanyId == companyId && p.Assets != null).ToListAsync(ct))
        {
            if (!holder.Assets!.Any(ids.Contains)) continue;
            holder.Assets = holder.Assets!.Where(a => !ids.Contains(a)).ToList();
        }
        _db.Products.RemoveRange(products);
        foreach (var board in (await _arango.GetBoardsAsync(companyId)).Where(b => b.Name is OpsBoard or WatchBoard && b.Key != null))
        {
            await _boardAccess.SetAsync(companyId, board.Key!, "restricted", Marker);
            await _arango.DeleteBoardAsync(board.Key!);
        }
        var files = await _db.WorkIqFiles.Where(f => f.CompanyId == companyId && f.Name == Report && f.StorageKey == null).ToListAsync(ct);
        var fileIds = files.Select(f => f.Id.ToString()).ToList();
        _db.AssetLinks.RemoveRange(await _db.AssetLinks.Where(l => l.CompanyId == companyId && fileIds.Contains(l.TargetId)).ToListAsync(ct));
        _db.WorkIqFiles.RemoveRange(files);
        await _db.SaveChangesAsync(ct);

        await _arango.QueryAsync<string>(@"FOR e IN HasColumn FILTER e._from == @t REMOVE e IN HasColumn RETURN OLD._key", new() { { "t", "Table/" + TableKey } });
        await _arango.QueryAsync<string>(@"FOR e IN HasTable FILTER e._to == @t REMOVE e IN HasTable RETURN OLD._key", new() { { "t", "Table/" + TableKey } });
        foreach (var (collection, key) in Columns.Select(c => ("Column", $"{TableKey}-{c}")).Append(("Table", TableKey)).Append(("TableKpi", KpiKey)))
            await _arango.QueryAsync<string>("FOR d IN @@c FILTER d._key == @k REMOVE d IN @@c RETURN OLD._key", new() { { "@c", collection }, { "k", key } });
        await _arango.QueryAsync<string>(@"FOR o IN Ontology
            LET c = NOT_NULL(o.Certification, o.certification)
            FILTER NOT_NULL(c.CertifiedBy, c.certifiedBy) == @m
            UPDATE o WITH { Certification: null, certification: null } IN Ontology OPTIONS { keepNull: false } RETURN OLD._key", new() { { "m", Marker } });
        return new { removed = products.Count + files.Count };
    }
}
