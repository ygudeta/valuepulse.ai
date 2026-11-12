 
using Azure.AI.OpenAI.Models; // Ensure this namespace is included for ChatRequestSystemMessage and related types.

namespace ValuePulse.Backend.Connectors.AI
{
    public class OpenAiConnector
    {
        private readonly OpenAIClient _openAiClient;
        private readonly string _deploymentName;

        public OpenAiConnector(string resourceEndpoint, string apiKey, string deploymentName)
        {
            var endpoint = new Uri(resourceEndpoint);
            var credentials = new AzureKeyCredential(apiKey);
            _openAiClient = new OpenAIClient(endpoint, credentials);
            _deploymentName = deploymentName;
        }

        public async Task<string> GenerateTableDescriptionAsync(string tableJson)
        {
            var chatCompletionOptions = new ChatCompletionOptions
            {
                DeploymentName = _deploymentName,
                Messages =
                {
                    new ChatMessage(ChatRole.System, "You are a helpful assistant that summarizes database table structures."),
                    new ChatMessage(ChatRole.User, $"Generate a short, human-friendly description of this table structure:\n\n{tableJson}")
                },
                Temperature = 0.7f,
                MaxTokens = 150
            };

            Response<ChatCompletions> response = await _openAiClient.GetChatCompletionsAsync(chatCompletionOptions);
            return response.Value.Choices[0].Message.Content.Trim();
        }
    }
}
