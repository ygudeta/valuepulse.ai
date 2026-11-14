using ValuePulse.Backend.Models.API.AIModels;

namespace ValuePulse.Backend.API.Services.AiModels;

public static class AiProviderCatalog
{
    private static readonly IReadOnlyDictionary<string, string> ModelsDevKeys = new Dictionary<string, string>
    {
        ["vzn4eixizl"] = "amazon-bedrock",
        ["bkx4e4x0gr"] = "anthropic",
        ["6yv9ofkjoi"] = "azure",
        ["muutq96xuz"] = "azure-cognitive-services",
        ["spguw8qcjt"] = "baseten",
        ["scmhi4p9k1"] = "cerebras",
        ["km3ho01mzf"] = "cloudflare-ai-gateway",
        ["vsjg4fhfjk"] = "cloudflare-workers-ai",
        ["2bewooo7ak"] = "cortecs",
        ["10u4rfj78a"] = "deepinfra",
        ["bo84c01gsc"] = "digitalocean",
        ["sqpiwmaczz"] = "fireworks-ai",
        ["srxkuxyd8g"] = "frogbot",
        ["seks5n3sww"] = "github-copilot",
        ["a3veanegh8"] = "gitlab-duo",
        ["mo7syy6z8w"] = "google-vertex",
        ["iv8mszjx6m"] = "groq",
        ["hzt9b41ah3"] = "helicone",
        ["zzrurgiyon"] = "huggingface",
        ["m8p2xdovgs"] = "io-net",
        ["t8aebofew6"] = "llm-gateway",
        ["d5fh5lxivu"] = "nebius",
        ["hy55bug8e8"] = "nvidia",
        ["f3plys452b"] = "ovhcloud",
        ["wfrdzzmkiy"] = "openai",
        ["lu7qyfmw1j"] = "opencode",
        ["mnupk04z01"] = "openrouter",
        ["0azkiid5hu"] = "sap-ai-core",
        ["qiaob4clm1"] = "stackit",
        ["g8q61sdz9r"] = "scaleway",
        ["xju8rvxinr"] = "together-ai",
        ["ivfxewm514"] = "venice",
        ["edca6cx03t"] = "vercel",
        ["umov16kaft"] = "zenmux",
        ["zvxt7dckls"] = "xai",
        [ValuePulse.Backend.Connectors.AI.AiProviderIds.Databricks] = "databricks",
        [ValuePulse.Backend.Connectors.AI.AiProviderIds.LmStudio] = "lmstudio",
        [ValuePulse.Backend.Connectors.AI.AiProviderIds.Ollama] = "ollama"
    };

    public static IReadOnlyList<AiProviderDto> CreateProviders()
    {
        return new List<AiProviderDto>
        {
            Provider("vzn4eixizl", "Amazon Bedrock", "/proto/images/providers/amazon-bedrock.svg", "Managed service for accessing foundation models from leading AI companies through a single API.", Setting("access-key-id", "Access Key ID"), Setting("secret-access-key", "Secret Access Key"), Setting("region", "Region"), Setting("bearer-token", "Bearer Token")),
            Provider("bkx4e4x0gr", "Anthropic", "/proto/images/providers/anthropic.svg", "Family of state-of-the-art large language models with strong reasoning and safety features.", Setting("api-key", "API Key")),
            Provider("6yv9ofkjoi", "Azure", "/proto/images/providers/azure.svg", "Microsoft cloud platform offering AI model services and deployment.", Setting("resource-name", "Resource Name"), Setting("api-key", "API Key")),
            Provider("muutq96xuz", "Azure Cognitive Services", "/proto/images/providers/azure.svg", "Microsoft Azure AI services including language and vision models.", Setting("resource-name", "Resource Name"), Setting("api-key", "API Key")),
            Provider("spguw8qcjt", "Baseten", "/proto/images/providers/baseten.svg", "Helps train, deploy, and serve AI models at scale with high performance and cost efficiency.", Setting("api-key", "API Key")),
            Provider("scmhi4p9k1", "Cerebras", "/proto/images/providers/cerebras.svg", "AI compute platform with wafer-scale processors for training and inference.", Setting("api-key", "API Key")),
            Provider("km3ho01mzf", "Cloudflare AI Gateway", "/proto/images/providers/cloudflare-ai-gateway.svg", "Unified API for managing and routing AI requests with analytics and caching.", Setting("api-token", "API Token"), Setting("account-id", "Account ID"), Setting("gateway-id", "Gateway ID")),
            Provider("vsjg4fhfjk", "Cloudflare Workers AI", "/proto/images/providers/cloudflare-workers-ai.svg", "Run machine learning models, powered by serverless GPUs, on Cloudflare's global network.", Setting("account-id", "Account ID"), Setting("api-key", "API Key")),
            Provider("2bewooo7ak", "Cortecs", "/proto/images/providers/cortecs.png", "AI infrastructure provider with unified API access to various language models.", Setting("api-key", "API Key")),
            Provider("10u4rfj78a", "Deep Infra", "/proto/images/providers/deepinfra.svg", "Offers 100+ machine learning models for text, image, object detection, speech recognition, and more.", Setting("api-key", "API Key")),
            Provider("bo84c01gsc", "DigitalOcean", "/proto/images/providers/digitalocean.svg", "Cloud platform with managed GenAI services and inference routers.", Setting("access-token", "Access Token")),
            Provider("sqpiwmaczz", "Fireworks AI", "/proto/images/providers/fireworks-ai.svg", "Fast inference and fine-tuning for open source models.", Setting("api-key", "API Key")),
            Provider("srxkuxyd8g", "FrogBot", "/proto/images/providers/frogbot.svg", "One subscription for all AI agents and models.", Setting("api-key", "API Key")),
            Provider("seks5n3sww", "GitHub Copilot", "/proto/images/providers/github-copilot.svg", "AI pair programmer with device code authentication for code assistance.", Setting("token", "Token")),
            Provider("a3veanegh8", "GitLab Duo", "/proto/images/providers/gitlab.svg", "AI-powered coding assistant automating tasks across software development.", Setting("token", "Token")),
            Provider("mo7syy6z8w", "Google Vertex", "/proto/images/providers/google-vertex.svg", "Google Cloud unified AI platform for building and deploying machine learning models.", Setting("project-id", "Project ID"), Setting("location", "Location"), Setting("credentials", "Credentials")),
            Provider("iv8mszjx6m", "Groq", "/proto/images/providers/groq.svg", "LPU delivers inference with the speed and cost developers need.", Setting("api-key", "API Key")),
            Provider("hzt9b41ah3", "Helicone", "/proto/images/providers/helicone.svg", "LLM observability platform for logging, monitoring, and optimizing AI usage.", Setting("api-key", "API Key")),
            Provider("zzrurgiyon", "Hugging Face", "/proto/images/providers/huggingface.svg", "Platform advancing artificial intelligence through open source and open science.", Setting("token", "Token")),
            Provider("m8p2xdovgs", "IO.NET", "/proto/images/providers/io-net.svg", "Decentralized GPU compute network for AI inference workloads.", Setting("api-key", "API Key")),
            Provider("t8aebofew6", "LLM Gateway", "/proto/images/providers/llmgateway.svg", "Open-source API gateway for routing requests to multiple providers, managing keys, and tracking usage.", Setting("api-key", "API Key")),
            Provider("d5fh5lxivu", "Nebius Token Factory", "/proto/images/providers/nebius.svg", "AI cloud platform providing GPU clusters and model serving infrastructure.", Setting("api-key", "API Key")),
            Provider("hy55bug8e8", "Nvidia", "/proto/images/providers/nvidia.svg", "GPU-accelerated inference microservices for deploying AI models at scale.", Setting("api-key", "API Key")),
            Provider("f3plys452b", "OVHcloud AI Endpoints", "/proto/images/providers/ovhcloud.svg", "European cloud provider offering AI inference endpoints for deploying and serving machine learning models.", Setting("api-key", "API Key")),
            Provider("wfrdzzmkiy", "OpenAI", "/proto/images/providers/openai.svg", "AI research and deployment company creating GPT models, DALL-E, and other advanced artificial intelligence systems.", Setting("api-key", "API Key")),
            Provider("lu7qyfmw1j", "OpenCode Zen", "/proto/images/providers/opencode.svg", "Curated list of verified models tested by the OpenCode team.", Setting("api-key", "API Key")),
            Provider("mnupk04z01", "OpenRouter", "/proto/images/providers/openrouter.svg", "Unified API gateway for accessing multiple LLM providers with routing and fallbacks.", Setting("api-key", "API Key")),
            Provider("0azkiid5hu", "SAP AI Core", "/proto/images/providers/sap-ai-core.png", "Enterprise AI runtime platform with access to 40+ foundation models from major providers.", Setting("service-key", "Service Key")),
            Provider("qiaob4clm1", "STACKIT", "/proto/images/providers/stackit.svg", "European cloud provider offering AI Model Serving for deploying and running machine learning models.", Setting("api-key", "API Key")),
            Provider("g8q61sdz9r", "Scaleway", "/proto/images/providers/scaleway.svg", "European cloud provider offering generative AI APIs and managed inference services.", Setting("api-key", "API Key")),
            Provider("xju8rvxinr", "Together AI", "/proto/images/providers/togetherai.svg", "Inference API for open-source and proprietary AI models.", Setting("api-key", "API Key")),
            Provider("ivfxewm514", "Venice AI", "/proto/images/providers/venice.svg", "Private AI inference platform with uncensored model access.", Setting("api-key", "API Key")),
            Provider("edca6cx03t", "Vercel AI Gateway", "/proto/images/providers/vercel.svg", "TypeScript toolkit for building AI applications with React, Next.js, and Node.js.", Setting("api-key", "API Key")),
            Provider("umov16kaft", "ZenMux", "/proto/images/providers/zenmux.svg", "AI infrastructure platform providing custom model support and unified access to various language models.", Setting("api-key", "API Key")),
            Provider(ValuePulse.Backend.Connectors.AI.AiProviderIds.Databricks, "Databricks", "/proto/images/providers/databricks.png", "Model serving endpoints in your Databricks workspace (Claude, GPT, Gemini, Llama and your own models). Uses your Databricks connection when no token is set here.", Optional("host", "Workspace URL"), Optional("token", "Access token")),
            Provider(ValuePulse.Backend.Connectors.AI.AiProviderIds.Ollama, "Ollama (local)", null, "Models running on your own machine or server with Ollama. Lists the models you have pulled.", Optional("base-url", "Server URL (default http://localhost:11434/v1)")),
            Provider(ValuePulse.Backend.Connectors.AI.AiProviderIds.LmStudio, "LM Studio (local)", null, "Models served locally by LM Studio. Lists the models loaded in it.", Optional("base-url", "Server URL (default http://127.0.0.1:1234/v1)")),
            Provider("zvxt7dckls", "xAI", "/proto/images/providers/xai.svg", "AI company developing Grok, a conversational model with real-time knowledge access.", Setting("api-key", "API Key"))
        };
    }

    public static string? GetModelsDevProviderKey(string providerId) =>
        ModelsDevKeys.TryGetValue(providerId, out var key) ? key : null;

    public static AiProviderDto? GetProvider(string providerId) =>
        CreateProviders().FirstOrDefault(p => p.Id == providerId);

    private static AiProviderDto Provider(string id, string name, string? image, string description, params AiProviderSettingDto[] settings) =>
        new()
        {
            Id = id,
            Name = name,
            Image = image,
            Description = description,
            Settings = settings.ToList()
        };

    private static AiProviderSettingDto Setting(string key, string label) =>
        new() { Key = key, Label = label, Required = true };

    private static AiProviderSettingDto Optional(string key, string label) =>
        new() { Key = key, Label = label, Required = false };
}
