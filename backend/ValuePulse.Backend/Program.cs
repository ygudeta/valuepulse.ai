
using Google;
using Google.Protobuf.Reflection;
using Hangfire;
using Hangfire.Dashboard;
using Hangfire.PostgreSql;
using MathNet.Numerics;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Configuration;
using System.Text;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Valuepulse.Backend.Agents.Agents;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Agents.Intent;
using Valuepulse.Backend.Agents.Agents.Metadata;
using Valuepulse.Backend.Agents.Agents.Output;
using Valuepulse.Backend.Agents.Agents.Profile;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Agents.Suggestion;
using Valuepulse.Backend.Agents.Agents.Validation;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Pipeline.Valuepulse.Backend.Agents.Agents.Planner;
using Valuepulse.Backend.Agents.Session;
using Valuepulse.Backend.Agents.Tools;
using Valuepulse.Backend.Agents.Tools.Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Orchestrator;
using ValuePulse.Backend.API.Hubs.Dashboard;
using ValuePulse.Backend.API.Hubs.Dashboard.Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs.Dashboard.ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Configuration;
using ValuePulse.Backend.API.ControllerModels;
using ValuePulse.Backend.API.Security;
using ValuePulse.Backend.API.Security;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.API.Utility;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.Profiling;
using ValuePulse.Backend.Connectors.Search;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.DataQuality;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Helper;
using ValuePulse.Backend.Repository.Repository;
using ValuePulse.Backend.Services;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Plugins.Web.Bing;
using Microsoft.SemanticKernel.Plugins.Web;
using ValuePulse.Backend.API.Service.Jobs;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Shared;
using ValuePulse.Backend.Services.DataQuality;
using ValuePulse.Backend.Repository.DataQuality;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Add services to the container.

            AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

            builder.Services.AddControllers(options =>
                {
                    options.Filters.Add(new AuthorizeFilter(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()));
                    // TEMPORARY: antiforgery disabled for testing — re-enable before production.
                    // options.Filters.Add(new ValidateAntiforgeryForCookieAuthFilter());
                })
                .AddJsonOptions(options =>
                {
                    // Ignore properties with null values when writing JSON
                    options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;

                    // Add the converter for enums to be serialized as camelCase strings
                    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
                });
            // Add services to the container.
            var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

            builder.Services.AddDbContext<AppDbContext>(options =>
                                                options.UseNpgsql(connectionString,
                                                b => b.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: System.TimeSpan.FromSeconds(10), errorCodesToAdd: null)
                                                      .MigrationsAssembly("ValuePulse.Backend.API")));

            builder.Services.AddHttpContextAccessor();
            builder.Services.AddScoped<ICurrentUserContext, CurrentUserContext>();
            ValuePulse.Backend.API.Services.Sandboxes.SandboxSetup.AddSandboxes(builder.Services, connectionString);

            builder.Services.Configure<BackofficeOptions>(builder.Configuration.GetSection(BackofficeOptions.SectionName));
            builder.Services.AddScoped<IAuthorizationHandler, BackofficeAdminHandler>();
            builder.Services.AddAuthorization(options =>
            {
                options.AddPolicy("BackofficeAdmin", policy =>
                    policy.RequireAuthenticatedUser()
                          .AddRequirements(new BackofficeAdminRequirement()));
            });

            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Backoffice.IBackofficeCompanyProvisioningService, ValuePulse.Backend.API.Services.Backoffice.BackofficeCompanyProvisioningService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Backoffice.TenantUsageService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Auth.SupportAccessService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Backoffice.BillingService>();

            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.ResourceGrantDtoMapper>();

            builder.Services.Configure<ResourceGrantBootstrapOptions>(builder.Configuration.GetSection(ResourceGrantBootstrapOptions.SectionName));
            // Time-bound access for data products (asset + 360) and connections: AccessPolicy:{DataProducts,Connections}.
            builder.Services.Configure<ValuePulse.Backend.API.Services.ResourceGrants.AccessPolicyOptions>(builder.Configuration.GetSection("AccessPolicy"));
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.TimeBoundAccessPolicy>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.AccessRiskService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.DataAccessRequests>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Approvals.IApprovalPeople, ValuePulse.Backend.API.Services.Approvals.ApprovalPeople>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Approvals.IApprovalNotifier, ValuePulse.Backend.API.Services.Approvals.ApprovalNotifier>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Approvals.IApprovalEvidence, ValuePulse.Backend.API.Services.Approvals.ApprovalEvidence>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Approvals.ApprovalService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Notifications.NotificationCentre>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.Notifications.NotificationEmitter>();
            builder.Services.AddHostedService<ValuePulse.Backend.API.Services.Notifications.FailedJobNotifier>();
            builder.Services.AddHostedService<ValuePulse.Backend.API.Services.Approvals.ApprovalExpiryWorker>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.AccessLevelService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.WhoHasAccessService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.AccessEventLog>();
            // second factor at sign-in, and the Data Protection key ring in Postgres (shared by instances, kept across restarts)
            // legacy blob storage (avatars, board images): connection string from configuration, never from code
            ValuePulse.Backend.Shared.AzureBlobStorage.ConnectionString = builder.Configuration["Storage:Azure:ConnectionString"];
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Auth.Mfa.MfaService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Auth.ServicePrincipalService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Auth.IAgentProfileStore, ValuePulse.Backend.API.Services.Auth.ArangoAgentProfileStore>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Auth.IAgentAccess, ValuePulse.Backend.API.Services.Auth.EffectiveAgentAccess>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Auth.IAgentHiringStore, ValuePulse.Backend.API.Services.Auth.ArangoAgentHiringStore>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Promotion.PromotionService>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.Auth.Mfa.DbXmlRepository>();
            // The application name scopes everything Data Protection encrypts (authenticator secrets, connector tokens,
            // cookies). Unset, it is the content root folder, which differs between a laptop and a container; copies of
            // the same database must share it (DataProtection:ApplicationName), or nothing encrypted elsewhere is readable.
            var dataProtection = builder.Services.AddDataProtection();
            if (builder.Configuration["DataProtection:ApplicationName"] is { Length: > 0 } dpName) Microsoft.AspNetCore.DataProtection.DataProtectionBuilderExtensions.SetApplicationName(dataProtection, dpName);
            builder.Services.AddOptions<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>()
                .Configure<IServiceProvider>((o, sp) => o.XmlRepository = sp.GetRequiredService<ValuePulse.Backend.API.Services.Auth.Mfa.DbXmlRepository>());
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.AuditService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.IResourceGrantService, ValuePulse.Backend.API.Services.ResourceGrants.ResourceGrantService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.IResourceGrantEmbedService, ValuePulse.Backend.API.Services.ResourceGrants.ResourceGrantEmbedService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator, ValuePulse.Backend.API.Services.ResourceGrants.ResourceAccessEvaluator>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.ITableAccessGuard, ValuePulse.Backend.API.Services.ResourceGrants.TableAccessGuard>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.GeneralAccessService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.TenantScope>();
            // Phase 0 governance: every table a query touches; directory rules (no escalation / lock-out); company access default
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.IQueryAccessGuard, ValuePulse.Backend.API.Services.ResourceGrants.QueryAccessGuard>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.DirectoryGuard>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.ResourceGrants.GovernanceSettingsService>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.ResourceGrants.UserPermissionExtrasService>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.ResourceGrants.AccessTeamService>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.ResourceGrants.BoardAccessService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.EffectiveAccessService>();
            // automatic identity management: users and groups read from a connected Microsoft Entra directory (Graph, app-only)
            builder.Services.AddHttpClient<ValuePulse.Backend.API.Services.EntraId.EntraGraphDirectory>(c => c.Timeout = TimeSpan.FromSeconds(60));
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.EntraId.IEntraDirectory>(sp => sp.GetRequiredService<ValuePulse.Backend.API.Services.EntraId.EntraGraphDirectory>());
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.EntraId.IDirectoryStateStore, ValuePulse.Backend.API.Services.EntraId.DirectoryStateStore>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.EntraId.IDirectoryLockoutCheck, ValuePulse.Backend.API.Services.EntraId.DirectoryLockoutCheck>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.EntraId.IDirectoryAudit, ValuePulse.Backend.API.Services.EntraId.DirectoryAudit>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.EntraId.EntraDirectorySync>();
            // the same for Google Workspace (Admin SDK Directory API, an administrator's read-only grant)
            builder.Services.AddHttpClient<ValuePulse.Backend.API.Services.EntraId.GoogleWorkspaceDirectory>(c => c.Timeout = TimeSpan.FromSeconds(60));
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.EntraId.IGoogleWorkspaceDirectory>(sp => sp.GetRequiredService<ValuePulse.Backend.API.Services.EntraId.GoogleWorkspaceDirectory>());
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.EntraId.GoogleWorkspaceSync>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ResourceGrants.IEffectivePermissionsService, ValuePulse.Backend.API.Services.ResourceGrants.EffectivePermissionsService>();

            builder.Services.Configure<WorkflowSampleSeedOptions>(builder.Configuration.GetSection(WorkflowSampleSeedOptions.SectionName));
            builder.Services.Configure<DQProfileSeedOptions>(builder.Configuration.GetSection(DQProfileSeedOptions.SectionName));

            builder.Services.Configure<AppCorsOptions>(builder.Configuration.GetSection(AppCorsOptions.SectionName));
            builder.Services.PostConfigure<AppCorsOptions>(opts =>
            {
                var rawPlatform = opts.PlatformOrigins is { Length: > 0 }
                    ? opts.PlatformOrigins
                    : opts.AllowedOrigins ?? [];
                opts.PlatformOrigins = NormalizeCorsOrigins(rawPlatform);
                opts.EmailOrigins = NormalizeCorsOrigins(opts.EmailOrigins ?? []);
            });
            builder.Services.Configure<OriginGateOptions>(builder.Configuration.GetSection(OriginGateOptions.SectionName));

            // CORS: only our own sites (Cors:PlatformOrigins) may call the API with the sign-in cookie; /api/Email also
            // accepts Cors:EmailOrigins (marketing site). Localhost is allowed in Development only.
            var corsConfig = builder.Configuration.GetSection(AppCorsOptions.SectionName).Get<AppCorsOptions>() ?? new AppCorsOptions();
            var platformOrigins = new HashSet<string>(NormalizeCorsOrigins(corsConfig.PlatformOrigins is { Length: > 0 } ? corsConfig.PlatformOrigins : corsConfig.AllowedOrigins ?? []), StringComparer.OrdinalIgnoreCase);
            var emailOrigins = new HashSet<string>(NormalizeCorsOrigins(corsConfig.EmailOrigins ?? []), StringComparer.OrdinalIgnoreCase);
            var corsLoopback = builder.Environment.IsDevelopment();
            bool PlatformAllowed(string origin) =>
                platformOrigins.Contains(origin.TrimEnd('/')) || (corsLoopback && CorsLoopback.IsLoopbackHttpOrigin(origin));
            builder.Services.AddCors(options =>
            {
                options.AddDefaultPolicy(policy =>
                    policy.SetIsOriginAllowed(PlatformAllowed)
                        .AllowAnyMethod()
                        .AllowAnyHeader()
                        .AllowCredentials());

                options.AddPolicy("Email", policy =>
                    policy.SetIsOriginAllowed(o => PlatformAllowed(o) || emailOrigins.Contains(o.TrimEnd('/')))
                        .AllowAnyMethod()
                        .AllowAnyHeader()
                        .AllowCredentials());
            });

            // Behind a load balancer / App Service / Cloud Run: take the client IP and https scheme from X-Forwarded-*,
            // so OAuth redirect URIs are https and cookies are marked Secure.
            builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
            {
                o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedHost;
                o.ForwardLimit = 1;
                o.KnownNetworks.Clear(); // the platform's proxy addresses vary; it is the only thing that can reach the app
                o.KnownProxies.Clear();
                var hosts = builder.Configuration.GetSection("ForwardedHeaders:AllowedHosts").Get<string[]>();
                if (hosts is { Length: > 0 }) o.AllowedHosts = hosts;
            });
            if (!builder.Environment.IsDevelopment())
            {
                // Secure cookies always, except for an install served over plain http on this computer (setup.sh without
                // --domain sets Authentication:Bff:Cookie:AllowHttp): there they follow the request, as in development
                if (!builder.Configuration.GetValue("Authentication:Bff:Cookie:AllowHttp", false))
                {
                    builder.Services.PostConfigure<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(
                        Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationDefaults.AuthenticationScheme,
                        o => o.Cookie.SecurePolicy = Microsoft.AspNetCore.Http.CookieSecurePolicy.Always);
                    builder.Services.PostConfigure<Microsoft.AspNetCore.Antiforgery.AntiforgeryOptions>(o => o.Cookie.SecurePolicy = Microsoft.AspNetCore.Http.CookieSecurePolicy.Always);
                }
                builder.Services.AddHsts(o => { o.MaxAge = TimeSpan.FromDays(365); o.IncludeSubDomains = true; });
                if (platformOrigins.Count == 0)
                    Console.WriteLine("WARNING: Cors:PlatformOrigins is empty — only same-origin browser calls will work.");
            }

            // Load the PostgreSQL connection string from configuration
            var hangFireConnectionString = builder.Configuration.GetConnectionString("HangFireConnection");

            // Configure Hangfire with PostgreSQL storage and add the global filter
            builder.Services.AddHangfire((serviceProvider, config) =>
            {
                config.UsePostgreSqlStorage(options =>
                    options.UseNpgsqlConnection(hangFireConnectionString));

                config.UseFilter(new HangfireJobFilter(serviceProvider));
            });

            // Priority lanes: isolate metadata (critical) from enrichment (default) and the DQ flood (dq).
            builder.Services.AddHangfireServer(options =>
            {
                options.WorkerCount = 3;
                options.Queues = new[] { "critical" };
            });
            builder.Services.AddHangfireServer(options =>
            {
                options.WorkerCount = 8;
                options.Queues = new[] { "default" };
            });
            builder.Services.AddHangfireServer(options =>
            {
                options.WorkerCount = 2;
                options.Queues = new[] { "dq" };
            });


            // Register the JobExecutionService
            builder.Services.AddScoped<JobExecutionService>();
            builder.Services.AddScoped<JobStatusSweeperService>();


            builder.Services.AddScoped<IMetadataExtractionLogic, MetadataExtractionLogic>();
            builder.Services.AddScoped<IEfficiencyCheckLogic, EfficiencyCheckLogic>();

            builder.Services.AddOpenApi();

            // Rate limits (per minute, configurable under RateLimits): the token endpoint per client IP; signed-in callers per
            // person or integration; anonymous calls per IP. Over the limit: 429 with Retry-After.
            builder.Services.AddRateLimiter(o =>
            {
                o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                o.OnRejected = async (ctx, ct) =>
                {
                    if (ctx.Lease.TryGetMetadata(System.Threading.RateLimiting.MetadataName.RetryAfter, out var retry))
                        ctx.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retry.TotalSeconds)).ToString();
                    await ctx.HttpContext.Response.WriteAsJsonAsync(new { code = "rate_limited", message = "Too many requests. Retry after the number of seconds in Retry-After." }, ct);
                };
                var cfg = builder.Configuration.GetSection("RateLimits");
                int Limit(string key, int fallback) => Math.Max(1, cfg.GetValue(key, fallback));
                static System.Threading.RateLimiting.RateLimitPartition<string> Window(string key, int permits) =>
                    System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(key, _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
                    });
                o.GlobalLimiter = System.Threading.RateLimiting.PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                {
                    var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    if (ctx.Request.Path.StartsWithSegments("/oauth/token")) return Window("token:" + ip, Limit("TokenPerMinute", 30));
                    var uid = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                    if (uid == null) return Window("anon:" + ip, Limit("AnonymousPerMinute", 300));
                    var service = ctx.User.FindFirst("principal_type")?.Value == "service";
                    // speech is generated on the CPU and shared by everyone, so each caller gets far fewer of these
                    if (ValuePulse.Backend.API.Services.Voice.VoiceService.IsSpeechRequest(ctx.Request.Method, ctx.Request.Path.Value))
                        return Window("voice:" + uid, Limit("VoicePerMinute", 30));
                    return service ? Window("sp:" + uid, Limit("IntegrationPerMinute", 600)) : Window("user:" + uid, Limit("PersonPerMinute", 3000));
                });
            });
            // development: a hub call that fails says why (in the browser and the log), not just "an error on the server"
            builder.Services.AddSignalR(o =>
            {
                o.EnableDetailedErrors = builder.Environment.IsDevelopment();
                // a busy server or a long-polling browser can miss the 30 s default and get dropped mid-answer
                ValuePulse.Backend.API.Services.HubTimeouts.Apply(o);
                // hub work keeps knowing who asked even when the transport isn't a WebSocket
                Microsoft.AspNetCore.SignalR.HubOptionsExtensions.AddFilter(o, new ValuePulse.Backend.API.Services.Auth.HubUserFilter());
            });
            // AI agents' hub calls and request results are audited (after HubUserFilter, which says who is calling)
            ValuePulse.Backend.API.Services.ResourceGrants.AgentAudit.AddAgentAudit(builder.Services);
            //builder.Services.AddSignalR()
            //    .AddJsonProtocol(options =>
            //    {
            //        options.PayloadSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            //        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
            //    });


            builder.Services.AddScoped<AzureBlobStorage>(provider =>
                new AzureBlobStorage(ContainerNames.maincontainer));
            builder.Services.AddScoped<IResourceMappingService, ResourceMappingService>();

            builder.Services.Configure<QdrantOptions>(builder.Configuration.GetSection("Qdrant"));

            builder.Services.AddMemoryCache();
            builder.Services.Configure<AiDefaultProviderOptions>(options =>
            {
                builder.Configuration.GetSection("Ai:Defaults:Chat").Bind(options);
                // Default chat provider: Anthropic (Claude). Azure values are only used as fallbacks when
                // the configured provider actually is Azure, so a Claude default never gets an Azure endpoint/key.
                options.ProviderId = string.IsNullOrWhiteSpace(options.ProviderId) ? AnthropicProviderId : options.ProviderId;
                if (options.ProviderId == AnthropicProviderId)
                {
                    options.ModelId = string.IsNullOrWhiteSpace(options.ModelId) ? "claude-opus-5-5" : options.ModelId;
                    options.DeploymentName = string.IsNullOrWhiteSpace(options.DeploymentName) ? options.ModelId : options.DeploymentName;
                    options.ApiKey = string.IsNullOrWhiteSpace(options.ApiKey) ? ResolveAnthropicApiKey(builder.Configuration) : options.ApiKey;
                }
                else if (options.ProviderId == AzureProviderId)
                {
                    options.ModelId = string.IsNullOrWhiteSpace(options.ModelId) ? builder.Configuration["AzureOpenAI:DeploymentName"] ?? "gpt-4.1-mini" : options.ModelId;
                    options.DeploymentName = string.IsNullOrWhiteSpace(options.DeploymentName) ? builder.Configuration["AzureOpenAI:DeploymentName"] ?? options.ModelId : options.DeploymentName;
                    options.Endpoint = string.IsNullOrWhiteSpace(options.Endpoint) ? builder.Configuration["AzureOpenAI:Endpoint"] : options.Endpoint;
                    options.ApiKey = string.IsNullOrWhiteSpace(options.ApiKey) ? builder.Configuration["AzureOpenAI:Key"] : options.ApiKey;
                }
            });
            builder.Services.Configure<AiEmbeddingOptions>(options =>
            {
                builder.Configuration.GetSection("Ai:Defaults:Embeddings").Bind(options);
                options.ProviderId = string.IsNullOrWhiteSpace(options.ProviderId) ? "6yv9ofkjoi" : options.ProviderId;
                options.ModelId = string.IsNullOrWhiteSpace(options.ModelId) ? builder.Configuration["AzureOpenAI:DeploymentName"] ?? "text-embedding-3-small" : options.ModelId;
                options.DeploymentName = string.IsNullOrWhiteSpace(options.DeploymentName) ? builder.Configuration["AzureOpenAI:DeploymentName"] ?? options.ModelId : options.DeploymentName;
                options.Endpoint = string.IsNullOrWhiteSpace(options.Endpoint) ? builder.Configuration["AzureOpenAI:Endpoint"] : options.Endpoint;
                options.ApiKey = string.IsNullOrWhiteSpace(options.ApiKey) ? builder.Configuration["AzureOpenAI:Key"] : options.ApiKey;
            });
            builder.Services.Configure<AiProviderRuntimeOptions>(builder.Configuration.GetSection("Ai:Providers"));
            builder.Services.Configure<AiModelRoutingOptions>(builder.Configuration.GetSection("Ai:Routing"));
            // every chat completion passes the agent budget first (people are unaffected)
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Auth.AgentSpend>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Auth.AgentBudgetService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.AiModels.AiUsageReportService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Auth.AgentAiGate>();
            builder.Services.AddScoped<AiRuntimeServiceFactory>();
            builder.Services.AddScoped<IAiRuntimeServiceFactory>(s => new ValuePulse.Backend.API.Services.Auth.BudgetedAiRuntime(
                s.GetRequiredService<AiRuntimeServiceFactory>(), s.GetRequiredService<ValuePulse.Backend.API.Services.Auth.AgentAiGate>()));
            builder.Services.AddScoped<IAiChatCompletionClient, DefaultAiChatCompletionClient>();
            builder.Services.AddScoped<IAiEmbeddingClient, DefaultAiEmbeddingClient>();
            builder.Services.AddSingleton<AiLocalModelCatalog>();
            builder.Services.AddScoped<IAiModelSelectionResolver, AiModelSelectionResolver>();
            builder.Services.AddScoped<IAiUsageLogger, AiUsageLogger>();
            builder.Services.AddScoped<AiProviderDirectory>();
            builder.Services.AddScoped<AiModelCatalogService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkIq.WorkIqService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkIq.WorkIqDrawings>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkIq.WorkIqNotify>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkIq.WorkIqAccessRequests>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkIq.WorkIqComments>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkIq.WorkIqAssistant>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Wiki.WikiService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Wiki.WikiComments>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Import.ImportService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Memory.AgentMemoryService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.CodeMaps.CodeMapService>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.CodeMaps.GitRepo>();
            builder.Services.AddHostedService<ValuePulse.Backend.API.Services.CodeMaps.CodeMapWorker>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkIq.WorkIqSyncService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkIq.WorkIqOrgTemplates>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkIq.AssetLinksService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.SchemaDrift.SchemaDriftService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.SchemaDrift.SchemaImpactService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.DataMonitors.IMonitorSource, ValuePulse.Backend.API.Services.DataMonitors.DataMonitorSource>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.DataMonitors.IMonitorNotifier, ValuePulse.Backend.API.Services.DataMonitors.DataMonitorNotifier>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.DataMonitors.DataMonitorService>();
            builder.Services.AddHostedService<ValuePulse.Backend.API.Services.DataMonitors.DataMonitorWorker>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.SchemaDrift.SchemaImpactQuestion>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Catalog.CatalogTrustService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Catalog.ICatalogTargets, ValuePulse.Backend.API.Services.Catalog.ArangoCatalogTargets>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Catalog.ISourceCatalogReaderFactory>(sp =>
                new ValuePulse.Backend.API.Services.Catalog.DevFixtureSourceCatalogReaderFactory(
                    new ValuePulse.Backend.API.Services.Catalog.LiveSourceCatalogReaderFactory(),
                    sp.GetRequiredService<IHostEnvironment>().IsDevelopment() ? Environment.GetEnvironmentVariable("VP_SOURCE_CATALOG_FIXTURE") : null));
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Catalog.SourceCatalogSyncService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Catalog.ProjectImportService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkIq.SheetLinkService>();
            builder.Services.AddHostedService<ValuePulse.Backend.API.Services.WorkIq.SheetLinkWorker>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.WorkIq.WorkIqIndexer>();
            builder.Services.AddScoped<AzureOpenAIEmbeddingService>();
            builder.Services.AddScoped<ValuePulse.Backend.Connectors.AI.IAiCallerContext, ValuePulse.Backend.API.Services.AiModels.AiCallerContext>();
            builder.Services.AddScoped<OpenAIService>();
            builder.Services.AddScoped<OpenAiConnector>();



            //builder.Services.AddSingleton<IMemoryService, MemoryService>();

            builder.Services.AddScoped<ISessionManager, SessionManager>();
            builder.Services.AddSingleton<IMemoryService, InMemoryMemoryService>();

            // maina agents
            builder.Services.AddScoped<IntentAgent>();
            builder.Services.AddScoped<ChatAgent>();
            builder.Services.AddScoped<ExplorationAgent>();
            builder.Services.AddScoped<SqlAgent>();
            builder.Services.AddScoped<DashboardAgent>();
            builder.Services.AddScoped<SchemaScopingAgent>();

            //tools
            builder.Services.AddScoped<ITool, SqlGenerationTool>();
            builder.Services.AddScoped<SqlGenerationTool>();
            builder.Services.AddScoped<ITool, OntologyInstanceSqlTool>();
            builder.Services.AddScoped<OntologyInstanceSqlTool>();
            builder.Services.AddScoped<ITool, SqlAssistantTool>();
            builder.Services.AddScoped<SqlAssistantTool>();

            builder.Services.AddScoped<ITool, SqlExecutionTool>();
            builder.Services.AddScoped<SqlExecutionTool>();
            builder.Services.AddScoped<ITool, ExplorationTool>();
            builder.Services.AddScoped<ExplorationTool>();
            builder.Services.AddScoped<ITool, ChatTool>();
            builder.Services.AddScoped<ChatTool>();
            builder.Services.AddScoped<ITool, SummaryTool>();
            builder.Services.AddScoped<SummaryTool>();
            builder.Services.AddScoped<ITool, SemanticAnalystTool>();
            builder.Services.AddScoped<SemanticAnalystTool>();
            builder.Services.AddScoped<ITool, ProfilingTool>();
            builder.Services.AddScoped<ProfilingTool>();
            builder.Services.AddScoped<ITool, MetadataGroundingTool>();
            builder.Services.AddScoped<MetadataGroundingTool>();

            // Register new tools that are dependencies for other tools
            builder.Services.AddScoped<SuggestionTool>();
            builder.Services.AddScoped<VisualizationTool>();

            // Add new tools to the registry
            builder.Services.AddScoped<ITool, DataProfilingSqlGenerationTool>();
            builder.Services.AddScoped<DataProfilingSqlGenerationTool>();
            builder.Services.AddScoped<ITool, PromptRefinementTool>();
            builder.Services.AddScoped<PromptRefinementTool>();
            builder.Services.AddScoped<ITool, SuggestionTool>();
            builder.Services.AddScoped<SuggestionTool>();
            builder.Services.AddScoped<ITool, SqlValidationTool>();
            builder.Services.AddScoped<SqlValidationTool>();
            builder.Services.AddScoped<SqlValidationHelper>();
            builder.Services.AddScoped<ITool, DashboardSuggestionTool>();
            builder.Services.AddScoped<DashboardSuggestionTool>();
            builder.Services.AddScoped<ITool, DashboardSqlGenerationTool>();
            builder.Services.AddScoped<DashboardSqlGenerationTool>();
            builder.Services.AddScoped<ITool, ParallelSqlExecutionTool>();
            builder.Services.AddScoped<ParallelSqlExecutionTool>();
            builder.Services.AddScoped<global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViewService>();
            builder.Services.AddScoped<ITool, VisualizationTool>();
            builder.Services.AddScoped<VisualizationTool>();
            builder.Services.AddScoped<ITool, IntelligentChartSelectionTool>();
            builder.Services.AddScoped<IntelligentChartSelectionTool>();
            builder.Services.AddScoped<ITool, IntelligentDashChartSelectionTool>();
            builder.Services.AddScoped<IntelligentDashChartSelectionTool>();

            builder.Services.AddScoped<ITool, DrilldownTool>();
            builder.Services.AddScoped<DrilldownTool>();

            builder.Services.AddScoped<ITool, AmbiguityResolutionTool>();
            builder.Services.AddScoped<AmbiguityResolutionTool>();
            builder.Services.AddScoped<ITool, AnomalyDetectionTool>();
            builder.Services.AddScoped<AnomalyDetectionTool>();
            builder.Services.AddScoped<ITool, DataQualityCheckTool>();
            builder.Services.AddScoped<DataQualityCheckTool>();
            builder.Services.AddScoped<ITool, ComparativeAnalysisTool>();
            builder.Services.AddScoped<ComparativeAnalysisTool>();
            builder.Services.AddScoped<ITool, DataRelationshipDiscoveryTool>();
            builder.Services.AddScoped<DataRelationshipDiscoveryTool>();
            //builder.Services.AddScoped<ITool, ForecastingTool>();
            //builder.Services.AddScoped<ForecastingTool>();
            builder.Services.AddScoped<ITool, GoalDecompositionTool>();
            builder.Services.AddScoped<GoalDecompositionTool>();
            builder.Services.AddScoped<ITool, NaturalLanguageSummaryTool>();
            builder.Services.AddScoped<NaturalLanguageSummaryTool>();
            builder.Services.AddScoped<ITool, RootCauseAnalysisTool>();
            builder.Services.AddScoped<RootCauseAnalysisTool>();
            builder.Services.AddScoped<ITool, SemanticGlossaryTool>();
            builder.Services.AddScoped<SemanticGlossaryTool>();
            builder.Services.AddScoped<KpiSuggestionTool>();
            builder.Services.AddScoped<ITool, InsightGenerationTool>();
            builder.Services.AddScoped<InsightGenerationTool>();
            builder.Services.AddScoped<ITool, VisualIntelligenceTool>();
            builder.Services.AddScoped<VisualIntelligenceTool>();
            builder.Services.AddScoped<ITool, ViewHydrationTool>();
            builder.Services.AddScoped<ViewHydrationTool>();
            builder.Services.AddScoped<FilterHydrationService>();
            builder.Services.AddScoped<IconSelectionTool>();

            // Phase 4: Ontology-aware tools
            builder.Services.AddScoped<ITool, ConceptResolutionTool>();
            builder.Services.AddScoped<ConceptResolutionTool>();
            builder.Services.AddScoped<ITool, OntologyTraversalTool>();
            builder.Services.AddScoped<OntologyTraversalTool>();
            builder.Services.AddScoped<ITool, ClarificationTool>();
            builder.Services.AddScoped<ClarificationTool>();

            builder.Services.AddScoped<ToolRegistry>();


            // --- 3. Register Agents and Orchestrator ---

            builder.Services.AddScoped<SqlGenerationAgent>();
            builder.Services.AddScoped<OutputSelectorAgent>();



            // for Hub
            builder.Services.AddScoped<SqlAgent>();
            builder.Services.AddScoped<IAgentCommand, ProfilingAgent>();
            builder.Services.AddScoped<IAgentCommand, ExplorationAgentCommand>();
            builder.Services.AddScoped<WidgetAgent>();



            builder.Services.AddScoped<IAgentCommand, DashboardSuggestionAgent>();
            builder.Services.AddScoped<VisualizationAgent>();


            // Register the orchestrator itself. It depends on the collection of agents.
            builder.Services.AddScoped<AgentOrchestrator>();
            builder.Services.AddScoped<SearchOrchestrator>();
            builder.Services.AddScoped<WidgetOrchestrator>();
            builder.Services.AddScoped<IntelligenceDispatcher>();
            builder.Services.AddScoped<DashboardOrchestrator>();
            builder.Services.AddScoped<Valuepulse.Backend.Agents.Agents.Dashboard.DashboardAnalyst>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Hubs.Dashboard.DashboardBusinessContextService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Hubs.ChatAnswerContextService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Hubs.ChatResearchService>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Hubs.DeepResearchStore>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Hubs.DeepResearchAccess>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Hubs.PulseIqFeedbackService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Hubs.VerifiedAnswerService>();
            // scheduled PulseIQ questions that send their answer (one Hangfire recurring job per task)
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ScheduledAi.IScheduledAiStore, ValuePulse.Backend.API.Services.ScheduledAi.ArangoScheduledAiStore>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ScheduledAi.IScheduledAiAnswerer, ValuePulse.Backend.API.Services.ScheduledAi.OrchestratorScheduledAiAnswerer>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ScheduledAi.IScheduledAiDelivery, ValuePulse.Backend.API.Services.ScheduledAi.CollabScheduledAiDelivery>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ScheduledAi.IScheduledAiJobs, ValuePulse.Backend.API.Services.ScheduledAi.HangfireScheduledAiJobs>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ScheduledAi.ScheduledAiTaskService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ScheduledAi.ScheduledAiTaskRunner>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Hubs.PulseIqInsightsService>();
            builder.Services.AddScoped<PlannerAgent>();
            builder.Services.AddScoped<IAgentResponseMapper, AgentResponseMapper>();

            //sqlglot for query validation etc...
            builder.Services.AddHttpClient<SqlGlotClient>(client =>
            {
                // SqlGlot:BaseUrl (local dev runs it on http://localhost:8000)
                client.BaseAddress = new Uri(builder.Configuration["SqlGlot:BaseUrl"] ?? "http://localhost:8000");
            });


            // DecisionIQ: optimisation scenarios on certified ontologies; solver service = decisioniq_api (PuLP + HiGHS)
            builder.Services.AddHttpClient<ValuePulse.Backend.API.Services.DecisionIq.DecisionIqClient>(client =>
            {
                client.BaseAddress = new Uri((builder.Configuration["DecisionIq:BaseUrl"] ?? "http://localhost:8001").TrimEnd('/') + "/");
                // a run can include a serverless GPU job (cuOpt on Databricks) that takes minutes to start
                client.Timeout = TimeSpan.FromMinutes(30);
            });
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.DecisionIq.DecisionIqService>();
            // Natural voices for agents: local text-to-speech sidecar (backend/voice_api); the address defaults in code
            builder.Services.AddHttpClient<ValuePulse.Backend.API.Services.Voice.VoiceClient>(client =>
            {
                client.BaseAddress = new Uri((builder.Configuration["Voice:BaseUrl"] ?? "http://localhost:8765").TrimEnd('/') + "/");
                client.Timeout = TimeSpan.FromMinutes(6); // the first line after a start loads the model
            });
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Voice.VoiceService>();
            // Composable engines (Trino / Dremio / DuckDB) reading Iceberg REST catalogs with vended credentials
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.Engines.CatalogTokenBroker>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Engines.ComposableEngineService>();
            // System health: checks run only when asked and are cached in memory; no hosted service
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.SystemHealth.SystemHealthCache>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.SystemHealth.IHealthSources, ValuePulse.Backend.API.Services.SystemHealth.HealthSources>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.SystemHealth.SystemHealthService>();

            builder.Services.AddScoped<KpiGeneratorAgent>();
            builder.Services.AddScoped<ColumnClassifierAgent>();
            builder.Services.AddScoped<GlossaryGeneratorAgent>();
            builder.Services.AddScoped<SemanticDiscoveryAgent>();

            builder.Services.AddScoped<ProfilingQueryGeneratorAgent>();
            builder.Services.AddSingleton<DialectProviderFactory>();

            builder.Services.AddScoped<PostgresRepository>();
            builder.Services.AddScoped<MySQLRepository>();
            builder.Services.AddScoped<ClickHouseRepository>();
            // MariaDB and ClickHouse repositories refuse writes, DDL and multi-statement SQL in plain words before the engine sees them
            ValuePulse.Backend.Repository.Helper.ReadOnlyQueryCheck.Guard = (sql, platform) => ValuePulse.Backend.API.Hubs.ReadOnlySqlGuard.Check(sql, platform);
            builder.Services.AddScoped<OracleRepository>();
            builder.Services.AddScoped<SQLServerRepository>();
            builder.Services.AddScoped<DatabricksRepository>();
            builder.Services.AddScoped<SnowflakeRepository>();
            builder.Services.AddScoped<BigQueryRepository>();

            builder.Services.AddScoped<ConnectionTester>();

            // background metadat jobs
            builder.Services.AddHostedService<KpiValidationJob>();
            builder.Services.AddHostedService<KpiQueryTesterJob>();

            //builder.Services.AddHostedService<ProfilingJob>();
            //builder.Services.AddHostedService<QualityProfileSchedulerService>();
            //builder.Services.AddHostedService<ProfilingTaskExecutorService>();

            builder.Services.AddScoped<QualityJobService>();



            // data quality
            builder.Services.AddScoped<DQRuleSuggesterAgent>();

            // data glossary
            builder.Services.AddScoped<GlossaryGenerationService>();


            //semantic view
            builder.Services.AddSingleton<IBackgroundTaskQueue, BackgroundTaskQueue>();
            builder.Services.AddHostedService<BackgroundWorker>();
            builder.Services.AddScoped<ISemanticViewService, SemanticViewService>();
            builder.Services.AddScoped<ISemanticViewRepository, ArangoSemanticViewRepository>();
            builder.Services.AddScoped<OssieSemanticsService>();

            builder.Services.AddScoped<ISemanticJobScheduler, HangfireSemanticJobScheduler>();
            builder.Services.AddTransient<SemanticJobService>();
            builder.Services.AddScoped<IRelationshipDiscoveryService, RelationshipDiscoveryService>();
            builder.Services.AddScoped<IOntologyGenerationService, OntologyGenerationService>();
            builder.Services.AddScoped<IOntologyAgent, OntologyAgent>();
            builder.Services.AddScoped<OntologyPersistService>();
            builder.Services.AddScoped<OntologyGrounding>();
            builder.Services.AddScoped<OntologyEditService>();
            builder.Services.AddScoped<OntologyBranchService>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.SharedObjects.SharedObjectLimits>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.SharedObjects.ISharedObjectCatalog, ValuePulse.Backend.API.Services.SharedObjects.ArangoSharedObjectCatalog>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.SharedObjects.ISharedObjectRunner, ValuePulse.Backend.API.Services.SharedObjects.PulseIqSharedObjectRunner>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.SharedObjects.SharedObjectService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.SharedObjects.SharedObjectAnswer>();
            builder.Services.AddScoped<PolicyRuleExtractor>();
            builder.Services.AddScoped<IOntologyIriService, OntologyIriService>();
            builder.Services.AddScoped<IOntologySerializationService, OntologySerializationService>();
            builder.Services.AddScoped<IOntologySparqlService, OntologySparqlService>();
            builder.Services.AddScoped<IOntologyShaclService, OntologyShaclService>();
            builder.Services.AddScoped<IOntologyReasoningService, OntologyReasoningService>();
            builder.Services.AddScoped<IOntologyGraphExplorerService, OntologyGraphExplorerService>();
            // the object explorer reads through the same scoped instance (same viewer, same engine)
            builder.Services.AddScoped<ValuePulse.Backend.API.Service.IObjectExplorerQueries>(sp => (OntologyGraphExplorerService)sp.GetRequiredService<IOntologyGraphExplorerService>());
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ObjectExplorer.ObjectExplorerService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.AppBuilder.AppBuilderService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.ObjectExplorer.IExplorerReadCheck, ValuePulse.Backend.API.Services.ObjectExplorer.ExplorerReadCheck>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.OntologyActions.OntologyActionService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Mcp.McpApprovalService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.OntologyAutomations.OntologyAutomationService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.BoardDelivery.BoardDeliveryService>();
            builder.Services.AddHttpClient<ValuePulse.Backend.API.Services.BoardDelivery.DeckRenderer>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.BiCalculations.CalcAssistant>();


            builder.Services.AddScoped<SemanticInferenceService>();


            builder.Services.Configure<AiOrchestratorOptions>(
                builder.Configuration.GetSection("AiOrchestrator")
            );


            // enterprise search            
            builder.Services.AddScoped<AiOrchestratorService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Hubs.PulseSupervisor>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Hubs.ProductCoverageService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Service.AnswerComposer>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Service.WorkAgent>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Connectors.ConnectorService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Connectors.ConnectorAgent>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Connectors.AttentionService>();
            builder.Services.AddScoped<InternalSearchService>();

            builder.Services.AddScoped<SearchIndexerService>();
            builder.Services.AddScoped<SearchResultsHydrator>();



            // 1. Bind Options
            builder.Services.Configure<ExternalSearchOptions>(builder.Configuration.GetSection("ExternalSearch"));

            // 2. Register HttpClient & Service
            builder.Services.AddHttpClient();
            builder.Services.AddScoped<ExternalSearchService>();

            // 3. Register your Service
            builder.Services.AddScoped<ExternalSearchService>();
            builder.Services.AddScoped<OpenAISearch>();
            builder.Services.AddScoped<ClaudeWebSearch>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Company.IndustryDomainGenerator>();

            // Register Configuration Options
            builder.Services.Configure<QdrantOptions>(builder.Configuration.GetSection("Qdrant"));
            builder.Services.AddScoped<DataQualityRuleGeneratorService>();
            builder.Services.AddScoped<IDqRuleSuggestionOrchestrator>(sp => sp.GetRequiredService<DataQualityRuleGeneratorService>());
            builder.Services.AddScoped<DataQualityService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Service.ValueDictionaryService>();
            builder.Services.AddScoped<RepositoryService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Data.WriteBackService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Data.PublishedLineageService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.DecisionIq.DecisionIqPublisher>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.DecisionIq.DecisionIqAgent>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.DecisionIq.DecisionIqSolvers>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Platform.PlatformServicesService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Data.QueryEstimateService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Collab.CollabService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Collab.CollabAvailabilityService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Collab.CollabMailService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Collab.CollabChatService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Collab.CollabHuddleService>();
            builder.Services.AddHostedService<ValuePulse.Backend.API.Services.Collab.CollabHuddleWorker>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Collab.CollabOrgService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Agents.AgentEventService>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.Agents.AgentPurgeThrottle>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.Agents.AgentRunRecorder>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Agents.AgentPracticeService>();
            builder.Services.AddHostedService<ValuePulse.Backend.API.Services.Agents.AgentScheduleWorker>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkIq.AgentContentService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Mcp.AgentToolService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Collab.CollabAgentService>();
            builder.Services.AddHostedService<ValuePulse.Backend.API.Services.Collab.CollabAgentWorker>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Collab.IAgentMemory, ValuePulse.Backend.API.Services.Collab.CeremonyAgentMemory>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Collab.CeremonyService>();
            builder.Services.AddHostedService<ValuePulse.Backend.API.Services.Collab.CeremonyWorker>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkTracker.IWorkLinkTargets, ValuePulse.Backend.API.Services.WorkTracker.WorkLinkTargets>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkTracker.IAgentRecordings, ValuePulse.Backend.API.Services.WorkTracker.AgentRecordings>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkTracker.AgentWorkService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkTracker.WorkTrackerService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.WorkTracker.WorkSourceService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Vault.VaultService>();
            builder.Services.AddSingleton<ValuePulse.Backend.API.Services.Collab.CollabChatIndexer>();
            builder.Services.AddHostedService<ValuePulse.Backend.API.Services.Collab.CollabSnoozeWorker>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Collab.CollabRecordingService>();
            builder.Services.AddScoped<ValuePulse.Backend.API.Services.Data.SheetToTableService>();
            builder.Services.AddScoped<RepositoryQualityLoader>();
            builder.Services.AddScoped<BoardFilteringService>();



            // 1. Configure Options
            builder.Services.Configure<QdrantOptions>(builder.Configuration.GetSection("Qdrant"));

            // 2. Register HttpClients (The services look for these specific names)
            builder.Services.AddHttpClient("QdrantClient");
            builder.Services.AddHttpClient("QdrantHybridClient");

            // 3. Register the Services
            builder.Services.AddSingleton<QdrantVectorService>();
            builder.Services.AddSingleton<QdrantHybridService>();


            //jobs 
            // Product Jobs
            builder.Services.AddScoped<ProductJobService>();
            builder.Services.AddScoped<WorkflowSampleSeedService>();
            builder.Services.AddScoped<DQProfileSeedService>();
            builder.Services.AddScoped<KpiRegenerationSeedService>();
            builder.Services.AddScoped<IProductJobScheduler, HangfireProductJobScheduler>();

            // BI Dashboard Jobs
            builder.Services.AddScoped<DashboardJobService>();
            builder.Services.AddScoped<IDashboardJobScheduler, HangfireDashboardJobScheduler>();

            // Table Jobs (from earlier)
            builder.Services.AddScoped<TablePipelineService>();
            builder.Services.AddScoped<ITableJobScheduler, HangfireTableJobScheduler>();

            builder.Services.AddScoped<ColumnClassifierAgent>();
            builder.Services.AddScoped<KpiGeneratorAgent>();
            builder.Services.AddScoped<ProfilingQueryGeneratorAgent>();

            //Airflow CLient for Jobs
            builder.Services.AddScoped<AirflowApiClient>();


            builder.Services.AddSingleton<IJobRequestQueue<ConnectionPost>, JobRequestQueue<ConnectionPost>>();
            builder.Services.AddScoped<MetadataJobRunnerService>();
            builder.Services.AddHostedService<BackgroundJobProcessor>();

            // Register AzureKeyVaultService
            builder.Services.AddSingleton<IAzureKeyVaultService>(provider => new AzureKeyVaultService("https://valuepulsevault.vault.azure.net/"));


            builder.Services.Configure<ArangoOptions>(builder.Configuration.GetSection("Arango"));



            builder.Services.AddSingleton<ArangoGraphService>(sp =>
            {
                var options = sp.GetRequiredService<IOptions<ArangoOptions>>().Value;
                var logger = sp.GetRequiredService<ILogger<ArangoGraphService>>();
                return new ArangoGraphService(
                    options.serverUrl,
                    options.dbName,
                    options.username,
                    options.password,
                    logger
                );
            });


            builder.Services.AddScoped<PostgresRepository>();

            builder.Services.AddApplicationInsightsTelemetry(options =>
            {
                options.EnableDependencyTrackingTelemetryModule = true;
                options.EnableAdaptiveSampling = true;
            });

            builder.Services.AddValuePulseBffAuthentication(builder.Configuration);

            builder.Services.Configure<GoogleAuthOptions>(builder.Configuration.GetSection(GoogleAuthOptions.SectionName));
            builder.Services.Configure<GitHubAuthOptions>(builder.Configuration.GetSection(GitHubAuthOptions.SectionName));
            builder.Services.Configure<MicrosoftAuthOptions>(builder.Configuration.GetSection(MicrosoftAuthOptions.SectionName));
            builder.Services.Configure<AuthProvisioningOptions>(builder.Configuration.GetSection(AuthProvisioningOptions.SectionName));
            builder.Services.Configure<HangfireDashboardOptions>(builder.Configuration.GetSection(HangfireDashboardOptions.SectionName));

            builder.Services.AddHttpClient("github-auth", (sp, client) =>
            {
                var ua = sp.GetRequiredService<IOptions<GitHubAuthOptions>>().Value.UserAgent;
                if (!string.IsNullOrWhiteSpace(ua))
                    client.DefaultRequestHeaders.UserAgent.ParseAdd(ua);
            });

            builder.Services.AddScoped<IUserExternalSignInOrchestrator, UserExternalSignInOrchestrator>();
            builder.Services.AddSingleton<IGoogleIdTokenValidator, GoogleIdTokenValidator>();
            builder.Services.AddSingleton<IAccessTokenIssuer, AccessTokenIssuer>();
            builder.Services.AddSingleton<IGithubAccessTokenValidator, GithubAccessTokenValidator>();
            builder.Services.AddSingleton<IMicrosoftIdTokenValidator, MicrosoftIdTokenValidator>();
            builder.Services.AddScoped<IGoogleSignInService, GoogleSignInService>();
            builder.Services.AddScoped<IGithubSignInService, GithubSignInService>();
            builder.Services.AddScoped<IMicrosoftSignInService, MicrosoftSignInService>();

            // Arrow query results (canvas grid): gzip at the fastest level; text columns shrink several times
            builder.Services.AddResponseCompression(o =>
            {
                o.EnableForHttps = true;
                o.MimeTypes = new[] { ValuePulse.Backend.API.Services.Data.ArrowResults.ContentType };
                o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
            });
            builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
            var app = builder.Build();

            // first in the pipeline: an unhandled exception never reaches the developer exception page
            ValuePulse.Backend.API.Services.SafeErrorResponses.UseSafeErrorResponses(app);

            // every SQL run on a customer connection goes to the audit log (who, channel, connection, rows, success, SQL)
            ValuePulse.Backend.API.Services.ResourceGrants.AuditRetention.Services = app.Services;
            ValuePulse.Backend.API.Services.Backoffice.BillingJobs.Services = app.Services;
            ValuePulse.Backend.Repository.QueryAudit.Sink = async (request, rows, ok, sql) =>
            {
                using var scope = app.Services.CreateScope();
                var log = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.AccessEventLog>();
                var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext;
                long? userId = long.TryParse(request.UserId, out var u) ? u
                    : long.TryParse(http?.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var hu) ? hu : null;
                var detail = ValuePulse.Backend.API.Services.ResourceGrants.AgentActionScope.QueryDetail(sql ?? request.Input ?? "", request.TableName, request.ProductId);
                await log.WriteAsync(request.AuditCompanyId!.Value, "Connection", request.AuditConnectionId?.ToString() ?? "-", userId, "query.run", ok, ok ? "ok" : "failed",
                    detail: detail, collapse: false, rows: rows);
            };

            // connection credentials: secrets encrypted at rest with the Data Protection key ring (sealed in the EF
            // conversion); rows saved before this are sealed once here
            {
                var secretProtector = app.Services.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>()
                    .CreateProtector("ValuePulse.ConnectionSecrets.v1");
                ValuePulse.Backend.Repository.ConnectionSecretCipher.Protect = s => Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.Protect(secretProtector, s);
                ValuePulse.Backend.Repository.ConnectionSecretCipher.Unprotect = s => Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.Unprotect(secretProtector, s);
                var cipherLog = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("ConnectionSecrets");
                ValuePulse.Backend.Repository.ConnectionSecretCipher.Warn = m => cipherLog.LogWarning("{Message}", m);
                try
                {
                    using var sealScope = app.Services.CreateScope();
                    var sealDb = sealScope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
                    var sealedCount = 0;
                    foreach (var c in sealDb.Connections.ToList())
                    {
                        if (!ValuePulse.Backend.Repository.ConnectionSecretCipher.HasPlainSecrets(c.Auth)) continue;
                        sealDb.Entry(c).Property(x => x.Auth).IsModified = true;
                        sealedCount++;
                    }
                    if (sealedCount > 0) sealDb.SaveChanges();
                    if (sealedCount > 0) cipherLog.LogInformation("Encrypted the stored secrets of {Count} connection(s)", sealedCount);
                }
                catch (Exception ex) { cipherLog.LogError(ex, "Encrypting stored connection secrets failed"); }
            }

            // the catalog's keyword index (ArangoSearch) for enterprise search; built in the background, scans are used until it is ready
            _ = Task.Run(() => app.Services.GetRequiredService<ArangoGraphService>().EnsureCatalogSearchAsync());

            if (!app.Environment.IsDevelopment() || app.Configuration.GetValue("ForwardedHeaders:Enabled", false))
                app.UseForwardedHeaders();
            if (!app.Environment.IsDevelopment())
            {
                app.UseHsts();
                app.UseHttpsRedirection();
            }

            // Governance: CollabIQ became its own permission area. Roles that had it through WorkIQ Access keep it
            // (added once per role: a role that already has a "collabiq" entry, even empty, is left as the admin set it).
            try
            {
                using var startupScope = app.Services.CreateScope();
                var startupDb = startupScope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
                var changed = 0;
                foreach (var role in startupDb.Roles.ToList())
                {
                    var sc = role.Scopes ?? new Dictionary<string, List<string>>();
                    if (sc.ContainsKey("collabiq") || !(sc.TryGetValue("workiq", out var wq) && wq.Contains("workiqAccess"))) continue;
                    role.Scopes = new Dictionary<string, List<string>>(sc) { ["collabiq"] = new() { "collabAccess", "collabCompanion" } };
                    changed++;
                }
                // PulseIQ became its own area too: roles that could chat with products keep PulseIQ, web search and apps
                var pulse = 0;
                foreach (var role in startupDb.Roles.ToList())
                {
                    var sc = role.Scopes ?? new Dictionary<string, List<string>>();
                    if (sc.ContainsKey("pulseiq") || !(sc.TryGetValue("products", out var pr) && pr.Contains("productAIChat"))) continue;
                    role.Scopes = new Dictionary<string, List<string>>(sc) { ["pulseiq"] = new() { "pulseiqAccess", "pulseiqWeb", "pulseiqConnectors" } };
                    pulse++;
                }
                var approvals = ValuePulse.Backend.API.Services.Approvals.ApprovalPermissionBackfill.Apply(startupDb.Roles.ToList());
                if (changed + pulse + approvals > 0) startupDb.SaveChanges();
                Console.WriteLine($"Governance: CollabIQ permissions added to {changed} role(s) that had WorkIQ access; PulseIQ to {pulse} with product AI chat; 'Approve agent requests' to {approvals} company admin role(s).");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Governance: CollabIQ backfill skipped: {ex.Message}");
            }

            // Use security headers
            app.Use(async (context, next) =>
            {
                // Determine the host for the WebSocket connection.
                var wsScheme = context.Request.IsHttps ? "wss" : "ws";
                var host = context.Request.Host;

                context.Response.Headers["Content-Security-Policy"] =
                    "default-src 'self'; " +

                    // wwwroot/auth-demo: Google GIS, MSAL CDN, GitHub OAuth + API; Entra token endpoints
                    $"connect-src 'self' {wsScheme}://{host} https://cdn.jsdelivr.net https://unpkg.com " +
                    "https://oauth2.googleapis.com https://www.googleapis.com https://accounts.google.com " +
                    "https://login.microsoftonline.com https://login.live.com https://alcdn.msauth.net " +
                    "https://github.com https://api.github.com; " +

                    // GIS + MSAL loaders; OAuth auth-demo (/wwwroot/auth-demo)
                    "script-src 'self' 'unsafe-inline' 'unsafe-eval' https://cdn.tailwindcss.com https://cdn.jsdelivr.net https://unpkg.com " +
                    "https://accounts.google.com https://alcdn.msauth.net; " +

                    "frame-src 'self' https://accounts.google.com https://login.microsoftonline.com; " +

                    // Added https://unpkg.com here (some Vue UI libraries load styles from there)
                    "style-src 'self' 'unsafe-inline' " +
                    "https://cdn.tailwindcss.com " +
                    "https://cdn.jsdelivr.net " +
                    "https://fonts.googleapis.com " +
                    "https://unpkg.com; " +

                    "img-src 'self' data:; " +

                    // Added https://unpkg.com here (for icons/fonts loaded via Vue libraries)
                    "font-src 'self' https://fonts.gstatic.com https://cdn.jsdelivr.net https://unpkg.com; " +

                    "object-src 'none';";

                context.Response.Headers.Append("Referrer-Policy", "no-referrer");
                context.Response.Headers.Append("Strict-Transport-Security", "max-age=31536000; includeSubDomains; preload");

                await next();
            });

            // Development: how long each PulseBI request takes (diagnosing slow board loads)
            if (app.Environment.IsDevelopment())
                app.Use(async (context, next) =>
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    await next();
                    var path = context.Request.Path.Value ?? "";
                    if (path.StartsWith("/bi", StringComparison.OrdinalIgnoreCase))
                        app.Logger.LogInformation("TIMING {Method} {Path}{Query} -> {Status} in {Ms} ms",
                            LogSafe.Clean(context.Request.Method), path, LogSafe.Clean(context.Request.QueryString), context.Response.StatusCode, watch.ElapsedMilliseconds);
                });

            // Routing must precede CORS so preflight + credentials policies apply to endpoints correctly.
            app.UseResponseCompression();
            app.UseRouting();
            app.UseCors();
            // cross-site request forgery defence: cookie-session requests that change something must come from our own origins
            app.UseMiddleware<OriginGateMiddleware>();

            // MCP clients learn where to authenticate from the 401 (RFC 9728)
            app.Use(async (ctx, next) =>
            {
                if (ctx.Request.Path.StartsWithSegments("/mcp"))
                    ctx.Response.OnStarting(() =>
                    {
                        if (ctx.Response.StatusCode == StatusCodes.Status401Unauthorized)
                            ctx.Response.Headers.WWWAuthenticate = $"Bearer resource_metadata=\"{ctx.Request.Scheme}://{ctx.Request.Host}/.well-known/oauth-protected-resource/mcp\"";
                        return Task.CompletedTask;
                    });
                await next();
            });
            app.UseAuthentication();
            // an agent over its daily budget gets the reason, not a server error
            app.Use(async (ctx, next) =>
            {
                try { await next(); }
                catch (ValuePulse.Backend.API.Services.Auth.AiBudgetExceededException ex) when (!ctx.Response.HasStarted)
                {
                    ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    await ctx.Response.WriteAsJsonAsync(new { message = ex.Message });
                }
            });
            // every write an AI agent makes is in the audit log; before authorization, so refusals are too
            ValuePulse.Backend.API.Services.ResourceGrants.AgentAudit.UseAuthorizationWithAgentAudit(app);
            app.UseRateLimiter();
            app.UseMiddleware<ValuePulse.Backend.API.Services.Auth.SupportSessionGuard>(); // ends provider support visits on time or revoke
            app.UseMiddleware<ValuePulse.Backend.API.Services.Auth.Mfa.MfaGateMiddleware>();

            app.UseHangfireDashboard("/hangfire", new DashboardOptions
            {
                Authorization = new[] { new HangfireBasicAuthAuthorizationFilter() },
            });

            // WorkIQ: local drive copied to the cloud connection (each company at its own interval)
            // the audit log is kept Audit:RetentionDays (default 365 days)
            RecurringJob.AddOrUpdate("audit-retention", () => ValuePulse.Backend.API.Services.ResourceGrants.AuditRetention.PurgeAsync(), Cron.Daily(3));
            // chargeback: freeze last month's usage and charges for every organisation on the 1st
            RecurringJob.AddOrUpdate("billing-month-close", () => ValuePulse.Backend.API.Services.Backoffice.BillingJobs.CloseLastMonthAsync(), "0 2 1 * *");
            RecurringJob.AddOrUpdate<ValuePulse.Backend.API.Services.WorkIq.WorkIqService>(
                "workiq-cloud-sync", s => s.SyncAllAsync(), "*/5 * * * *");
            RecurringJob.AddOrUpdate<QualityJobService>(
                    "dq-scheduler",
                    s => s.PollAndEnqueueScheduledProfilesAsync(),
                    Cron.Hourly());

            // Quality report retention: drop histogram detail after its period, delete reports after theirs (reports only)
            RecurringJob.AddOrUpdate<QualityJobService>(
                    "dq-report-retention",
                    s => s.ApplyReportRetentionAsync(),
                    Cron.Daily(3));

            // Ontology automations: run the monitors that are due (each as the person who set it up)
            RecurringJob.AddOrUpdate<ValuePulse.Backend.API.Services.OntologyAutomations.OntologyAutomationService>(
                    "ontology-automations",
                    s => s.RunDueAsync(),
                    "*/5 * * * *");
            // PulseBI: KPI alerts and emailed dashboards that are due, each run as the person who set it up
            RecurringJob.AddOrUpdate<ValuePulse.Backend.API.Services.BoardDelivery.BoardDeliveryService>(
                "board-deliveries", s => s.RunDueAsync(), "*/5 * * * *");

            // Microsoft Entra directories: accounts disabled there and changes to linked groups, between sign-ins
            RecurringJob.AddOrUpdate<ValuePulse.Backend.API.Services.EntraId.EntraDirectorySync>(
                "entra-directory-sync", s => s.SyncAllAsync(), "*/15 * * * *");
            RecurringJob.AddOrUpdate<ValuePulse.Backend.API.Services.EntraId.GoogleWorkspaceSync>(
                "google-directory-sync", s => s.SyncAllAsync(), "7,22,37,52 * * * *");

            // Reconcile jobs stuck in Running/Queued (process restart, abandoned, or deleted Hangfire jobs).
            RecurringJob.AddOrUpdate<JobStatusSweeperService>(
                    "job-status-sweeper",
                    s => s.ReconcileStaleJobsAsync(),
                    Cron.MinuteInterval(10));

            // the API description: open in Development, for signed-in callers (people and integrations) elsewhere
            if (app.Environment.IsDevelopment()) app.MapOpenApi();
            else app.MapOpenApi().RequireAuthorization();

            // liveness for load balancers and the deploy scripts (no data, no auth)
            app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
            app.MapHub<AgentHub>("/hub/AgentHub", ValuePulse.Backend.API.Services.HubTimeouts.Apply);
            app.MapHub<DashboardHub>("/hub/DashboardHub");
            // the home page's PulseIQ chat runs on the search hub, so it gets the same long-poll timing as the agent hub
            app.MapHub<SearchHub>("/hubs/search", ValuePulse.Backend.API.Services.HubTimeouts.Apply);
            app.MapHub<ValuePulse.Backend.API.Services.Collab.CollabHub>("/hubs/collab");


            app.MapControllers();

            app.UseStaticFiles();

            app.Run();
        }

        /// <summary>Provider ids from <c>AiProviderCatalog</c>.</summary>
        internal const string AnthropicProviderId = "bkx4e4x0gr";
        internal const string AzureProviderId = "6yv9ofkjoi";

        /// <summary>Claude API key: <c>Anthropic:ApiKey</c> config (user-secrets / Key Vault), else the <c>ANTHROPIC_API_KEY</c> env var.</summary>
        internal static string? ResolveAnthropicApiKey(IConfiguration configuration)
        {
            var configured = configuration["Anthropic:ApiKey"];
            return string.IsNullOrWhiteSpace(configured) ? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY") : configured;
        }

        /// <summary>
        /// Trim and strip trailing slashes — <see cref="Microsoft.AspNetCore.Cors.Infrastructure.CorsPolicyBuilder.WithOrigins"/>
        /// rejects values like <c>https://app.example.com/</c>.
        /// </summary>
        private static string[] NormalizeCorsOrigins(string[]? origins)
        {
            if (origins is not { Length: > 0 })
                return [];

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            foreach (var o in origins)
            {
                if (string.IsNullOrWhiteSpace(o))
                    continue;
                var n = o.Trim().TrimEnd('/');
                if (n.Length == 0 || !seen.Add(n))
                    continue;
                list.Add(n);
            }

            return list.ToArray();
        }
    }
}
