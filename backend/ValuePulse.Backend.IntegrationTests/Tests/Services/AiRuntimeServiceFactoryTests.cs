using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.Connectors.AI;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class AiRuntimeServiceFactoryTests
{
    [Fact]
    public async Task CompleteChatAsync_OpenAiCompatible_MapsExactUsageMetadata()
    {
        var handler = new CapturingHandler("""
        {
          "choices": [
            { "message": { "content": "hello back" } }
          ],
          "usage": {
            "prompt_tokens": 12,
            "completion_tokens": 5,
            "prompt_tokens_details": { "cached_tokens": 3 },
            "completion_tokens_details": { "reasoning_tokens": 2 }
          }
        }
        """);
        var factory = CreateFactory(handler);

        var result = await factory.CompleteChatAsync(
            new AiChatCompletionRequest { Prompt = "hello", MaxTokens = 100 },
            new AiModelRequestContext
            {
                ProviderId = "iv8mszjx6m",
                ProviderKind = AiProviderKind.OpenAiCompatible,
                ModelId = "llama-3.3",
                Endpoint = "https://api.groq.com/openai/v1",
                ApiKey = "key"
            });

        result.Text.Should().Be("hello back");
        result.Usage.InputTokens.Should().Be(12);
        result.Usage.OutputTokens.Should().Be(5);
        result.Usage.CacheReadTokens.Should().Be(3);
        result.Usage.ReasoningTokens.Should().Be(2);
        result.Usage.IsEstimated.Should().BeFalse();
        handler.RequestUri.Should().Be("https://api.groq.com/openai/v1/chat/completions");
        handler.Authorization.Should().Be("Bearer key");
    }

    [Fact]
    public async Task CompleteChatAsync_Anthropic_MapsProviderUsageMetadata()
    {
        var handler = new CapturingHandler("""
        {
          "content": [
            { "type": "text", "text": "anthropic response" }
          ],
          "usage": {
            "input_tokens": 20,
            "output_tokens": 9
          }
        }
        """);
        var factory = CreateFactory(handler);

        var result = await factory.CompleteChatAsync(
            new AiChatCompletionRequest { Prompt = "hello", MaxTokens = 100 },
            new AiModelRequestContext
            {
                ProviderId = "bkx4e4x0gr",
                ProviderKind = AiProviderKind.Anthropic,
                ModelId = "claude-3-5-sonnet-latest",
                Endpoint = "https://api.anthropic.com/v1",
                ApiKey = "key"
            });

        result.Text.Should().Be("anthropic response");
        result.Usage.InputTokens.Should().Be(20);
        result.Usage.OutputTokens.Should().Be(9);
        result.Usage.IsEstimated.Should().BeFalse();
        handler.RequestUri.Should().Be("https://api.anthropic.com/v1/messages");
        handler.ApiKeyHeader.Should().Be("key");
    }

    [Fact]
    public async Task CompleteChatAsync_FallsBackToEstimatedUsageWhenMetadataMissing()
    {
        var handler = new CapturingHandler("""
        {
          "choices": [
            { "message": { "content": "abcd" } }
          ]
        }
        """);
        var factory = CreateFactory(handler);

        var result = await factory.CompleteChatAsync(
            new AiChatCompletionRequest { Prompt = "abcdefgh" },
            new AiModelRequestContext
            {
                ProviderId = "wfrdzzmkiy",
                ProviderKind = AiProviderKind.OpenAi,
                ModelId = "gpt-4o-mini",
                Endpoint = "https://api.openai.com/v1",
                ApiKey = "key"
            });

        result.Usage.InputTokens.Should().Be(2);
        result.Usage.OutputTokens.Should().Be(1);
        result.Usage.IsEstimated.Should().BeTrue();
    }

    [Fact]
    public async Task GenerateEmbeddingAsync_OpenAiCompatible_MapsVector()
    {
        var handler = new CapturingHandler("""
        {
          "data": [
            { "embedding": [0.1, 0.2, 0.3] }
          ]
        }
        """);
        var factory = CreateFactory(handler);

        var embedding = await factory.GenerateEmbeddingAsync(
            "hello",
            new AiModelRequestContext
            {
                ProviderId = "wfrdzzmkiy",
                ProviderKind = AiProviderKind.OpenAi,
                ModelId = "text-embedding-3-small",
                Endpoint = "https://api.openai.com/v1",
                ApiKey = "key"
            });

        embedding.Should().Equal(0.1f, 0.2f, 0.3f);
        handler.RequestUri.Should().Be("https://api.openai.com/v1/embeddings");
        handler.Authorization.Should().Be("Bearer key");
    }

    [Fact]
    public async Task GenerateEmbeddingAsync_Azure_MapsVector()
    {
        var handler = new CapturingHandler("""
        {
          "data": [
            { "embedding": [0.4, 0.5] }
          ]
        }
        """);
        var factory = CreateFactory(handler);

        var embedding = await factory.GenerateEmbeddingAsync(
            "hello",
            new AiModelRequestContext
            {
                ProviderId = "6yv9ofkjoi",
                ProviderKind = AiProviderKind.Azure,
                ModelId = "text-embedding-3-small",
                DeploymentName = "embedding-deployment",
                Endpoint = "https://azure.example.com",
                ApiKey = "azure-key"
            });

        embedding.Should().Equal(0.4f, 0.5f);
        handler.RequestUri.Should().Be("https://azure.example.com/openai/deployments/embedding-deployment/embeddings?api-version=2024-10-21");
        handler.ApiKeyHeader.Should().Be("azure-key");
    }

    [Fact]
    public async Task CompleteChatAsync_GoogleVertex_MapsUsageMetadata()
    {
        var handler = new CapturingHandler("""
        {
          "candidates": [
            { "content": { "parts": [ { "text": "gemini response" } ] } }
          ],
          "usageMetadata": {
            "promptTokenCount": 15,
            "candidatesTokenCount": 7,
            "cachedContentTokenCount": 2
          }
        }
        """);
        var factory = CreateFactory(handler);

        var result = await factory.CompleteChatAsync(
            new AiChatCompletionRequest { Prompt = "hello" },
            new AiModelRequestContext
            {
                ProviderId = "mo7syy6z8w",
                ProviderKind = AiProviderKind.GoogleVertex,
                ModelId = "gemini-2.0-flash",
                ApiKey = "vertex-token",
                ProviderSettings = new Dictionary<string, string?>
                {
                    ["project-id"] = "project",
                    ["location"] = "us-central1"
                }
            });

        result.Text.Should().Be("gemini response");
        result.Usage.InputTokens.Should().Be(15);
        result.Usage.OutputTokens.Should().Be(7);
        result.Usage.CacheReadTokens.Should().Be(2);
        result.Usage.IsEstimated.Should().BeFalse();
        handler.RequestUri.Should().Be("https://us-central1-aiplatform.googleapis.com/v1/projects/project/locations/us-central1/publishers/google/models/gemini-2.0-flash:generateContent");
        handler.Authorization.Should().Be("Bearer vertex-token");
    }

    [Fact]
    public async Task CompleteChatAsync_Bedrock_SignsRequestAndMapsUsageMetadata()
    {
        var handler = new CapturingHandler("""
        {
          "output": {
            "message": {
              "content": [
                { "text": "bedrock response" }
              ]
            }
          },
          "usage": {
            "inputTokens": 30,
            "outputTokens": 12,
            "cacheReadInputTokens": 4
          }
        }
        """);
        var factory = CreateFactory(handler);

        var result = await factory.CompleteChatAsync(
            new AiChatCompletionRequest { Prompt = "hello" },
            new AiModelRequestContext
            {
                ProviderId = "vzn4eixizl",
                ProviderKind = AiProviderKind.AmazonBedrock,
                ModelId = "anthropic.claude-3-5-sonnet-20240620-v1:0",
                ProviderSettings = new Dictionary<string, string?>
                {
                    ["access-key-id"] = "access",
                    ["secret-access-key"] = "secret",
                    ["region"] = "us-east-1"
                }
            });

        result.Text.Should().Be("bedrock response");
        result.Usage.InputTokens.Should().Be(30);
        result.Usage.OutputTokens.Should().Be(12);
        result.Usage.CacheReadTokens.Should().Be(4);
        result.Usage.IsEstimated.Should().BeFalse();
        handler.RequestUri.Should().Be("https://bedrock-runtime.us-east-1.amazonaws.com/model/anthropic.claude-3-5-sonnet-20240620-v1%3A0/converse");
        handler.Authorization.Should().StartWith("AWS4-HMAC-SHA256");
    }

    [Fact]
    public async Task GenerateEmbeddingAsync_GoogleVertex_MapsVector()
    {
        var handler = new CapturingHandler("""
        {
          "predictions": [
            { "embeddings": { "values": [0.7, 0.8] } }
          ]
        }
        """);
        var factory = CreateFactory(handler);

        var embedding = await factory.GenerateEmbeddingAsync(
            "hello",
            new AiModelRequestContext
            {
                ProviderId = "mo7syy6z8w",
                ProviderKind = AiProviderKind.GoogleVertex,
                ModelId = "textembedding-gecko",
                ApiKey = "vertex-token",
                ProviderSettings = new Dictionary<string, string?>
                {
                    ["project-id"] = "project",
                    ["location"] = "us-central1"
                }
            });

        embedding.Should().Equal(0.7f, 0.8f);
        handler.RequestUri.Should().Be("https://us-central1-aiplatform.googleapis.com/v1/projects/project/locations/us-central1/publishers/google/models/textembedding-gecko:predict");
        handler.Authorization.Should().Be("Bearer vertex-token");
    }

    [Fact]
    public async Task GenerateEmbeddingAsync_Bedrock_SignsRequestAndMapsVector()
    {
        var handler = new CapturingHandler("""
        {
          "embedding": [0.9, 1.0]
        }
        """);
        var factory = CreateFactory(handler);

        var embedding = await factory.GenerateEmbeddingAsync(
            "hello",
            new AiModelRequestContext
            {
                ProviderId = "vzn4eixizl",
                ProviderKind = AiProviderKind.AmazonBedrock,
                ModelId = "amazon.titan-embed-text-v2:0",
                ProviderSettings = new Dictionary<string, string?>
                {
                    ["access-key-id"] = "access",
                    ["secret-access-key"] = "secret",
                    ["region"] = "us-east-1"
                }
            });

        embedding.Should().Equal(0.9f, 1.0f);
        handler.RequestUri.Should().Be("https://bedrock-runtime.us-east-1.amazonaws.com/model/amazon.titan-embed-text-v2%3A0/invoke");
        handler.Authorization.Should().StartWith("AWS4-HMAC-SHA256");
    }

    [Fact]
    public async Task CompleteChatAsync_SapAiCore_UsesServiceKeyOAuthToken()
    {
        var handler = new CapturingHandler(
            """
            { "access_token": "sap-token" }
            """,
            """
            {
              "choices": [
                { "message": { "content": "sap response" } }
              ],
              "usage": {
                "prompt_tokens": 11,
                "completion_tokens": 6
              }
            }
            """);
        var factory = CreateFactory(handler);

        var result = await factory.CompleteChatAsync(
            new AiChatCompletionRequest { Prompt = "hello" },
            new AiModelRequestContext
            {
                ProviderId = "0azkiid5hu",
                ProviderKind = AiProviderKind.SapAiCore,
                ModelId = "gpt-4o",
                ProviderSettings = new Dictionary<string, string?>
                {
                    ["service-key"] = """
                    {
                      "clientid": "client",
                      "clientsecret": "secret",
                      "tokenurl": "https://auth.example.com/oauth/token",
                      "endpoint": "https://sap.example.com/v1"
                    }
                    """
                }
            });

        result.Text.Should().Be("sap response");
        result.Usage.InputTokens.Should().Be(11);
        result.Usage.OutputTokens.Should().Be(6);
        result.Usage.IsEstimated.Should().BeFalse();
        handler.RequestUri.Should().Be("https://sap.example.com/v1/chat/completions");
        handler.Authorization.Should().Be("Bearer sap-token");
    }

    private static AiRuntimeServiceFactory CreateFactory(HttpMessageHandler handler) =>
        new(
            new StubHttpClientFactory(new HttpClient(handler)),
            Options.Create(new AiProviderRuntimeOptions()));

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;

        public StubHttpClientFactory(HttpClient client)
        {
            _client = client;
        }

        public HttpClient CreateClient(string name) => _client;
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        private readonly Queue<string> _responseBodies;

        public CapturingHandler(params string[] responseBodies)
        {
            _responseBodies = new Queue<string>(responseBodies);
        }

        public string? RequestUri { get; private set; }
        public string? Authorization { get; private set; }
        public string? ApiKeyHeader { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri?.ToString();
            Authorization = request.Headers.Authorization?.ToString();
            ApiKeyHeader = request.Headers.TryGetValues("x-api-key", out var xApiKeyValues)
                ? xApiKeyValues.Single()
                : request.Headers.TryGetValues("api-key", out var apiKeyValues)
                    ? apiKeyValues.Single()
                    : null;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_responseBodies.Dequeue(), Encoding.UTF8, "application/json")
            });
        }
    }
}
