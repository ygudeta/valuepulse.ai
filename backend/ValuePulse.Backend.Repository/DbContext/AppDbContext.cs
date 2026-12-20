using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ValuePulse.Backend.Connectors.Search;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.API.Workflow;
using ValuePulse.Backend.Models.DB;


namespace ValuePulse.Backend.Repository
{

    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options)
            : base(options)
        {
        }

        /// <summary>Raised with the account id of an AI agent paused by <see cref="SaveChangesAsync(bool, CancellationToken)"/>.</summary>
        public static event Action<long>? AgentPaused;

        /// <summary>
        /// Deactivating or removing a person, by whatever route, pauses the AI agents they are responsible for. The pause
        /// stays until someone assigns an active person and resumes the agent.
        /// </summary>
        public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            var paused = new List<long>();
            var stopped = ChangeTracker.Entries<UserDB>()
                .Where(e => e.Entity.Kind != "service" && (e.State == EntityState.Deleted
                    || (e.State == EntityState.Modified && e.Property(u => u.Status).IsModified
                        && !string.Equals(e.Entity.Status, "active", StringComparison.OrdinalIgnoreCase))))
                .Select(e => e.Entity.Id).ToList();
            if (stopped.Count > 0)
            {
                var owned = await ServicePrincipals.AsNoTracking()
                    .Where(p => p.OwnerUserId != null && stopped.Contains(p.OwnerUserId.Value)).Select(p => p.UserId).ToListAsync(cancellationToken);
                var agents = await Users.Where(u => owned.Contains(u.Id) && u.Kind == "service" && u.Status == "active"
                    && u.Name.ToLower().EndsWith("(ai agent)")).ToListAsync(cancellationToken);
                foreach (var agent in agents)
                {
                    agent.Status = "owner_inactive";
                    paused.Add(agent.Id);
                    // the pause is audited like one made by hand; the person is left empty because the system did it
                    AccessEvents.Add(new AccessEventDb
                    {
                        CompanyId = agent.CompanyId, ResourceKind = "serviceprincipal", ResourceId = agent.Id.ToString(),
                        Action = "agent.pause", Allowed = true, AtUtc = DateTime.UtcNow, Via = "responsible person inactive",
                    });
                }
            }
            var written = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            foreach (var id in paused) AgentPaused?.Invoke(id);
            return written;
        }
        public DbSet<ExplorerDb> Explorers { get; set; }
        public DbSet<ProductDB> Products { get; set; }
        public DbSet<ConnectionDB> Connections { get; set; }
        public DbSet<UserDB> Users { get; set; }
        public DbSet<UserExternalLoginDB> UserExternalLogins { get; set; }
        public DbSet<RoleDB> Roles { get; set; }
        public DbSet<CompanyDB> Companies { get; set; }
        public DbSet<DepartmentDB> Departments { get; set; }
        public DbSet<DepartmentGroupDb> DepartmentGroups { get; set; }
        public DbSet<BOCompany> BOCompanies { get; set; }
        public DbSet<BillingPlanDb> BillingPlans { get; set; }
        public DbSet<TenantBillingDb> TenantBilling { get; set; }
        public DbSet<UsageStatementDb> UsageStatements { get; set; }
        public DbSet<SupportAccessGrantDb> SupportAccessGrants { get; set; }
        public DbSet<BOAdmin> BOAdmins { get; set; }
        public DbSet<WorkflowDB> Workflows { get; set; }
        public DbSet<JobExecution> JobExecutions { get; set; }

        public DbSet<ResourceGrantDb> ResourceGrants { get; set; }
        public DbSet<ResourceGrantPermissionDb> ResourceGrantPermissions { get; set; }
        public DbSet<ResourceGrantPrincipalDb> ResourceGrantPrincipals { get; set; }
        public DbSet<AccessLevelDb> AccessLevels { get; set; }
        public DbSet<AccessEventDb> AccessEvents { get; set; }
        public DbSet<UserMfaDB> UserMfa { get; set; }
        public DbSet<ServicePrincipalDB> ServicePrincipals { get; set; }
        public DbSet<ServicePrincipalSecretDB> ServicePrincipalSecrets { get; set; }
        public DbSet<ApprovalRequestDb> ApprovalRequests { get; set; }
        public DbSet<ApprovalEventDb> ApprovalEvents { get; set; }
        public DbSet<AgentVoiceProfileDB> AgentVoiceProfiles { get; set; }
        public DbSet<DataProtectionKeyDB> DataProtectionKeys { get; set; }
        public DbSet<AgentProfileDb> AgentProfiles { get; set; }
        public DbSet<AgentEventDb> AgentEvents { get; set; }
        public DbSet<AgentRunStepDb> AgentRunSteps { get; set; }
        public DbSet<AgentPracticeCaseDb> AgentPracticeCases { get; set; }
        public DbSet<AgentPracticeRunDb> AgentPracticeRuns { get; set; }
        public DbSet<AgentPracticeResultDb> AgentPracticeResults { get; set; }

        public DbSet<AiProviderConfigurationDb> AiProviderConfigurations { get; set; }
        public DbSet<WorkIqStorageSettingsDb> WorkIqStorageSettings { get; set; }
        public DbSet<WorkIqFileDb> WorkIqFiles { get; set; }
        public DbSet<WorkIqShareDb> WorkIqShares { get; set; }
        public DbSet<WorkIqAccessRequestDb> WorkIqAccessRequests { get; set; }
        public DbSet<WorkIqCommentDb> WorkIqComments { get; set; }
        public DbSet<WorkIqFileVersionDb> WorkIqFileVersions { get; set; }
        public DbSet<WorkIqUserFileDb> WorkIqUserFiles { get; set; }
        public DbSet<WorkIqLabelDb> WorkIqLabels { get; set; }
        public DbSet<WorkIqFileLabelDb> WorkIqFileLabels { get; set; }
        public DbSet<WorkIqDeviceDb> WorkIqDevices { get; set; }
        public DbSet<WorkIqTemplateDb> WorkIqTemplates { get; set; }
        public DbSet<AssetLinkDb> AssetLinks { get; set; }
        public DbSet<SchemaSnapshotDb> SchemaSnapshots { get; set; }
        public DbSet<SchemaChangeDb> SchemaChanges { get; set; }
        public DbSet<SchemaRefreshDb> SchemaRefreshes { get; set; }
        public DbSet<DataMonitorDb> DataMonitors { get; set; }
        public DbSet<DataMonitorCheckDb> DataMonitorChecks { get; set; }
        public DbSet<DataMonitorIncidentDb> DataMonitorIncidents { get; set; }
        public DbSet<WriteBackDb> WriteBacks { get; set; }
        public DbSet<WikiSpaceDb> WikiSpaces { get; set; }
        public DbSet<WikiSpaceMemberDb> WikiSpaceMembers { get; set; }
        public DbSet<WikiPageDb> WikiPages { get; set; }
        public DbSet<WikiPageVersionDb> WikiPageVersions { get; set; }
        public DbSet<WikiPageDraftDb> WikiPageDrafts { get; set; }
        public DbSet<WikiPageEditorDb> WikiPageEditors { get; set; }
        public DbSet<WikiCommentDb> WikiComments { get; set; }
        public DbSet<WikiCommentReactionDb> WikiCommentReactions { get; set; }
        public DbSet<WikiFollowDb> WikiFollows { get; set; }
        public DbSet<WikiNotificationDb> WikiNotifications { get; set; }
        public DbSet<WikiPagePinDb> WikiPagePins { get; set; }
        public DbSet<WikiSpaceTemplateDb> WikiSpaceTemplates { get; set; }
        public DbSet<WikiSuggestionDb> WikiSuggestions { get; set; }
        public DbSet<WikiSuggestionChangeDb> WikiSuggestionChanges { get; set; }
        public DbSet<ImportRunDb> ImportRuns { get; set; }
        public DbSet<ImportRunItemDb> ImportRunItems { get; set; }
        public DbSet<AgentMemoryDb> AgentMemories { get; set; }
        public DbSet<AgentMemoryReadDb> AgentMemoryReads { get; set; }
        public DbSet<CodeMapDb> CodeMaps { get; set; }
        public DbSet<CodeMapAccessDb> CodeMapAccess { get; set; }
        public DbSet<CodeMapPageDb> CodeMapPages { get; set; }
        public DbSet<CodeMapRefreshDb> CodeMapRefreshes { get; set; }
        public DbSet<AiComponentModelSelectionDb> AiComponentModelSelections { get; set; }
        public DbSet<AiUsageRecordDb> AiUsageRecords { get; set; }
        public DbSet<AgentBudgetDb> AgentBudgets { get; set; }
        public DbSet<UserConnectorDB> UserConnectors { get; set; }
        public DbSet<CollabMeetingDb> CollabMeetings { get; set; }
        public DbSet<CollabMailboxDb> CollabMailboxes { get; set; }
        public DbSet<CollabSnoozeDb> CollabSnoozes { get; set; }
        public DbSet<CollabChannelDb> CollabChannels { get; set; }
        public DbSet<CollabChannelMemberDb> CollabChannelMembers { get; set; }
        public DbSet<CollabMessageDb> CollabMessages { get; set; }
        public DbSet<CollabHuddleDb> CollabHuddles { get; set; }
        public DbSet<CollabReactionDb> CollabReactions { get; set; }
        public DbSet<CollabRecordingDb> CollabRecordings { get; set; }
        public DbSet<CollabRecordingCommentDb> CollabRecordingComments { get; set; }
        public DbSet<CollabRecordingViewDb> CollabRecordingViews { get; set; }
        public DbSet<CollabRecordingTrimDb> CollabRecordingTrims { get; set; }
        public DbSet<CollabRecordingClipDb> CollabRecordingClips { get; set; }
        public DbSet<CollabRecordingTrimSummaryDb> CollabRecordingTrimSummaries { get; set; }
        public DbSet<CollabCompanionKeyDb> CollabCompanionKeys { get; set; }
        public DbSet<CollabFollowUpDb> CollabFollowUps { get; set; }
        public DbSet<CollabScheduledMessageDb> CollabScheduledMessages { get; set; }
        public DbSet<CollabDraftDb> CollabDrafts { get; set; }
        public DbSet<CollabFocusDb> CollabFocus { get; set; }
        public DbSet<CollabChannelLevelDb> CollabChannelLevels { get; set; }
        public DbSet<CollabStarDb> CollabStars { get; set; }
        public DbSet<CollabSectionDb> CollabSections { get; set; }
        public DbSet<CollabSectionItemDb> CollabSectionItems { get; set; }
        public DbSet<CollabWorkingHoursDb> CollabWorkingHours { get; set; }
        public DbSet<CollabPollDb> CollabPolls { get; set; }
        public DbSet<CollabPollSlotDb> CollabPollSlots { get; set; }
        public DbSet<CollabPollVoteDb> CollabPollVotes { get; set; }

        public DbSet<EmailSubmission> EmailSubmissions { get; set; }

        public DbSet<WorkProjectDb> WorkProjects { get; set; }
        public DbSet<WorkItemDb> WorkItems { get; set; }
        public DbSet<WorkItemLinkDb> WorkItemLinks { get; set; }
        public DbSet<WorkItemCommentDb> WorkItemComments { get; set; }
        public DbSet<WorkItemEventDb> WorkItemEvents { get; set; }
        public DbSet<VaultSecretDb> VaultSecrets { get; set; }
        public DbSet<VaultGrantDb> VaultGrants { get; set; }
        public DbSet<VaultRequestDb> VaultRequests { get; set; }
        public DbSet<WorkItemBlockDb> WorkItemBlocks { get; set; }
        public DbSet<WorkItemEpicDb> WorkItemEpics { get; set; }
        public DbSet<WorkFollowDb> WorkFollows { get; set; }
        public DbSet<WorkNotificationDb> WorkNotifications { get; set; }
        public DbSet<WorkReactionDb> WorkReactions { get; set; }
        public DbSet<WorkChangeDb> WorkChanges { get; set; }
        public DbSet<NotificationDb> Notifications { get; set; }
        public DbSet<NotificationPreferenceDb> NotificationPreferences { get; set; }
        public DbSet<WorkItemScheduleDb> WorkItemSchedules { get; set; }
        public DbSet<WorkDependencyDb> WorkDependencies { get; set; }
        public DbSet<WorkItemProjectDb> WorkItemProjects { get; set; }
        public DbSet<WorkItemSourceDb> WorkItemSources { get; set; }
        public DbSet<WorkProjectSprintsDb> WorkProjectSprints { get; set; }
        public DbSet<WorkSprintDb> WorkSprints { get; set; }
        public DbSet<WorkSprintItemDb> WorkSprintItems { get; set; }
        public DbSet<WorkBacklogRankDb> WorkBacklogRanks { get; set; }
        public DbSet<WorkItemPointsDb> WorkItemPoints { get; set; }
        public DbSet<WorkReleaseDb> WorkReleases { get; set; }
        public DbSet<WorkReleaseItemDb> WorkReleaseItems { get; set; }
        public DbSet<WorkReleaseNotesDb> WorkReleaseNotes { get; set; }

        public DbSet<CeremonyDb> CollabCeremonies { get; set; }
        public DbSet<CeremonyItemDb> CeremonyItems { get; set; }
        public DbSet<AgentLessonDb> AgentLessons { get; set; }
        public DbSet<ExplorerSavedSetDb> ExplorerSavedSets { get; set; }
        public DbSet<ExplorerSavedSetShareDb> ExplorerSavedSetShares { get; set; }
        public DbSet<SourceDetailDb> SourceDetails { get; set; }
        public DbSet<SourceSyncRunDb> SourceSyncRuns { get; set; }
        public DbSet<SourceSyncSettingDb> SourceSyncSettings { get; set; }
        public DbSet<SourceDetailAcceptDb> SourceDetailAccepts { get; set; }
        public DbSet<ProjectImportDb> ProjectImports { get; set; }
        public DbSet<ProjectImportItemDb> ProjectImportItems { get; set; }
        public DbSet<AppDb> Apps { get; set; }
        public DbSet<AppVersionDb> AppVersions { get; set; }
        public DbSet<AppShareDb> AppShares { get; set; }
        public DbSet<OntologyBranchDb> OntologyBranches { get; set; }
        public DbSet<OntologyVersionDb> OntologyVersions { get; set; }
        public DbSet<SharedObjectLinkDb> SharedObjectLinks { get; set; }





        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<ExplorerSavedSetDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.Property(x => x.EntityId).IsRequired().HasMaxLength(200);
                e.Property(x => x.Name).IsRequired().HasMaxLength(200);
                e.Property(x => x.Mode).IsRequired().HasMaxLength(16);
                e.HasIndex(x => new { x.CompanyId, x.ProductId, x.CreatedById });
            });
            modelBuilder.Entity<OntologyBranchDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.Property(x => x.Name).IsRequired().HasMaxLength(200);
                e.Property(x => x.Status).IsRequired().HasMaxLength(16);
                e.HasIndex(x => new { x.CompanyId, x.ProductId, x.Status });
            });
            modelBuilder.Entity<SharedObjectLinkDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.Property(x => x.Name).IsRequired().HasMaxLength(200);
                e.HasIndex(x => new { x.CompanyId, x.Name });
            });
            modelBuilder.Entity<OntologyVersionDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.Property(x => x.Kind).IsRequired().HasMaxLength(16);
                e.HasIndex(x => new { x.ProductId, x.Version }).IsUnique();
            });
            modelBuilder.Entity<AppDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.Property(x => x.EntityId).IsRequired().HasMaxLength(200);
                e.Property(x => x.Name).IsRequired().HasMaxLength(200);
                e.HasIndex(x => new { x.CompanyId, x.ProductId });
            });
            modelBuilder.Entity<AppVersionDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.Property(x => x.Name).IsRequired().HasMaxLength(200);
                e.HasOne<AppDb>().WithMany().HasForeignKey(x => x.AppId).OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(x => new { x.AppId, x.Number }).IsUnique();
            });
            modelBuilder.Entity<AppShareDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.HasOne<AppDb>().WithMany().HasForeignKey(x => x.AppId).OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(x => new { x.AppId, x.UserId }).IsUnique();
                e.HasIndex(x => x.UserId);
            });
            modelBuilder.Entity<ExplorerSavedSetShareDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.HasOne<ExplorerSavedSetDb>().WithMany().HasForeignKey(x => x.SavedSetId).OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(x => new { x.SavedSetId, x.UserId }).IsUnique();
                e.HasIndex(x => x.UserId);
            });

            modelBuilder.Entity<ProjectImportDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.HasIndex(x => new { x.ConnectionId, x.Name }).IsUnique();
            });
            modelBuilder.Entity<ProjectImportItemDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.HasOne<ProjectImportDb>().WithMany().HasForeignKey(x => x.ImportId).OnDelete(DeleteBehavior.Cascade);
                e.HasIndex(x => new { x.ImportId, x.TableKey, x.ColumnKey, x.Kind, x.Name }).IsUnique();
                e.HasIndex(x => x.TableKey);
            });

            modelBuilder.Entity<SourceDetailDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.HasIndex(x => new { x.ConnectionId, x.TableKey, x.ColumnKey, x.Kind, x.Name, x.ValueHash }).IsUnique();
                e.HasIndex(x => new { x.CompanyId, x.Kind, x.Name });
            });
            modelBuilder.Entity<SourceSyncRunDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.HasIndex(x => new { x.ConnectionId, x.StartedAt });
            });
            modelBuilder.Entity<SourceSyncSettingDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.HasIndex(x => x.ConnectionId).IsUnique();
            });
            modelBuilder.Entity<SourceDetailAcceptDb>(e =>
            {
                e.HasKey(x => x.Id);
                e.HasIndex(x => x.DetailId);
            });

            var jsonOptions = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = false,
                AllowTrailingCommas = true,
                PropertyNameCaseInsensitive = true
            };

            // --- USER CONFIG ---
            modelBuilder.Entity<UserDB>(entity =>
            {
                entity.HasKey(u => u.Id);
                entity.Property(u => u.Name).IsRequired().HasMaxLength(100);
                entity.Property(u => u.Email).IsRequired().HasMaxLength(200);
                entity.Property(u => u.CreatedDate).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.HasMany(u => u.ExternalLogins)
                    .WithOne(e => e.User!)
                    .HasForeignKey(e => e.UserId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<UserExternalLoginDB>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Provider).IsRequired().HasMaxLength(32);
                entity.Property(e => e.ProviderKey).IsRequired().HasMaxLength(256);
                entity.Property(e => e.CreatedDate).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.HasIndex(e => new { e.Provider, e.ProviderKey }).IsUnique();
            });

            // --- ROLE CONFIG ---
            modelBuilder.Entity<RoleDB>().Property(e => e.Scopes)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, jsonOptions),
                    v => JsonSerializer.Deserialize<Dictionary<string, List<string>>>(v, jsonOptions))
                .HasColumnType("jsonb");

            // --- CONNECTION CONFIG ---
            modelBuilder.Entity<ConnectionDB>().Property(e => e.Resource)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, jsonOptions),
                    v => JsonSerializer.Deserialize<ResourceDetailPost>(v, jsonOptions))
                .HasColumnType("jsonb");

            // credentials are stored with their secrets encrypted (ConnectionSecretCipher); code sees plain values
            modelBuilder.Entity<ConnectionDB>().Property(e => e.Auth)
                .HasConversion(
                    v => JsonSerializer.Serialize(ConnectionSecretCipher.Seal(v), jsonOptions),
                    v => ConnectionSecretCipher.Open(JsonSerializer.Deserialize<ConnectionFullAuth>(v, jsonOptions)))
                .HasColumnType("jsonb");

            modelBuilder.Entity<WorkIqStorageSettingsDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.CompanyId).IsUnique();
                entity.Property(e => e.Settings)
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<Dictionary<string, string?>>(v, jsonOptions) ?? new Dictionary<string, string?>())
                    .HasColumnType("jsonb");
            });
            modelBuilder.Entity<CollabSnoozeDb>(e => { e.HasIndex(x => new { x.DoneAt, x.Until }); });
            modelBuilder.Entity<CollabMeetingDb>().HasIndex(x => x.SeriesId);
            modelBuilder.Entity<CollabMailboxDb>(e => { e.HasIndex(x => x.Address).IsUnique(); e.HasIndex(x => new { x.CompanyId, x.UserId }).IsUnique(); });
            modelBuilder.Entity<CollabChannelDb>(e => { e.HasIndex(x => new { x.CompanyId, x.Kind }); e.HasIndex(x => x.MeetingId); });
            modelBuilder.Entity<CollabChannelMemberDb>(e => { e.HasIndex(x => new { x.ChannelId, x.UserId }).IsUnique(); e.HasIndex(x => x.UserId); });
            modelBuilder.Entity<CollabHuddleDb>(e =>
            {
                e.HasIndex(x => x.ChannelId).IsUnique().HasFilter("\"EndedAt\" IS NULL"); // one active huddle per conversation
                e.HasIndex(x => x.Room).IsUnique();
                e.Property(x => x.People)
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<List<CollabHuddlePerson>>(v, jsonOptions) ?? new List<CollabHuddlePerson>(),
                        new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<CollabHuddlePerson>>(
                            (a, b) => JsonSerializer.Serialize(a, jsonOptions) == JsonSerializer.Serialize(b, jsonOptions),
                            v => JsonSerializer.Serialize(v, jsonOptions).GetHashCode(),
                            v => JsonSerializer.Deserialize<List<CollabHuddlePerson>>(JsonSerializer.Serialize(v, jsonOptions), jsonOptions)!))
                    .HasColumnType("jsonb");
            });
            modelBuilder.Entity<CollabMessageDb>(e => { e.HasIndex(x => new { x.ChannelId, x.Id }); e.HasIndex(x => x.ParentId); });
            modelBuilder.Entity<CollabReactionDb>(e => { e.HasIndex(x => new { x.MessageId, x.UserId, x.Emoji }).IsUnique(); });
            modelBuilder.Entity<CollabRecordingDb>(e => { e.HasIndex(x => new { x.CompanyId, x.UserId, x.StartedAt }); });
            modelBuilder.Entity<CollabRecordingCommentDb>(e => { e.HasIndex(x => new { x.RecordingId, x.AtSeconds }); });
            modelBuilder.Entity<CollabRecordingViewDb>(e => { e.HasIndex(x => new { x.RecordingId, x.UserId }).IsUnique(); });
            modelBuilder.Entity<CollabRecordingTrimDb>(e => { e.HasIndex(x => new { x.RecordingId, x.UndoneAt }); });
            modelBuilder.Entity<CollabRecordingClipDb>(e => { e.HasIndex(x => x.RecordingId); });
            modelBuilder.Entity<CollabRecordingTrimSummaryDb>(e => { e.HasKey(x => x.RecordingId); });
            modelBuilder.Entity<CollabCompanionKeyDb>(e => { e.HasIndex(x => x.KeyHash).IsUnique(); });
            modelBuilder.Entity<CollabFollowUpDb>(e => { e.HasIndex(x => new { x.UserId, x.Status }); e.HasIndex(x => new { x.UserId, x.MessageId, x.Kind }); });
            modelBuilder.Entity<CollabScheduledMessageDb>(e => { e.HasIndex(x => new { x.UserId, x.Status }); e.HasIndex(x => new { x.Status, x.SendAt }); });
            modelBuilder.Entity<CollabDraftDb>(e => { e.HasIndex(x => new { x.UserId, x.ChannelId }).IsUnique(); });
            modelBuilder.Entity<CollabFocusDb>(e => { e.HasIndex(x => x.UserId).IsUnique(); });
            modelBuilder.Entity<CollabChannelLevelDb>(e => { e.HasIndex(x => new { x.UserId, x.ChannelId }).IsUnique(); });
            modelBuilder.Entity<CollabStarDb>(e => { e.HasIndex(x => new { x.UserId, x.ChannelId }).IsUnique(); });
            modelBuilder.Entity<CollabSectionDb>(e => { e.HasIndex(x => x.UserId); });
            modelBuilder.Entity<CollabSectionItemDb>(e => { e.HasIndex(x => new { x.UserId, x.ChannelId }).IsUnique(); e.HasIndex(x => x.SectionId); });
            modelBuilder.Entity<CollabMeetingDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.StartsAt });
                entity.HasIndex(e => e.Uid).IsUnique();
                entity.Property(e => e.Attendees)
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<List<CollabAttendee>>(v, jsonOptions) ?? new List<CollabAttendee>(),
                        new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<CollabAttendee>>(
                            (a, b) => JsonSerializer.Serialize(a, jsonOptions) == JsonSerializer.Serialize(b, jsonOptions),
                            v => JsonSerializer.Serialize(v, jsonOptions).GetHashCode(),
                            v => JsonSerializer.Deserialize<List<CollabAttendee>>(JsonSerializer.Serialize(v, jsonOptions), jsonOptions)!))
                    .HasColumnType("jsonb");
            });
            modelBuilder.Entity<CollabWorkingHoursDb>(e => { e.HasIndex(x => new { x.CompanyId, x.UserId }).IsUnique(); });
            modelBuilder.Entity<CollabPollDb>(entity =>
            {
                entity.HasIndex(e => new { e.CompanyId, e.OrganizerUserId, e.Status });
                entity.Property(e => e.People)
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<List<CollabPollPerson>>(v, jsonOptions) ?? new List<CollabPollPerson>(),
                        new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<CollabPollPerson>>(
                            (a, b) => JsonSerializer.Serialize(a, jsonOptions) == JsonSerializer.Serialize(b, jsonOptions),
                            v => JsonSerializer.Serialize(v, jsonOptions).GetHashCode(),
                            v => JsonSerializer.Deserialize<List<CollabPollPerson>>(JsonSerializer.Serialize(v, jsonOptions), jsonOptions)!))
                    .HasColumnType("jsonb");
            });
            modelBuilder.Entity<CollabPollSlotDb>(e => { e.HasIndex(x => x.PollId); });
            modelBuilder.Entity<CollabPollVoteDb>(e => { e.HasIndex(x => new { x.SlotId, x.UserId }).IsUnique(); e.HasIndex(x => x.PollId); });
            modelBuilder.Entity<CeremonyDb>(entity =>
            {
                entity.Property(e => e.State)
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<CeremonyState>(v, jsonOptions) ?? new CeremonyState(),
                        new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<CeremonyState>(
                            (a, b) => JsonSerializer.Serialize(a, jsonOptions) == JsonSerializer.Serialize(b, jsonOptions),
                            v => JsonSerializer.Serialize(v, jsonOptions).GetHashCode(),
                            v => JsonSerializer.Deserialize<CeremonyState>(JsonSerializer.Serialize(v, jsonOptions), jsonOptions)!))
                    .HasColumnType("jsonb");
            });
            modelBuilder.Entity<WorkIqFileDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.OwnerUserId, e.ParentId });
                entity.HasIndex(e => e.PublicToken).IsUnique();
            });
            modelBuilder.Entity<SchemaSnapshotDb>(entity =>
            {
                entity.HasIndex(e => new { e.CompanyId, e.ConnectionId, e.TableKey, e.TakenAt });
            });
            modelBuilder.Entity<SchemaChangeDb>(entity =>
            {
                entity.HasIndex(e => new { e.CompanyId, e.ConnectionId, e.TableKey, e.DetectedAt });
            });
            modelBuilder.Entity<SchemaRefreshDb>(entity =>
            {
                entity.HasIndex(e => new { e.CompanyId, e.ConnectionId, e.At });
            });
            modelBuilder.Entity<DataMonitorDb>(entity =>
            {
                entity.HasIndex(e => new { e.CompanyId, e.TableKey }).IsUnique();
            });
            modelBuilder.Entity<DataMonitorCheckDb>(entity =>
            {
                entity.HasIndex(e => new { e.MonitorId, e.CheckedAt });
            });
            modelBuilder.Entity<DataMonitorIncidentDb>(entity =>
            {
                entity.HasIndex(e => new { e.CompanyId, e.TableKey, e.Status });
                entity.HasIndex(e => new { e.MonitorId, e.Kind, e.Status });
            });
            modelBuilder.Entity<AssetLinkDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.SourceKind, e.SourceId });
                entity.HasIndex(e => new { e.CompanyId, e.TargetKind, e.TargetId });
                entity.HasIndex(e => new { e.CompanyId, e.SourceKind, e.SourceId, e.TargetKind, e.TargetId }).IsUnique();
            });
            modelBuilder.Entity<WorkIqTemplateDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.Kind });
            });
            modelBuilder.Entity<WorkIqDeviceDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.UserId });
                entity.HasIndex(e => e.PairCode);
                entity.HasIndex(e => e.TokenHash);
            });
            modelBuilder.Entity<WikiSpaceDb>(entity => { entity.HasKey(e => e.Id); entity.HasIndex(e => e.CompanyId); });
            modelBuilder.Entity<AgentMemoryDb>(entity => entity.HasIndex(e => new { e.CompanyId, e.AgentUserId }));
            modelBuilder.Entity<AgentMemoryReadDb>(entity => entity.HasIndex(e => new { e.CompanyId, e.AgentUserId }));
            modelBuilder.Entity<CodeMapDb>(entity => { entity.HasIndex(e => e.CompanyId); entity.HasIndex(e => e.WikiSpaceId); });
            modelBuilder.Entity<CodeMapAccessDb>(entity => entity.HasIndex(e => e.CodeMapId));
            modelBuilder.Entity<CodeMapPageDb>(entity => { entity.HasIndex(e => e.CodeMapId); entity.HasIndex(e => e.WikiPageId); });
            modelBuilder.Entity<CodeMapRefreshDb>(entity => entity.HasIndex(e => e.CodeMapId));
            modelBuilder.Entity<WikiSpaceMemberDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.SpaceId, e.UserId }).IsUnique();
                entity.HasOne(e => e.Space).WithMany().HasForeignKey(e => e.SpaceId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<WikiPageDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.SpaceId, e.ParentId, e.Order });
                entity.HasOne(e => e.Space).WithMany().HasForeignKey(e => e.SpaceId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<WikiPageVersionDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.PageId, e.Version }).IsUnique();
                entity.HasOne(e => e.Page).WithMany().HasForeignKey(e => e.PageId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<WikiPageDraftDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.PageId, e.UserId }).IsUnique();
            });
            modelBuilder.Entity<WikiPageEditorDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.PageId, e.UserId }).IsUnique();
            });
            modelBuilder.Entity<WikiPagePinDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.SpaceId, e.PageId }).IsUnique();
            });
            modelBuilder.Entity<WikiSpaceTemplateDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.SpaceId);
            });
            modelBuilder.Entity<WikiCommentDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.PageId, e.ParentId });
            });
            modelBuilder.Entity<WikiCommentReactionDb>(entity =>
            {
                entity.HasIndex(e => new { e.CommentId, e.UserId, e.Emoji }).IsUnique();
            });
            modelBuilder.Entity<WikiFollowDb>(entity =>
            {
                entity.HasIndex(e => new { e.PageId, e.UserId }).IsUnique();
            });
            modelBuilder.Entity<WikiNotificationDb>(entity =>
            {
                entity.HasIndex(e => new { e.UserId, e.ReadAt });
            });
            modelBuilder.Entity<WikiSuggestionDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.PageId, e.ClosedDate });
            });
            modelBuilder.Entity<WikiSuggestionChangeDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.SuggestionId, e.Index }).IsUnique();
            });
            modelBuilder.Entity<ImportRunDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.Kind, e.TargetId });
            });
            modelBuilder.Entity<ImportRunItemDb>(entity =>
            {
                entity.HasIndex(e => e.RunId);
            });
            modelBuilder.Entity<WorkIqUserFileDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.FileId, e.UserId }).IsUnique();
                entity.HasIndex(e => e.UserId);
                entity.HasOne(e => e.File).WithMany().HasForeignKey(e => e.FileId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<WorkIqLabelDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.UserId });
            });
            modelBuilder.Entity<WorkIqFileLabelDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.LabelId, e.FileId }).IsUnique();
                entity.HasOne(e => e.Label).WithMany().HasForeignKey(e => e.LabelId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.File).WithMany().HasForeignKey(e => e.FileId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<WorkIqFileVersionDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.FileId, e.Version }).IsUnique();
                entity.HasOne(e => e.File).WithMany().HasForeignKey(e => e.FileId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<WorkIqShareDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.FileId, e.UserId }).IsUnique().HasFilter("\"TeamKey\" IS NULL");
                entity.HasIndex(e => new { e.FileId, e.TeamKey }).IsUnique().HasFilter("\"TeamKey\" IS NOT NULL");
                entity.HasIndex(e => new { e.CompanyId, e.UserId });
                entity.HasIndex(e => new { e.CompanyId, e.TeamKey });
                entity.HasOne(e => e.File).WithMany().HasForeignKey(e => e.FileId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<WorkIqCommentDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.FileId, e.CreatedDate });
                entity.HasIndex(e => new { e.CompanyId, e.AssigneeId });
            });
            modelBuilder.Entity<WorkIqAccessRequestDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.FileId, e.Status });
                entity.HasIndex(e => new { e.CompanyId, e.RequesterId });
            });
            modelBuilder.Entity<AiProviderConfigurationDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.ProviderId }).IsUnique();
                entity.Property(e => e.ProviderId).IsRequired().HasMaxLength(64);
                entity.Property(e => e.Status).IsRequired().HasMaxLength(32);
                entity.Property(e => e.Settings)
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<Dictionary<string, string?>>(v, jsonOptions) ?? new Dictionary<string, string?>())
                    .HasColumnType("jsonb");
                entity.HasOne(e => e.Company).WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Owner).WithMany().HasForeignKey(e => e.OwnerId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<AiComponentModelSelectionDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.ComponentId }).IsUnique();
                entity.Property(e => e.ComponentId).IsRequired().HasMaxLength(128);
                entity.Property(e => e.ProviderId).IsRequired().HasMaxLength(64);
                entity.Property(e => e.ModelId).IsRequired().HasMaxLength(256);
                entity.Property(e => e.Settings)
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<Dictionary<string, object>>(v, jsonOptions))
                    .HasColumnType("jsonb");
                entity.HasOne(e => e.Company).WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<AiUsageRecordDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.CreatedAt });
                entity.HasIndex(e => new { e.CompanyId, e.UserId, e.CreatedAt });
                entity.HasIndex(e => new { e.CompanyId, e.ProviderId, e.ModelId });
                entity.Property(e => e.ProviderId).IsRequired().HasMaxLength(64);
                entity.Property(e => e.ModelId).IsRequired().HasMaxLength(256);
                entity.Property(e => e.InputCost).HasPrecision(18, 8);
                entity.Property(e => e.OutputCost).HasPrecision(18, 8);
                entity.Property(e => e.ReasoningCost).HasPrecision(18, 8);
                entity.Property(e => e.CacheCost).HasPrecision(18, 8);
                entity.Property(e => e.EstimatedTotalCost).HasPrecision(18, 8);
                entity.HasOne(e => e.Company).WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.SetNull);
                entity.HasOne(e => e.JobExecution).WithMany().HasForeignKey(e => e.JobExecutionId).OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<JobExecution>(entity =>
            {
                entity.HasOne(j => j.Connection)
                    .WithMany()
                    .HasForeignKey(j => j.ConnectionId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(j => j.Product)
                    .WithMany()
                    .HasForeignKey(j => j.ProductId)
                    .OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<ProductDB>()
                .HasOne(p => p.Connection)
                .WithMany()
                .HasForeignKey(p => p.ConnectionId)
                .OnDelete(DeleteBehavior.Cascade);

            // --- COMPANY CONFIG ---
            modelBuilder.Entity<CompanyDB>().Property(e => e.Departments)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, jsonOptions),
                    v => JsonSerializer.Deserialize<List<Department>>(v, jsonOptions))
                .HasColumnType("jsonb");

            modelBuilder.Entity<CompanyDB>().Property(e => e.Payment)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, jsonOptions),
                    v => JsonSerializer.Deserialize<Payment>(v, jsonOptions))
                .HasColumnType("jsonb");

            // --- BACKOFFICE CONFIG ---
            modelBuilder.Entity<BOAdmin>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Status).IsRequired().HasMaxLength(32);
                entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
                entity.Property(e => e.Email).IsRequired().HasMaxLength(200);
                entity.Property(e => e.Phone).IsRequired().HasMaxLength(50);
                entity.Property(e => e.CreatedDate).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.HasIndex(e => e.Email).IsUnique();
                entity.HasOne(e => e.Owner).WithMany().HasForeignKey(e => e.OwnerId).OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<BOCompany>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Status).IsRequired().HasMaxLength(32);
                entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
                entity.Property(e => e.Email).IsRequired().HasMaxLength(200);
                entity.Property(e => e.Phone).IsRequired().HasMaxLength(50);
                entity.Property(e => e.CreatedDate).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.HasIndex(e => e.Email).IsUnique();
                entity.HasOne(e => e.Owner).WithMany().HasForeignKey(e => e.OwnerId).OnDelete(DeleteBehavior.SetNull);
                entity.HasOne(e => e.RealCompany).WithMany().HasForeignKey(e => e.RealCompanyId).OnDelete(DeleteBehavior.SetNull);
                entity.Property(e => e.Custodian)
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<BOCustodian>(v, jsonOptions))
                    .HasColumnType("jsonb");
            });

            // --- EXPLORER CONFIG ---
            modelBuilder.Entity<ExplorerDb>().Property(e => e.Semantic)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, jsonOptions),
                    v => JsonSerializer.Deserialize<ExplorerSemanticData>(v, jsonOptions))
                .HasColumnType("jsonb");

            // --- PRODUCT CONFIG ---
            // Note: If these properties (ApprovalsJson, etc) are meant to be Objects in C#, 
            // add .HasConversion() similar to Workflow below.
            modelBuilder.Entity<ProductDB>().Property(p => p.ApprovalsJson).HasColumnType("jsonb");
            modelBuilder.Entity<ProductDB>().Property(p => p.CustodiansJson).HasColumnType("jsonb");
            modelBuilder.Entity<ProductDB>().Property(p => p.CertificationJson).HasColumnType("jsonb");

            // --- WORKFLOW CONFIG (The Fix) ---
            modelBuilder.Entity<ResourceGrantDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.ResourceKind, e.ResourceId });
                entity.HasOne(e => e.Company).WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.OwnerUser).WithMany().HasForeignKey(e => e.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
                entity.HasMany(e => e.Permissions).WithOne(p => p.Grant!).HasForeignKey(p => p.GrantId).OnDelete(DeleteBehavior.Cascade);
                entity.HasMany(e => e.Principals).WithOne(p => p.Grant!).HasForeignKey(p => p.GrantId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<UserMfaDB>(entity =>
            {
                entity.HasKey(e => e.UserId);
                entity.HasIndex(e => e.CompanyId);
                entity.Property(e => e.RecoveryHashes)
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<List<string>>(v, jsonOptions) ?? new List<string>())
                    .HasColumnType("jsonb");
            });

            modelBuilder.Entity<DataProtectionKeyDB>(entity => entity.HasKey(e => e.Id));

            modelBuilder.Entity<VaultSecretDb>(entity =>
            {
                entity.Property(e => e.Version).IsConcurrencyToken();
                entity.Property(e => e.RevokedAt).IsConcurrencyToken(); // a rotation must not put a value back on a revoked secret
                entity.HasIndex(e => new { e.CompanyId, e.Name }).IsUnique();
            });
            modelBuilder.Entity<VaultGrantDb>(entity =>
            {
                entity.HasIndex(e => new { e.SecretId, e.UserId });
                entity.HasIndex(e => new { e.CompanyId, e.UserId });
            });
            modelBuilder.Entity<VaultRequestDb>(entity => entity.HasIndex(e => new { e.SecretId, e.UserId }));

            modelBuilder.Entity<WorkProjectDb>(entity =>
            {
                entity.Property(e => e.Name).HasMaxLength(120);
                entity.Property(e => e.Key).HasMaxLength(10);
                entity.Property(e => e.Description).HasMaxLength(2000);
                entity.Property(e => e.LastNumber).IsConcurrencyToken();
                entity.HasIndex(e => new { e.CompanyId, e.Key }).IsUnique();
            });
            modelBuilder.Entity<WorkItemDb>(entity =>
            {
                entity.Property(e => e.Title).HasMaxLength(200);
                entity.Property(e => e.Description).HasMaxLength(8000);
                entity.Property(e => e.Type).HasMaxLength(16);
                entity.Property(e => e.Status).HasMaxLength(16);
                entity.Property(e => e.Priority).HasMaxLength(16);
                entity.HasIndex(e => new { e.ProjectId, e.Number }).IsUnique();
                entity.HasIndex(e => new { e.CompanyId, e.Status });
            });
            modelBuilder.Entity<WorkItemLinkDb>(entity =>
            {
                entity.Property(e => e.Kind).HasMaxLength(24);
                entity.Property(e => e.Title).HasMaxLength(300);
                entity.Property(e => e.Url).HasMaxLength(2000);
                entity.HasIndex(e => e.ItemId);
            });
            modelBuilder.Entity<WorkItemCommentDb>(entity =>
            {
                entity.Property(e => e.Text).HasMaxLength(4000);
                entity.HasIndex(e => e.ItemId);
            });
            modelBuilder.Entity<WorkItemBlockDb>(entity =>
            {
                entity.Property(e => e.Reason).HasMaxLength(200);
                entity.HasIndex(e => e.ItemId).IsUnique();
                entity.HasIndex(e => e.CompanyId);
            });
            modelBuilder.Entity<WorkItemEpicDb>(entity =>
            {
                entity.HasIndex(e => e.ItemId).IsUnique();
                entity.HasIndex(e => new { e.CompanyId, e.EpicId });
            });
            modelBuilder.Entity<WorkItemScheduleDb>(entity =>
            {
                entity.Property(e => e.Repeat).HasMaxLength(16);
                entity.Property(e => e.EffortHours).HasPrecision(7, 2);
                entity.Property(e => e.RepeatedAsId).IsConcurrencyToken();
                entity.HasIndex(e => e.ItemId).IsUnique();
                entity.HasIndex(e => new { e.CompanyId, e.ParentId });
            });
            modelBuilder.Entity<WorkDependencyDb>(entity =>
            {
                entity.HasIndex(e => new { e.ItemId, e.BlockerId }).IsUnique();
                entity.HasIndex(e => new { e.CompanyId, e.BlockerId });
            });
            modelBuilder.Entity<WorkItemProjectDb>(entity =>
            {
                entity.HasIndex(e => new { e.ItemId, e.ProjectId }).IsUnique();
                entity.HasIndex(e => new { e.CompanyId, e.ProjectId });
            });
            modelBuilder.Entity<WorkItemSourceDb>(entity =>
            {
                entity.Property(e => e.Kind).HasMaxLength(16);
                entity.Property(e => e.SourceId).HasMaxLength(64);
                entity.Property(e => e.TextHash).HasMaxLength(64);
                entity.HasIndex(e => new { e.CompanyId, e.Kind, e.SourceId, e.TextHash }).IsUnique();
                entity.HasIndex(e => e.ItemId);
            });
            modelBuilder.Entity<WorkProjectSprintsDb>(entity =>
            {
                entity.HasIndex(e => e.ProjectId).IsUnique();
            });
            modelBuilder.Entity<WorkSprintDb>(entity =>
            {
                entity.Property(e => e.Name).HasMaxLength(80);
                entity.Property(e => e.Goal).HasMaxLength(255);
                entity.Property(e => e.State).HasMaxLength(16);
                entity.HasIndex(e => new { e.CompanyId, e.ProjectId });
                // one active sprint per project, whatever two requests do at the same moment
                entity.HasIndex(e => e.ProjectId).IsUnique().HasFilter("\"State\" = 'Active'").HasDatabaseName("IX_WorkSprints_OneActive");
                entity.HasIndex(e => new { e.ProjectId, e.Name }).IsUnique().HasFilter("\"State\" <> 'Deleted'").HasDatabaseName("IX_WorkSprints_Name");
            });
            modelBuilder.Entity<WorkSprintItemDb>(entity =>
            {
                entity.HasIndex(e => e.ItemId).IsUnique();
                entity.HasIndex(e => new { e.CompanyId, e.SprintId });
            });
            modelBuilder.Entity<WorkReleaseDb>(entity =>
            {
                entity.Property(e => e.Name).HasMaxLength(80);
                entity.Property(e => e.Description).HasMaxLength(500);
                entity.Property(e => e.State).HasMaxLength(16);
                entity.Property(e => e.OpenAtRelease).HasMaxLength(2000);
                entity.HasIndex(e => new { e.CompanyId, e.ProjectId });
                entity.HasIndex(e => new { e.ProjectId, e.Name }).IsUnique().HasFilter("\"State\" <> 'Deleted'").HasDatabaseName("IX_WorkReleases_Name");
            });
            modelBuilder.Entity<WorkReleaseItemDb>(entity =>
            {
                // an item is in at most one release
                entity.HasIndex(e => e.ItemId).IsUnique();
                entity.HasIndex(e => new { e.CompanyId, e.ReleaseId });
            });
            modelBuilder.Entity<WorkReleaseNotesDb>(entity =>
            {
                entity.HasIndex(e => new { e.CompanyId, e.ReleaseId });
            });
            modelBuilder.Entity<WorkBacklogRankDb>(entity =>
            {
                entity.HasIndex(e => e.ItemId).IsUnique();
                entity.HasIndex(e => new { e.CompanyId, e.ProjectId });
            });
            modelBuilder.Entity<WorkItemPointsDb>(entity =>
            {
                entity.HasIndex(e => e.ItemId).IsUnique();
            });
            modelBuilder.Entity<WorkFollowDb>(entity =>
            {
                entity.HasIndex(e => new { e.ItemId, e.UserId }).IsUnique();
            });
            modelBuilder.Entity<WorkNotificationDb>(entity =>
            {
                entity.Property(e => e.Kind).HasMaxLength(24);
                entity.Property(e => e.Text).HasMaxLength(300);
                entity.Property(e => e.DedupKey).HasMaxLength(64);
                entity.HasIndex(e => new { e.CompanyId, e.UserId, e.ArchivedAt });
                entity.HasIndex(e => new { e.UserId, e.DedupKey }).IsUnique();
            });
            modelBuilder.Entity<WorkReactionDb>(entity =>
            {
                entity.Property(e => e.Emoji).HasMaxLength(16);
                entity.HasIndex(e => new { e.CommentId, e.UserId, e.Emoji }).IsUnique();
            });
            modelBuilder.Entity<NotificationDb>(entity =>
            {
                entity.Property(e => e.Type).HasMaxLength(24);
                entity.Property(e => e.SourceKind).HasMaxLength(24);
                entity.Property(e => e.SourceId).HasMaxLength(100);
                entity.Property(e => e.EventKey).HasMaxLength(100);
                entity.Property(e => e.Title).HasMaxLength(200);
                entity.Property(e => e.Detail).HasMaxLength(300);
                entity.HasIndex(e => new { e.CompanyId, e.UserId, e.Id });
                entity.HasIndex(e => new { e.CompanyId, e.UserId, e.Type, e.SourceKind, e.SourceId, e.EventKey }).IsUnique();
            });
            modelBuilder.Entity<NotificationPreferenceDb>(entity =>
            {
                entity.Property(e => e.Type).HasMaxLength(24);
                entity.HasIndex(e => new { e.CompanyId, e.UserId, e.Type }).IsUnique();
            });
            modelBuilder.Entity<WorkChangeDb>(entity =>
            {
                entity.Property(e => e.Field).HasMaxLength(40);
                entity.Property(e => e.OldValue).HasMaxLength(500);
                entity.Property(e => e.NewValue).HasMaxLength(500);
                entity.Property(e => e.Batch).HasMaxLength(64);
                entity.HasOne(e => e.Event).WithMany().HasForeignKey(e => e.EventId);
                entity.HasIndex(e => new { e.ItemId, e.Field });
                entity.HasIndex(e => new { e.ActorId, e.Batch });
            });
            modelBuilder.Entity<WorkItemEventDb>(entity =>
            {
                entity.Property(e => e.ActorKind).HasMaxLength(16);
                entity.Property(e => e.AuthMethod).HasMaxLength(32);
                entity.Property(e => e.Type).HasMaxLength(32);
                entity.Property(e => e.Field).HasMaxLength(40);
                entity.Property(e => e.OldValue).HasMaxLength(500);
                entity.Property(e => e.NewValue).HasMaxLength(500);
                entity.HasIndex(e => new { e.CompanyId, e.ItemId });
                entity.HasIndex(e => new { e.CompanyId, e.ActorKind });
            });

            modelBuilder.Entity<ServicePrincipalDB>(entity =>
            {
                entity.HasKey(e => e.UserId);
                entity.HasIndex(e => e.ClientId).IsUnique();
                entity.HasIndex(e => e.CompanyId);
            });
            modelBuilder.Entity<ServicePrincipalSecretDB>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.Hash).IsUnique();
                entity.HasIndex(e => e.UserId);
            });
            modelBuilder.Entity<AgentVoiceProfileDB>(entity =>
            {
                entity.HasKey(e => e.UserId);
                entity.Property(e => e.UserId).ValueGeneratedNever();
                entity.HasIndex(e => e.CompanyId);
            });
            modelBuilder.Entity<UserDB>().Property(e => e.Kind).HasDefaultValue("person");
            modelBuilder.Entity<AgentProfileDb>(entity =>
            {
                entity.HasKey(e => e.UserId);
                entity.HasIndex(e => e.WebhookKey).IsUnique();
            });
            modelBuilder.Entity<AgentBudgetDb>(entity =>
            {
                entity.HasIndex(e => new { e.CompanyId, e.AgentUserId }).IsUnique(); // one budget per agent
            });
            modelBuilder.Entity<AgentEventDb>(entity =>
            {
                entity.HasIndex(e => new { e.AgentId, e.State });
                entity.HasIndex(e => new { e.CompanyId, e.RefKind, e.RefId });
                entity.HasIndex(e => new { e.AgentId, e.Source, e.DeliveryId }).IsUnique();
                entity.HasIndex(e => new { e.AgentId, e.BodyHash }).IsUnique();
            });

            modelBuilder.Entity<AgentRunStepDb>(entity =>
            {
                entity.HasIndex(e => new { e.CompanyId, e.EventId, e.Sequence });
                entity.HasIndex(e => e.CreatedAt);
                entity.Property(e => e.CostUsd).HasPrecision(18, 6);
            });

            modelBuilder.Entity<AgentPracticeCaseDb>(entity => entity.HasIndex(e => new { e.CompanyId, e.AgentId }));
            modelBuilder.Entity<AgentPracticeRunDb>(entity => entity.HasIndex(e => new { e.CompanyId, e.AgentId, e.Id }));
            modelBuilder.Entity<AgentPracticeResultDb>(entity =>
            {
                entity.HasIndex(e => new { e.RunId, e.CaseId });
                entity.HasIndex(e => new { e.AgentId, e.CaseId });
                entity.HasIndex(e => e.EventId);
            });

            modelBuilder.Entity<ApprovalRequestDb>(entity =>
            {
                entity.HasIndex(e => new { e.CompanyId, e.Status, e.ExpiresAt });
                entity.HasIndex(e => new { e.CompanyId, e.RequesterUserId, e.RequestKey }).IsUnique();
            });
            modelBuilder.Entity<ApprovalEventDb>(entity => entity.HasIndex(e => new { e.RequestId, e.Id }));

            modelBuilder.Entity<AccessEventDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.ResourceKind, e.ResourceId, e.AtUtc });
                entity.HasIndex(e => new { e.CompanyId, e.AtUtc }); // the company-wide audit log
            });
            modelBuilder.Entity<UsageStatementDb>(entity =>
            {
                entity.HasIndex(e => new { e.CompanyId, e.PeriodStart }).IsUnique(); // one statement per organisation and month
            });
            modelBuilder.Entity<SupportAccessGrantDb>(entity => entity.HasIndex(e => new { e.CompanyId, e.ExpiresAt }));

            modelBuilder.Entity<AccessLevelDb>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.CompanyId, e.ResourceKind, e.Name }).IsUnique();
                entity.HasOne(e => e.Company).WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ResourceGrantPermissionDb>(entity =>
            {
                entity.HasKey(e => new { e.GrantId, e.PermissionKey });
            });

            modelBuilder.Entity<ResourceGrantPrincipalDb>(entity =>
            {
                entity.HasKey(e => new { e.GrantId, e.PrincipalKind, e.PrincipalId });
            });

            modelBuilder.Entity<WorkflowDB>(entity => {

                entity.Property(e => e.Roi)
                    .HasColumnType("jsonb")
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<RoiPayload>(v, jsonOptions) ?? new RoiPayload());

                entity.Property(e => e.Saving)
                    .HasColumnType("jsonb")
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<SavingPayload>(v, jsonOptions) ?? new SavingPayload());

                entity.Property(e => e.Approval)
                    .HasColumnName("ApprovalJson") // Maps the C# "Approval" object to "ApprovalJson" column
                    .HasColumnType("jsonb")
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<WorkflowApprovalOperation>(v, jsonOptions));

                entity.Property(e => e.Rejection)
                    .HasColumnName("RejectionJson") // Maps the C# "Rejection" object to "RejectionJson" column
                    .HasColumnType("jsonb")
                    .HasConversion(
                        v => JsonSerializer.Serialize(v, jsonOptions),
                        v => JsonSerializer.Deserialize<WorkflowOperation>(v, jsonOptions));
            });
        }
    }
}