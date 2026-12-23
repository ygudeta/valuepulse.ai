using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests.Tests.Hubs;

/// <summary>
/// Every governance save writes the whole per-company document back, so none may run when the current document could not
/// be read (it would be saved over an empty stand-in and wipe the other settings); with a readable store only the saved
/// fields change.
/// </summary>
public class GovernanceSettingsUnreadableTests
{
    private sealed class Store : ArangoGraphService
    {
        public bool Down;
        public int Writes;
        public GovernanceSettingsDoc? Stored;
        public GovernanceSettingsDoc? LastWritten;
        public Store() : base("http://127.0.0.1:1", "none", "u", "p", NullLogger<ArangoGraphService>.Instance) { }
        public override Task CreateCollectionAsync(string collectionName) => Task.CompletedTask;
        public override Task<List<T>> QueryAsync<T>(string aql, Dictionary<string, object> bindVars)
        {
            if (Down) throw new HttpRequestException("store down");
            var list = new List<T>();
            if (Stored is T t) list.Add(t);
            return Task.FromResult(list);
        }
        public override Task<string> UpsertVertexAsync<T>(string collectionName, string key, T document)
        {
            Writes++;
            LastWritten = document as GovernanceSettingsDoc;
            return Task.FromResult(key);
        }
    }

    private static GovernanceSettingsService Service(Store s) => new(s, NullLogger<GovernanceSettingsService>.Instance);

    private static GovernanceSettingsDoc Full(long company) => new()
    {
        CompanyId = company,
        AccessDefault = "open",
        CertifiedSourcesMode = "on",
        EntraTenantIds = new List<string> { "tenant-a" },
        GoogleDomains = new List<string> { "example.test" },
        AutoJoin = true,
        MfaPolicy = "admins",
        MfaGraceDays = 5,
        MfaSince = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        Directory = new EntraDirectoryState { LastError = "keep-entra" },
        GoogleDirectory = new GoogleDirectoryState { LastError = "keep-google" },
    };

    [Fact]
    public async Task EverySave_WhenTheSettingsCantBeRead_ThrowsAndWritesNothing()
    {
        var store = new Store { Down = true };
        var gs = Service(store);
        var ran = false;
        await Assert.ThrowsAsync<GovernanceSettingsUnavailableException>(() => gs.SaveAsync(988001, "closed", "a"));
        await Assert.ThrowsAsync<GovernanceSettingsUnavailableException>(() => gs.SaveSignInAsync(988001, new() { "t" }, new() { "d.test" }, true, "a"));
        await Assert.ThrowsAsync<GovernanceSettingsUnavailableException>(() => gs.SaveDirectoryAsync(988001, _ => ran = true, "a"));
        await Assert.ThrowsAsync<GovernanceSettingsUnavailableException>(() => gs.SaveGoogleDirectoryAsync(988001, _ => ran = true, "a"));
        await Assert.ThrowsAsync<GovernanceSettingsUnavailableException>(() => gs.SaveMfaAsync(988001, "everyone", 7, "a"));
        await Assert.ThrowsAsync<GovernanceSettingsUnavailableException>(() => gs.SaveCertifiedSourcesAsync(988001, "on", "a"));
        Assert.Equal(0, store.Writes);
        Assert.False(ran);
    }

    [Fact]
    public void Filter_Answers503_ForTheRefusal_AndLeavesOtherErrorsAlone()
    {
        var filter = new GovernanceSettingsUnavailableFilterAttribute();
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        var actionCtx = new Microsoft.AspNetCore.Mvc.ActionContext(http, new Microsoft.AspNetCore.Routing.RouteData(), new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor());
        var ctx = new Microsoft.AspNetCore.Mvc.Filters.ExceptionContext(actionCtx, new List<Microsoft.AspNetCore.Mvc.Filters.IFilterMetadata>())
        { Exception = new GovernanceSettingsUnavailableException(1) };
        filter.OnException(ctx);
        Assert.True(ctx.ExceptionHandled);
        var res = Assert.IsType<Microsoft.AspNetCore.Mvc.ObjectResult>(ctx.Result);
        Assert.Equal(503, res.StatusCode);
        Assert.Contains("Nothing was changed; please try again.", res.Value!.ToString());

        var other = new Microsoft.AspNetCore.Mvc.Filters.ExceptionContext(actionCtx, new List<Microsoft.AspNetCore.Mvc.Filters.IFilterMetadata>())
        { Exception = new InvalidOperationException() };
        filter.OnException(other);
        Assert.False(other.ExceptionHandled);
    }

    [Fact]
    public async Task EverySave_WhenReadable_ChangesOnlyItsOwnFields()
    {
        var store = new Store { Stored = Full(988002) };
        var gs = Service(store);

        var d = await gs.SaveAsync(988002, "closed", "a");
        Assert.Equal("closed", d.AccessDefault);
        Assert.Equal("on", d.CertifiedSourcesMode);
        Assert.Equal(new[] { "tenant-a" }, d.EntraTenantIds);
        Assert.Equal("admins", d.MfaPolicy);

        d = await gs.SaveSignInAsync(988002, new() { "tenant-b" }, new() { "other.test" }, false, "a");
        Assert.Equal(new[] { "tenant-b" }, d.EntraTenantIds);
        Assert.Equal("on", d.CertifiedSourcesMode);
        Assert.Equal("admins", d.MfaPolicy);
        Assert.Equal("keep-entra", d.Directory!.LastError);

        d = await gs.SaveDirectoryAsync(988002, x => x.LastError = "new-entra", "a");
        Assert.Equal("new-entra", d.Directory!.LastError);
        Assert.Equal("keep-google", d.GoogleDirectory!.LastError);
        Assert.Equal(new[] { "tenant-b" }, d.EntraTenantIds);

        d = await gs.SaveGoogleDirectoryAsync(988002, x => x.LastError = "new-google", "a");
        Assert.Equal("new-google", d.GoogleDirectory!.LastError);
        Assert.Equal("new-entra", d.Directory!.LastError);

        d = await gs.SaveMfaAsync(988002, "everyone", 3, "a");
        Assert.Equal("everyone", d.MfaPolicy);
        Assert.Equal("on", d.CertifiedSourcesMode);
        Assert.Equal("closed", d.AccessDefault);
        Assert.Equal(5, store.Writes);
    }
}
