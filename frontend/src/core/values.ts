/**
 * Shared values across the project.
 * Stores constants & configurations.
 */
import type { ECharts } from "echarts";

export const $V = {
    /** Application short word used as alias or id. */
    appSlang: "vp",
    /** Safe string Separator */
    separator: "\x1F",
    /** App wide network call status. */
    fetching: false,
    /** Root element font size used to convert rem to px. */
    rootFontSize: parseFloat(getComputedStyle(document.documentElement).fontSize) || 16,
    /** Key and values in LocalStorage */
    storage: {
        theme_dark: false,
        theme_system: true,
        token_access: undefined as undefined | string,
        token_refresh: undefined as undefined | string,
    },
    /** Current logged user */
    user: {
        loggingOut: false,
        logged: false,
        me: {} as VPTypeUsers.UserFull,
        role: undefined as undefined | VPTypeRoles.RoleFull,
    },
    /** Document delegated events store. */
    events: { element: document, types: {} } as VPTypeApp.EventsStore,
    /** List of chart instances */
    charts: new Map() as Map<string, ECharts>,
    /** Maps resurces and instances */
    maps: {
        // an empty map opens on the world, not a street (points re-frame it)
        zoom: 2,
        center: [30, -20] as L.LatLngExpression,
        instances: new Map() as Map<
            string,
            {
                map: L.Map;
                light: L.Layer;
                dark: L.Layer;
            }
        >,
        /**
         * Esri raster basemaps: English labels everywhere (OpenStreetMap's own tiles label each place in its local
         * language, so China and Japan read in Chinese and Japanese), and no API key (CARTO now watermarks every
         * tile "API KEY REQUIRED" without one). The grey canvases come as a base and a separate label layer, so the
         * labels stay crisp over the data. Esri asks for attribution, shown on each map. For heavy production
         * traffic, point these at a hosted tile service with an English style (MapTiler, Stadia, Esri with a key).
         */
        tiles: {
            light: {
                url: "https://server.arcgisonline.com/ArcGIS/rest/services/Canvas/World_Light_Gray_Base/MapServer/tile/{z}/{y}/{x}",
                labels: "https://server.arcgisonline.com/ArcGIS/rest/services/Canvas/World_Light_Gray_Reference/MapServer/tile/{z}/{y}/{x}",
                options: {
                    maxZoom: 16,
                    attribution:
                        'Tiles &copy; <a href="https://www.esri.com" target="_blank">Esri</a>, HERE, Garmin, &copy; OpenStreetMap contributors',
                },
            },
            dark: {
                url: "https://server.arcgisonline.com/ArcGIS/rest/services/Canvas/World_Dark_Gray_Base/MapServer/tile/{z}/{y}/{x}",
                labels: "https://server.arcgisonline.com/ArcGIS/rest/services/Canvas/World_Dark_Gray_Reference/MapServer/tile/{z}/{y}/{x}",
                options: {
                    maxZoom: 16,
                    attribution:
                        'Tiles &copy; <a href="https://www.esri.com" target="_blank">Esri</a>, HERE, Garmin, &copy; OpenStreetMap contributors',
                },
            },
            /** roads and places, Tableau's "Streets" */
            streets: {
                url: "https://server.arcgisonline.com/ArcGIS/rest/services/World_Street_Map/MapServer/tile/{z}/{y}/{x}",
                labels: undefined as string | undefined,
                options: {
                    maxZoom: 19,
                    attribution:
                        'Tiles &copy; <a href="https://www.esri.com" target="_blank">Esri</a>, HERE, Garmin, USGS, &copy; OpenStreetMap contributors',
                },
            },
            /** aerial imagery with borders and place names on top, Tableau's "Satellite" */
            satellite: {
                url: "https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}",
                labels: "https://server.arcgisonline.com/ArcGIS/rest/services/Reference/World_Boundaries_and_Places/MapServer/tile/{z}/{y}/{x}",
                options: {
                    maxZoom: 19,
                    attribution:
                        'Tiles &copy; <a href="https://www.esri.com" target="_blank">Esri</a>, Maxar, Earthstar Geographics',
                },
            },
            /** sea floor and coasts, for maritime and coastal data */
            ocean: {
                url: "https://server.arcgisonline.com/ArcGIS/rest/services/Ocean/World_Ocean_Base/MapServer/tile/{z}/{y}/{x}",
                labels: "https://server.arcgisonline.com/ArcGIS/rest/services/Ocean/World_Ocean_Reference/MapServer/tile/{z}/{y}/{x}",
                options: {
                    maxZoom: 13,
                    attribution:
                        'Tiles &copy; <a href="https://www.esri.com" target="_blank">Esri</a>, GEBCO, NOAA, Garmin',
                },
            },
            /** relief and terrain, Tableau's "Outdoors" */
            terrain: {
                url: "https://server.arcgisonline.com/ArcGIS/rest/services/World_Topo_Map/MapServer/tile/{z}/{y}/{x}",
                labels: undefined as string | undefined,
                options: {
                    maxZoom: 19,
                    attribution:
                        'Tiles &copy; <a href="https://www.esri.com" target="_blank">Esri</a>, HERE, Garmin, USGS, &copy; OpenStreetMap contributors',
                },
            },
        },
    },
    /** Floatings in isolated portal. */
    floatings: {
        wrapper: null as null | HTMLElement,
        list: new Map() as Map<string, VPTypeApp.CommandNode & { children: Set<string> }>,
    },
    /** Modals and drawers in dialog. */
    dialogs: {
        wrapper: null as null | HTMLDialogElement,
        list: new Map() as Map<string, VPTypeApp.CommandNode>,
    },
    /** Toast alerts and notifications. */
    toasts: {
        wrapper: null as null | HTMLElement,
        list: new Map() as Map<string, VPTypeApp.ToastAttributes>,
    },
    /** Routes list and resolved data. */
    routes: {
        public: "http://valuepulse.ai",
        /** Resolved route parameters & status. */
        resolved: {
            route: "",
            path: "",
            args: {} as Record<string, any>,
            state: null as null | VPTypeApp.ArchetypeState<any>,
            explorer: false,
        },
        /** Web client route URLs. */
        list: {
            boCompanies: "/bo/companies", //Companies (Back Office)
            boAdmins: "/bo/admins", //Admins (Back Office)
            boUsage: "/bo/usage", //Usage per organisation (Back Office)
            boBilling: "/bo/billing", //Plans, assignments, statements (Back Office)
            threads: "/threads",
            aimodels: "/aimodels",
            aiusage: "/ai-usage",
            systemhealth: "/system-health",
            auth: "/auth",
            mfa: "/mfa",
            bi: "/bi",
            biboard: "/bi/:id",
            company: "/company",
            connections: "/connections",
            efficiency: "/efficiency",
            explorer: "/explorer",
            decisioniq: "/decisioniq",
            decisioniqproduct: "/decisioniq/:id",
            decisioniqscenario: "/decisioniq/:id/:scenario",
            governance: "/governance",
            home: "/",
            jobs: "/jobs",
            products: "/products",
            // a direct link to one product (opens its panel over the list)
            productsitem: "/products/:id",
            // a published app built on a product's ontology
            app: "/apps/:product/:id",
            repositories: "/repositories",
            roles: "/roles",
            users: "/users",
            sandboxes: "/sandboxes",
            sandboxesitem: "/sandboxes/:id",
            access: "/access",
            approvals: "/approvals",
            approvalsitem: "/approvals/:id",
            notifications: "/notifications",
            accesssection: "/access/:section",
            accessitem: "/access/:section/:id",
            workflows: "/workflows",
            collab: "/collab",
            collabapp: "/collab/:app",
            collabitem: "/collab/:app/:id",
            work: "/workiq/work",
            workmy: "/workiq/work/my",
            workinbox: "/workiq/work/inbox",
            workold: "/work",
            workprofile: "/workiq/work/people/:id",
            agentwork: "/bi/agent-work",
            agentprofile: "/agents/:id",
            workiq: "/workiq",
            workiqfile: "/workiq/file/:id",
            workiqpublic: "/w/:token",
            wiki: "/workiq/wiki",
            wikipage: "/workiq/wiki/page/:id",
            workiqmemory: "/workiq/memory",
            workiqmemorynote: "/workiq/memory/:id",
            workiqcodemaps: "/workiq/codemaps",
            workiqcodemap: "/workiq/codemaps/:id",
            workiqdrawing: "/workiq/codemaps/:id/drawing/:page",
            test: "/test",
            help: "/help", //Help & docs: the user guide shipped with this build
            helppage: "/help/:page...",
        },
    },
    /** Fixed and optional bounds. */
    sizes: {
        image: 2, //in mega bytes (MB)
        pool: {
            quick: 5000, //5 seconds
            normal: 15000, //15 seconds
            slow: 30000, //30 seconds
        },
        toast: {
            short: 10000, //10 seconds
            long: 30000, //30 seconds
        },
        chat: {
            retry: 500, //Half a second
            max: 64000, //1 minute and 4 seconds
        },
        collection: {
            skip: 0,
            limit: 48,
        },
        request: {
            fallback: 48,
            limits: [6, 12, 24, 48, 96, 192],
        },
        query: {
            fallback: 100,
            limits: [20, 50, 100, 200],
        },
        dialog: {
            fallback: "medium" as VPTypeEnums.WidthNamed,
            widths: {
                micro: "vp:max-w-72",
                tiny: "vp:max-w-sm",
                small: "vp:max-w-lg",
                medium: "vp:max-w-2xl",
                large: "vp:max-w-3xl",
                big: "vp:max-w-4xl",
                mega: "vp:max-w-5xl",
                extra: "vp:max-w-8xl",
                jumbo: "vp:max-w-9xl",
                full: "vp:max-w-full",
            },
        },
        chart: {
            series: 20,
        },
        //360 product ontology graph
        graph: {
            limits: {
                root: 10,
                branch: 10,
                instances: 96,
            },
        },
        contract: 24, //SLA contract business hours
    },
    /** Data presentation formats */
    formats: {
        /** Localized date */
        date: {
            //"Feb 29, 2024, 6:30 PM"
            long: {
                year: "numeric",
                month: "short",
                day: "2-digit",
                hour: "numeric",
                minute: "numeric",
            },
            //"Feb 29, 2024"
            short: {
                year: "numeric",
                month: "short",
                day: "2-digit",
            },
            //"Thu, Feb 29, 2024"
            mid: {
                year: "numeric",
                month: "short",
                day: "2-digit",
                weekday: "short",
            },
            //"2/29/2024"
            min: {
                year: "numeric",
                month: "numeric",
                day: "numeric",
            },
            //"2/29/24"
            fit: {
                year: "2-digit",
                month: "numeric",
                day: "numeric",
            },
            //"2/29/24, 6:30 PM"
            longtime: {
                year: "2-digit",
                month: "numeric",
                day: "numeric",
                minute: "numeric",
                second: "numeric",
            },
            //"2/29"
            small: {
                month: "numeric",
                day: "numeric",
            },
            //"29"
            nano: {
                day: "numeric",
            },
        },
    },
    /** Base64 files starts with. */
    base64: {
        images: {
            iVBORw0KGgo: "png",
            "/9j/": "jpeg",
            R0lGOD: "gif",
            TU0A: "tiff",
            SUkq: "tiff",
            UklGR: "webp",
            Qk: "bmp",
        },
    },
    /** Fallback parameter keys. */
    parameters: {
        /** URL query parameters. */
        queries: {
            limit: "limit",
            skip: "skip",
        },
    },
    /** API end-points. */
    api: {
        current: "staging" as "prototype" | "staging" | "production",

        get endpoints() {
            return this[this.current] as typeof $V.api.prototype;
        },
        get isProto() {
            return this.current == "prototype";
        },
        hub: {
            endpoints: {
                chat: "/hub/agentHub",
                search: "/hubs/search",
                dashboard: "/hub/dashboardHub",
            },
            events: {
                initialChat: "ReceiveInitialResponse",
                initialKPIs: "ReceiveInitialKpis",
                thoughtStep: "ReceiveReasoningStep",
                /** the table and the query of an answer, before its summary and chart (replaced by the full answer) */
                partialAnswer: "ReceivePartialAnswer",
                dashboardBuildStep: "ReceiveFlowState",
                dashboardPreview: "LayoutPreview",
            },
            methods: {
                chat: "ProcessUserMessage",
                search: "PerformSearch",
                semanticsGet: "GetSourceDefinitions",
                dashboardCreate: "CreateDashboard",
                sessionRestore: "RestoreSession",
                widgetChat: "ChatWithWidget",
                widgetCreate: "CreateWidget",
                widgetSync: "SyncWidgetLayouts",
                widgetUpdate: "RegenerateWidget",
                widgetSuggestions: "InitializeWidgetAnalysis",
                sqlExecute: "ExecuteRawSql",
                sqlAssist: "AssistWithSql",
            },
            prompts: {
                productIntroduction: "GIVE_ME_KPIS_OR_AN_INTRODUCTION_FOR_THIS_PRODUCT",
            },
        },
        auth: {
            github: "/bff/login/github",
            google: "/bff/login/google",
            microsoft: "/bff/login/microsoft",
            apple: "/bff/login/apple",
            logout: "/bff/logout",
        },
        prototype: {
            root: "",
            search: "/search",
            //Backoffice
            bo: {
                companies: {
                    collection: "/proto/data/bo.companies.json",
                    document: "/proto/data/bo.companies.document.json",
                },
                admins: {
                    collection: "/proto/data/bo.admins.json",
                    document: "/proto/data/bo.admins.document.json",
                },
            },
            pulseiq: {
                feedback: "/pulseiq/feedback",
                feedbackReview: "/pulseiq/feedback/:key/review",
                benchmark: "/pulseiq/benchmark",
                benchmarkItem: "/pulseiq/benchmark/:key",
                benchmarkRun: "/pulseiq/benchmark/run",
                researchSources: "/pulseiq/research/sources",
                researchPlan: "/pulseiq/research/plans/:id",
                researchApprove: "/pulseiq/research/plans/:id/approve",
                researchSave: "/pulseiq/research/plans/:id/save",
                verified: "/pulseiq/verified",
                verifiedItem: "/pulseiq/verified/:key",
                verifiedPreview: "/pulseiq/verified/preview",
                verifiedRecheck: "/pulseiq/verified/:key/recheck",
                scheduledTasks: "/pulseiq/scheduled-tasks",
                scheduledTask: "/pulseiq/scheduled-tasks/:key",
                scheduledTaskRun: "/pulseiq/scheduled-tasks/:key/run",
                scheduledTaskPause: "/pulseiq/scheduled-tasks/:key/pause",
                scheduledTaskResume: "/pulseiq/scheduled-tasks/:key/resume",
                scheduledTaskRuns: "/pulseiq/scheduled-tasks/:key/runs",
                insights: "/pulseiq/insights",
            },
            enums: {
                authentications: "/proto/data/enums.authentications.json",
                permissions: "/proto/data/enums.permissions.json",
                platforms: "/proto/data/enums.platforms.json",
                industries: "/proto/data/enums.industries.json",
                industriesSuggest: "/proto/data/enums.industries.suggest.json",
                flags: "/proto/data/enums.flags.json",
                classifications: "/proto/data/enums.classifications.json",
                roleTemplates: "/proto/data/enums.roleTemplates.json",
                timezones: "/proto/data/enums.timezones.json",
                tooltiers: "/proto/data/enums.tooltiers.json",
            },
            aimodels: {
                components: "/proto/data/aimodels.components.json",
                providers: "/proto/data/aimodels.providers.json",
                models: "/proto/data/aimodels.models.json",
                providerSettings: "/aimodels/providers/:id/settings",
                providerTest: "/aimodels/providers/:id/test",
            },
            users: {
                me: "/proto/data/users.document.json",
                collection: "/proto/data/users.collection.json",
                document: "/proto/data/users.document.json",
                permissions: "/proto/data/users.permissions.json",
                audit: "/proto/data/users.audit.json",
            },
            roles: {
                collection: "/proto/data/roles.collection.json",
                document: "/proto/data/roles.document.json",
                members: "/proto/data/roles.members.json",
                permissions: "/proto/data/roles.permissions.json",
                audit: "/proto/data/roles.audit.json",
            },
            companies: {
                collection: "/",
                document: "/proto/data/companies.document.json",
            },
            system: {
                info: "/proto/data/system.info.json",
                privacy: "/proto/data/system.privacy.json",
                certifiedSources: "/proto/data/system.certified-sources.json",
            },
            connections: {
                collection: "/proto/data/connections.collection.json",
                document: "/proto/data/connections.document.json",
                permissions: "/proto/data/connections.permissions.json",
                audit: "/proto/data/connections.audit.json",
                test: "/",
                schedules: "/proto/data/connections.document.json",
            },
            accessLevels: {
                collection: "/governance/access-levels",
                document: "/governance/access-levels/:level",
            },
            access: {
                who: "/access/:kind/:id/who",
            },
            audit: {
                trail: "/audit/:kind/:id",
                source: "/audit/:kind/:id/source",
            },
            accessRisk: {
                summary: "/governance/access-risk",
                expire: "/governance/access-risk/grants/:grant/expire",
                revoke: "/governance/access-risk/grants/:grant",
                bulk: "/governance/access-risk/grants/bulk",
            },
            products: {
                collection: "/proto/data/products.collection.json",
                document: "/proto/data/products.document.asset.json",
                generate: "/proto/data/products.document.asset.json",
                "360": "/proto/data/products.document.360.json",
                glossary: "/proto/data/products.glossary.json",
                glossaryGenerate: "/proto/data/products.glossary.json",
                glossaryCertify: "/proto/data/products.glossary.json",
                glossarySuggestion: "/proto/data/products.glossary.json",
                insights: "/proto/data/products.insights.json",
                condition: "/proto/data/products.document.asset.json",
                semantics: "/proto/data/products.semantics.json",
                ontology: "/proto/data/products.ontology.json",
                ontologyReview: "/proto/data/products.ontology.json",
                ontologyRules: "/products/:id/ontology/rules",
                ontologyRuleCatalog: "/ontology/rule-catalog",
                ontologyRulesExtract: "/products/:id/ontology/rules/extract",
                ontologyExport: "/products/:id/ontology/export",
                ontologyTemplatePreview: "/products/:id/ontology/template/preview",
                ontologyTemplateApply: "/products/:id/ontology/template/apply",
                decisions: "/products/:id/decisioniq",
                decisionScenarios: "/products/:id/decisioniq/scenarios",
                decisionDescribe: "/products/:id/decisioniq/describe",
                decisionScenario: "/products/:id/decisioniq/scenarios/:key",
                decisionRunScenario: "/products/:id/decisioniq/scenarios/:key/run",
                decisionRun: "/products/:id/decisioniq/runs/:run",
                decisionPromote: "/products/:id/decisioniq/scenarios/:key/promote",
                ontologyCertify: "/proto/data/products.ontology.json",
                ontologyUncertify: "/proto/data/products.ontology.json",
                ontologyData: "/proto/data/:key",
                ontologyGraph: "/proto/data/products.ontology.graph.:key",
                ontologyInvestigate: "/products/:id/ontology/investigate",
                ontologyInvestigationStep: "/products/:id/ontology/investigations/:investigation/steps/:step",
                permissions: "/proto/data/products.permissions.json",
                audit: "/proto/data/products.audit.json",
            },
            workflows: {
                collection: "/proto/data/workflows.collection.json",
                document: "/proto/data/workflows.document.asset.json",
                operate: "/proto/data/workflows.document.asset.json",
                permissions: "/proto/data/workflows.permissions.json",
                audit: "/proto/data/workflows.audit.json",
            },
            engines: {
                collection: "/composable-engines",
                document: "/composable-engines/:key",
                test: "/composable-engines/:key/test",
            },
            decisioniq: {
                products: "/decisioniq/products",
                scenarios: "/decisioniq/scenarios",
            },
            explorer: {
                collection: "/proto/data/explorer.collection.json",
                document: "/proto/data/explorer.document.json",
                generate: "/proto/data/explorer.document.json",
                permissions: "/proto/data/explorer.permissions.json",
                audit: "/proto/data/explorer.audit.json",
            },
            repository: {
                collection: "/proto/data/repository.collection.catalog.json",
                //collection: "/proto/data/repository.document.oracle.asset.json",
                //collection: "/proto/data/repository.document.snowflake.360.json",
                document: "/proto/data/repository.document.table.json",
                classificationsConfirm: "/proto/data/repository.document.table.json",
                list: "/proto/data/repository.list.tables.json",
                generate: "/proto/data/repository.document.table.json",
                lineage: "/proto/data/repository.lineage.json",
                query: "/proto/data/repository.query.table.json",
                quality: "/proto/data/repository.quality.json",
                profile: "/proto/data/repository.profile.json",
                profiles: "/proto/data/repository.profiles.json",
                checksSuggest: "/proto/data/repository.profiles.json",
                checks: "/proto/data/repository.profiles.json",
                checksWatch: "/proto/data/repository.profiles.json",
                checksAdopt: "/proto/data/repository.profiles.json",
                checksInvestigate: "/proto/data/repository.profiles.json",
                checksIssue: "/proto/data/repository.profiles.json",
                checksPeople: "/proto/data/repository.profiles.json",
                issuesMine: "/proto/data/repository.profiles.json",
                reports: "/proto/data/repository.profiles.json",
                reportTrend: "/proto/data/repository.profiles.json",
                report: "/proto/data/repository.profiles.json",
                profileUpdate: "/proto/data/repository.profiles.json",
                profileSchedules: "/proto/data/repository.profiles.json",
                checksTest: "/proto/data/repository.profiles.json",
                checksRun: "/proto/data/repository.profiles.json",
                profilesGenerate: "/proto/data/repository.document.table.json",
                rules: "/proto/data/repository.definition.rules.json",
                semantics: "/proto/data/products.semantics.json",
                permissions: "/proto/data/repository.permissions.json",
                audit: "/proto/data/repository.audit.json",
            },
            bi: {
                collection: "/proto/data/bi.collection.json",
                document: "/proto/data/bi.document.json",
                permissions: "/proto/data/bi.permissions.json",
                audit: "/proto/data/bi.audit.json",
                documentFilter: "/proto/data/bi.document.json",
                refresh: "/proto/data/bi.document.json",
                schedules: "/proto/data/bi.document.json",
                thumbnail: "/proto/data/bi.document.json",
                favorite: "/proto/data/bi.document.json",
                certify: "/proto/data/bi.document.json",
                trust: "/proto/data/bi.document.json",
                suggestions: "/proto/data/bi.document.json",
                widgets: "/proto/data/bi.widgets.json",
                widget: "/bi/:id/widget/:id",
                fromAnswer: "/bi/from-answer",
            },
            threads: {
                collection: "/proto/data/threads.collection.json",
                document: "/proto/data/threads.document.json",
                permissions: "/proto/data/threads.permissions.json",
                audit: "/proto/data/threads.audit.json",
            },
            jobs: {
                collection: "/proto/data/jobs.collection.json",
                document: "/proto/data/jobs.document.json",
                permissions: "/proto/data/jobs.permissions.json",
                audit: "/proto/data/jobs.audit.json",
                run: "/proto/data/jobs.document.json",
            },
        },
        staging: {
            //root: "https://valuepulse-valuepulseapi-cpbwarahfqffhmhr.eastus-01.azurewebsites.net",
            root: import.meta.env.VITE_API_ROOT || "https://apistaging.valuepulse.ai",
            search: "/search",
            //Backoffice
            bo: {
                companies: {
                    collection: "/bo/companies",
                    document: "/bo/companies/:id",
                },
                admins: {
                    collection: "/bo/admins",
                    document: "/bo/admins/:id",
                },
            },
            pulseiq: {
                feedback: "/pulseiq/feedback",
                feedbackReview: "/pulseiq/feedback/:key/review",
                benchmark: "/pulseiq/benchmark",
                benchmarkItem: "/pulseiq/benchmark/:key",
                benchmarkRun: "/pulseiq/benchmark/run",
                researchSources: "/pulseiq/research/sources",
                researchPlan: "/pulseiq/research/plans/:id",
                researchApprove: "/pulseiq/research/plans/:id/approve",
                researchSave: "/pulseiq/research/plans/:id/save",
                verified: "/pulseiq/verified",
                verifiedItem: "/pulseiq/verified/:key",
                verifiedPreview: "/pulseiq/verified/preview",
                verifiedRecheck: "/pulseiq/verified/:key/recheck",
                scheduledTasks: "/pulseiq/scheduled-tasks",
                scheduledTask: "/pulseiq/scheduled-tasks/:key",
                scheduledTaskRun: "/pulseiq/scheduled-tasks/:key/run",
                scheduledTaskPause: "/pulseiq/scheduled-tasks/:key/pause",
                scheduledTaskResume: "/pulseiq/scheduled-tasks/:key/resume",
                scheduledTaskRuns: "/pulseiq/scheduled-tasks/:key/runs",
                insights: "/pulseiq/insights",
            },
            enums: {
                Xauthentications: "/proto/data/enums.authentications.json",
                Xpermissions: "/proto/data/enums.permissions.json",
                Xplatforms: "/proto/data/enums.platforms.json",
                Xflags: "/proto/data/enums.flags.json",
                Xclassifications: "/proto/data/enums.classifications.json",
                timezones: "/proto/data/enums.timezones.json",
                authentications: "/enums/authentications",
                permissions: "/enums/permissions",
                platforms: "/enums/platforms",
                industries: "/enums/industries",
                industriesSuggest: "/enums/industries/suggest",
                flags: "/enums/flags",
                classifications: "/enums/classifications",
                roleTemplates: "/enums/role-templates",
                Ptimezones: "/enums/timezones",
                tooltiers: "/proto/data/enums.tooltiers.json",
            },
            aimodels: {
                components: "/aimodels/components",
                providers: "/aimodels/providers",
                models: "/aimodels/providers/:id",
                providerSettings: "/aimodels/providers/:id/settings",
                providerTest: "/aimodels/providers/:id/test",
            },
            users: {
                meX: "/proto/data/users.document.json",
                me: "/users/me",
                collection: "/users",
                document: "/users/:id",
                permissions: "/users/:id/permissions",
                audit: "/users/:id/audit",
            },
            roles: {
                collection: "/roles",
                document: "/roles/:id",
                members: "/roles/:id/members",
                permissions: "/roles/:id/permissions",
                audit: "/roles/:id/audit",
            },
            companies: {
                collection: "/companies",
                document: "/companies/:id",
            },
            system: {
                info: "/system/info",
                privacy: "/proto/data/system.privacy.json",
                certifiedSources: "/system/certified-sources",
            },
            connections: {
                collection: "/connections",
                document: "/connections/:id",
                permissions: "/connections/:id/permissions",
                audit: "/connections/:id/audit",
                test: "/connections/test",
                schedules: "/connections/:id/schedules",
            },
            accessLevels: {
                collection: "/governance/access-levels",
                document: "/governance/access-levels/:level",
            },
            access: {
                who: "/access/:kind/:id/who",
            },
            audit: {
                trail: "/audit/:kind/:id",
                source: "/audit/:kind/:id/source",
            },
            accessRisk: {
                summary: "/governance/access-risk",
                expire: "/governance/access-risk/grants/:grant/expire",
                revoke: "/governance/access-risk/grants/:grant",
                bulk: "/governance/access-risk/grants/bulk",
            },
            products: {
                Xcollection: "/proto/data/products.collection.json",
                Xdocument: "/proto/data/products.document.asset.json",
                Xassets: "/proto/data/products.collection.assets.json",
                X360: "/proto/data/products.document.360.json",
                collection: "/products",
                document: "/products/:id",
                360: "/products/:id",
                Xglossary: "/proto/data/products.glossary.json",
                Xinsights: "/proto/data/products.insights.json",
                glossary: "/products/:id/glossary",
                generate: "/products/generate",
                glossaryGenerate: "/products/:id/glossary/generate",
                glossaryCertify: "/products/:id/glossary/certify",
                glossarySuggestion: "/products/:id/glossary/suggestion",
                insights: "/products/:id/insights",
                condition: "/products/:id/condition",
                semantics: "/products/:id/semantics",
                ontology: "/products/:id/ontology",
                ontologyReview: "/products/:id/ontology/review",
                ontologyRules: "/products/:id/ontology/rules",
                ontologyRuleCatalog: "/ontology/rule-catalog",
                ontologyRulesExtract: "/products/:id/ontology/rules/extract",
                ontologyExport: "/products/:id/ontology/export",
                ontologyTemplatePreview: "/products/:id/ontology/template/preview",
                ontologyTemplateApply: "/products/:id/ontology/template/apply",
                decisions: "/products/:id/decisioniq",
                decisionScenarios: "/products/:id/decisioniq/scenarios",
                decisionDescribe: "/products/:id/decisioniq/describe",
                decisionScenario: "/products/:id/decisioniq/scenarios/:key",
                decisionRunScenario: "/products/:id/decisioniq/scenarios/:key/run",
                decisionRun: "/products/:id/decisioniq/runs/:run",
                decisionPromote: "/products/:id/decisioniq/scenarios/:key/promote",
                ontologyCertify: "/products/:id/ontology/certify",
                ontologyUncertify: "/products/:id/ontology/uncertify",
                ontologyData: "/products/:id/ontology/data/:key",
                ontologyGraph: "/products/:id/ontology/graph/:key",
                ontologyInvestigate: "/products/:id/ontology/investigate",
                ontologyInvestigationStep: "/products/:id/ontology/investigations/:investigation/steps/:step",
                permissions: "/products/:id/permissions",
                audit: "/products/:id/audit",
            },
            workflows: {
                Xcollection: "/proto/data/workflows.collection.json",
                Xdocument: "/proto/data/workflows.document.asset.json",
                Xoperate: "/proto/data/workflows.document.asset.json",
                collection: "/workflows",
                document: "/workflows/:id",
                operate: "/workflows/:id/operate",
                permissions: "/workflows/:id/permissions",
                audit: "/workflows/:id/audit",
            },
            engines: {
                collection: "/composable-engines",
                document: "/composable-engines/:key",
                test: "/composable-engines/:key/test",
            },
            decisioniq: {
                products: "/decisioniq/products",
                scenarios: "/decisioniq/scenarios",
            },
            explorer: {
                Xcollection: "/proto/data/explorer.collection.json",
                Xdocument: "/proto/data/explorer.document.json",
                collection: "/explorer",
                document: "/explorer/:id",
                permissions: "/explorer/:id/permissions",
                audit: "/explorer/:id/audit",
                generate: "/explorer/generate",
            },
            repository: {
                collection: "/repository",
                document: "/repository/:id",
                classificationsConfirm: "/repository/:id/classifications/confirm",
                list: "/repository/list",
                generate: "/repository/:id/generate",
                lineage: "/repository/:id/lineage",
                Xcollection: "/proto/data/repository.collection.catalog.json",
                Xdocument: "/proto/data/repository.document.table.json",
                Xlineage: "/proto/data/repository.lineage.json",
                Xquery: "/proto/data/repository.query.table.json",
                query: "/repository/:id/query",
                Xprofiles: "/proto/data/repository.profiles.json",
                profiles: "/repository/:id/profiles",
                checksSuggest: "/repository/:id/checks/suggest",
                checks: "/repository/:id/checks",
                checksWatch: "/repository/:id/checks/watch",
                checksAdopt: "/repository/:id/checks/adopt",
                checksInvestigate: "/repository/:id/checks/investigate",
                checksIssue: "/repository/:id/checks/issue",
                checksPeople: "/repository/:id/checks/people",
                issuesMine: "/repository/issues/mine",
                reports: "/repository/:id/reports",
                reportTrend: "/repository/:id/reports/trend",
                report: "/repository/:id/reports/:reportId",
                profileUpdate: "/repository/:id/profiles/:profileId",
                profileSchedules: "/repository/:id/profiles/:profileId/schedules",
                checksTest: "/repository/:id/checks/test",
                checksRun: "/repository/:id/checks/run",
                profilesGenerate: "/repository/:id/profiles/generate",
                X0quality: "/proto/data/repository.quality.table.json",
                Xquality: "/proto/data/repository.quality.json",
                quality: "/repository/:id/quality",
                profile: "/repository/:id/profiles/:profile",
                Xrules: "/proto/data/repository.definition.rules.json",
                rules: "/repository/:id/definition/:definition/rules",
                semantics: "/repository/:id/semantics",
                permissions: "/repository/:id/permissions",
                audit: "/repository/:id/audit",
            },
            bi: {
                collectionX: "/proto/data/bi.collection.json",
                documentX: "/proto/data/bi.document.json",
                widgetsX: "/bi/:id/widgets",
                widgetX: "/bi/:id/widget/:id",
                collection: "/bi",
                document: "/bi/:id",
                permissions: "/bi/:id/permissions",
                audit: "/bi/:id/audit",
                documentFilter: "/bi/:id/filter",
                refresh: "/bi/:id/refresh",
                schedules: "/bi/:id/schedules",
                thumbnail: "/bi/:id/thumbnail",
                favorite: "/bi/:id/favorite",
                certify: "/bi/:id/certify",
                trust: "/bi/:id/trust",
                suggestions: "/bi/suggestions",
                widgets: "/bi/:id/widgets",
                widget: "/bi/:id/widget/:id",
                fromAnswer: "/bi/from-answer",
            },
            threads: {
                collection: "/threads",
                document: "/threads/:id",
                permissions: "/threads/:id/permissions",
                audit: "/threads/:id/audit",
            },
            jobs: {
                collection: "/jobs",
                document: "/jobs/:id",
                permissions: "/jobs/:id/permissions",
                audit: "/jobs/:id/audit",
                run: "/jobs/:id/run",
            },
        },
        production: {
            root: "https://api.valuepulse.ai",
            search: "/search",
            //Backoffice
            bo: {
                companies: {
                    collection: "/bo/companies",
                    document: "/bo/companies/:id",
                },
                admins: {
                    collection: "/bo/admins",
                    document: "/bo/admins/:id",
                },
            },
            pulseiq: {
                feedback: "/pulseiq/feedback",
                feedbackReview: "/pulseiq/feedback/:key/review",
                benchmark: "/pulseiq/benchmark",
                benchmarkItem: "/pulseiq/benchmark/:key",
                benchmarkRun: "/pulseiq/benchmark/run",
                researchSources: "/pulseiq/research/sources",
                researchPlan: "/pulseiq/research/plans/:id",
                researchApprove: "/pulseiq/research/plans/:id/approve",
                researchSave: "/pulseiq/research/plans/:id/save",
                verified: "/pulseiq/verified",
                verifiedItem: "/pulseiq/verified/:key",
                verifiedPreview: "/pulseiq/verified/preview",
                verifiedRecheck: "/pulseiq/verified/:key/recheck",
                scheduledTasks: "/pulseiq/scheduled-tasks",
                scheduledTask: "/pulseiq/scheduled-tasks/:key",
                scheduledTaskRun: "/pulseiq/scheduled-tasks/:key/run",
                scheduledTaskPause: "/pulseiq/scheduled-tasks/:key/pause",
                scheduledTaskResume: "/pulseiq/scheduled-tasks/:key/resume",
                scheduledTaskRuns: "/pulseiq/scheduled-tasks/:key/runs",
                insights: "/pulseiq/insights",
            },
            enums: {
                authentications: "/enums/authentications",
                permissions: "/enums/permissions",
                platforms: "/enums/platforms",
                industries: "/enums/industries",
                industriesSuggest: "/enums/industries/suggest",
                flags: "/enums/flags",
                classifications: "/enums/classifications",
                roleTemplates: "/enums/role-templates",
                timezones: "/enums/timezones",
                tooltiers: "/proto/data/enums.tooltiers.json",
            },
            aimodels: {
                components: "/aimodels/components",
                providers: "/aimodels/providers",
                models: "/aimodels/providers/:id",
                providerSettings: "/aimodels/providers/:id/settings",
                providerTest: "/aimodels/providers/:id/test",
            },
            users: {
                me: "/users/me",
                collection: "/users",
                document: "/users/:id",
                permissions: "/users/:id/permissions",
                audit: "/users/:id/audit",
            },
            roles: {
                collection: "/roles",
                document: "/roles/:id",
                members: "/roles/:id/members",
                permissions: "/roles/:id/permissions",
                audit: "/roles/:id/audit",
            },
            companies: {
                collection: "/companies",
                document: "/companies/:id",
            },
            system: {
                info: "/system/info",
                privacy: "/system/privacy",
                certifiedSources: "/system/certified-sources",
            },
            connections: {
                collection: "/connections",
                document: "/connections/:id",
                permissions: "/connections/:id/permissions",
                audit: "/connections/:id/audit",
                test: "/connections/test",
                schedules: "/connections/:id/schedules",
            },
            accessLevels: {
                collection: "/governance/access-levels",
                document: "/governance/access-levels/:level",
            },
            access: {
                who: "/access/:kind/:id/who",
            },
            audit: {
                trail: "/audit/:kind/:id",
                source: "/audit/:kind/:id/source",
            },
            accessRisk: {
                summary: "/governance/access-risk",
                expire: "/governance/access-risk/grants/:grant/expire",
                revoke: "/governance/access-risk/grants/:grant",
                bulk: "/governance/access-risk/grants/bulk",
            },
            products: {
                collection: "/products",
                document: "/products/:id",
                glossary: "/products/:id/glossary",
                generate: "/products/generate",
                glossaryGenerate: "/products/:id/glossary/generate",
                glossaryCertify: "/products/:id/glossary/certify",
                glossarySuggestion: "/products/:id/glossary/suggestion",
                insights: "/products/:id/insights",
                condition: "/products/:id/condition",
                semantics: "/products/:id/semantics",
                ontology: "/products/:id/ontology",
                ontologyReview: "/products/:id/ontology/review",
                ontologyRules: "/products/:id/ontology/rules",
                ontologyRuleCatalog: "/ontology/rule-catalog",
                ontologyRulesExtract: "/products/:id/ontology/rules/extract",
                ontologyExport: "/products/:id/ontology/export",
                ontologyTemplatePreview: "/products/:id/ontology/template/preview",
                ontologyTemplateApply: "/products/:id/ontology/template/apply",
                decisions: "/products/:id/decisioniq",
                decisionScenarios: "/products/:id/decisioniq/scenarios",
                decisionDescribe: "/products/:id/decisioniq/describe",
                decisionScenario: "/products/:id/decisioniq/scenarios/:key",
                decisionRunScenario: "/products/:id/decisioniq/scenarios/:key/run",
                decisionRun: "/products/:id/decisioniq/runs/:run",
                decisionPromote: "/products/:id/decisioniq/scenarios/:key/promote",
                ontologyCertify: "/products/:id/ontology/certify",
                ontologyUncertify: "/products/:id/ontology/uncertify",
                ontologyData: "/products/:id/ontology/data/:key",
                ontologyGraph: "/products/:id/ontology/graph/:key",
                ontologyInvestigate: "/products/:id/ontology/investigate",
                ontologyInvestigationStep: "/products/:id/ontology/investigations/:investigation/steps/:step",
                permissions: "/products/:id/permissions",
                audit: "/products/:id/audit",
            },
            workflows: {
                collection: "/workflows",
                document: "/workflows/:id",
                operate: "/workflows/:id/operate",
                permissions: "/workflows/:id/permissions",
                audit: "/workflows/:id/audit",
            },
            engines: {
                collection: "/composable-engines",
                document: "/composable-engines/:key",
                test: "/composable-engines/:key/test",
            },
            decisioniq: {
                products: "/decisioniq/products",
                scenarios: "/decisioniq/scenarios",
            },
            explorer: {
                collection: "/explorer",
                document: "/explorer/:id",
                permissions: "/explorer/:id/permissions",
                audit: "/explorer/:id/audit",
                generate: "/explorer/generate",
            },
            repository: {
                collection: "/repository",
                document: "/repository/:id",
                classificationsConfirm: "/repository/:id/classifications/confirm",
                list: "/repository/list",
                generate: "/repository/:id/generate",
                lineage: "/repository/:id/lineage",
                query: "/repository/:id/query",
                preview: "/repository/:id/preview",
                quality: "/repository/:id/quality",
                profiles: "/repository/:id/profiles",
                checksSuggest: "/repository/:id/checks/suggest",
                checks: "/repository/:id/checks",
                checksWatch: "/repository/:id/checks/watch",
                checksAdopt: "/repository/:id/checks/adopt",
                checksInvestigate: "/repository/:id/checks/investigate",
                checksIssue: "/repository/:id/checks/issue",
                checksPeople: "/repository/:id/checks/people",
                issuesMine: "/repository/issues/mine",
                reports: "/repository/:id/reports",
                reportTrend: "/repository/:id/reports/trend",
                report: "/repository/:id/reports/:reportId",
                profileUpdate: "/repository/:id/profiles/:profileId",
                profileSchedules: "/repository/:id/profiles/:profileId/schedules",
                checksTest: "/repository/:id/checks/test",
                checksRun: "/repository/:id/checks/run",
                profile: "/repository/:id/profiles/:profile",
                profilesGenerate: "/repository/:id/profiles/generate",
                rules: "/repository/:id/definition/:definition/rules",
                semantics: "/repository/:id/semantics",
                permissions: "/repository/:id/permissions",
                audit: "/repository/:id/audit",
            },
            bi: {
                collection: "/bi",
                document: "/bi/:id",
                refresh: "/bi/:id/refresh",
                schedules: "/bi/:id/schedules",
                thumbnail: "/bi/:id/thumbnail",
                widgets: "/bi/:id/widgets",
                permissions: "/bi/:id/permissions",
                audit: "/bi/:id/audit",
                widget: "/bi/:id/widget/:id",
                fromAnswer: "/bi/from-answer",
                documentFilter: "/bi/:id/filter",
            },
            threads: {
                collection: "/threads",
                document: "/threads/:id",
                permissions: "/threads/:id/permissions",
                audit: "/threads/:id/audit",
            },
            jobs: {
                collection: "/jobs",
                document: "/jobs/:id",
                permissions: "/jobs/:id/permissions",
                audit: "/jobs/:id/audit",
                run: "/jobs/:id/run",
            },
        },
    },
};
