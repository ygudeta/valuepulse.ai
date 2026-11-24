using Microsoft.SemanticKernel.Connectors.AzureOpenAI;
using Microsoft.SemanticKernel.Embeddings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Embeddings;
using Microsoft.Extensions.Options;
using OpenAI;
using System.ClientModel;

namespace ValuePulse.Backend.Connectors.AI
{

    public class AzureOpenAIEmbeddingService
    {
        private readonly IAiEmbeddingClient _embeddingClient;
        private readonly IAiModelSelectionResolver _selectionResolver;
        private readonly AiEmbeddingOptions _defaults;

        public AzureOpenAIEmbeddingService(
            IAiEmbeddingClient embeddingClient,
            IAiModelSelectionResolver selectionResolver,
            IOptions<AiEmbeddingOptions> defaults)
        {
            _embeddingClient = embeddingClient;
            _selectionResolver = selectionResolver;
            _defaults = defaults.Value;
        }

        public async Task<IList<float>> GetEmbeddingAsync(string text)
        {
            var context = await _selectionResolver.ResolveEmbeddingAsync(new AiModelRequestContext
            {
                ProviderId = _defaults.ProviderId,
                ModelId = _defaults.ModelId,
                DeploymentName = _defaults.DeploymentName,
                Endpoint = _defaults.Endpoint,
                ApiKey = _defaults.ApiKey
            });

            return await _embeddingClient.GetEmbeddingAsync(text, context);
        }

        //public async Task<IList<IList<float>>> GetEmbeddingsAsync(IEnumerable<string> texts)
        //{
        //    var textsList = texts.ToList();
        //    var embeddings = await _embeddingService.GenerateEmbeddingsAsync(textsList, default).ConfigureAwait(false);
        //    return embeddings.Select(e => (IList<float>)e.ToArray()).ToList();
        //}

        //public async Task<List<float>> GetEmbeddingAsync(string text)
        //{
        //    var embeddings = await _embeddingService.GenerateEmbeddingsAsync(new[] { text }, default).ConfigureAwait(false);
        //    return embeddings.FirstOrDefault()?.ToList() ?? new List<float>();
        //}

    }

}

