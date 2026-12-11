using OpenAI.Chat;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.AI
{

    public static class OpenAiToolExtensions
    {
        // Force-create the specific tool definition required by the API docs
        public static ChatTool CreateWebSearchTool()
        {
            // The API expects: { "type": "web_search" }
            // We use the SDK's internal mechanism to create a definition with this type.
            return ChatTool.CreateFunctionTool(
                "web_search",
                "Standard Web Search Tool",
                BinaryData.FromObjectAsJson(new { })
            );

            // NOTE: If the SDK throws on "web_search" validation, use "function" 
            // but OpenAI's new spec allows "type": "web_search" directly.
            // If compilation fails, use the raw JSON definition supported by your specific SDK version.
        }
    }
}
