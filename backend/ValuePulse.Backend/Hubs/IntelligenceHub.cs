using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using System;
using System.Threading.Tasks; 

namespace ValuePulse.Backend.API.Hubs
{
    public class IntelligenceHub : Hub
    {
        private readonly ILogger<IntelligenceHub> _logger;
        private readonly IntelligenceDispatcher _dispatcher;

        public IntelligenceHub(
            ILogger<IntelligenceHub> logger,
            IntelligenceDispatcher dispatcher)
        {
            _logger = logger;
            _dispatcher = dispatcher;
        }

        public override async Task OnConnectedAsync()
        {
            _logger.LogInformation("Client connected to Intelligence Hub: {ConnectionId}", Context.ConnectionId);
            await base.OnConnectedAsync();
        }

        /// <summary>
        /// THE SINGLE ENTRY POINT FOR ALL UI REQUESTS.
        /// </summary>
        public async Task<IntelligenceResponse> ExecuteAsync(IntelligenceRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.SessionId))
            {
                return IntelligenceResponse.Fail(request?.RequestId ?? Guid.NewGuid().ToString(), "Invalid request or missing SessionId.");
            }

            // Ensure the client is in the session group for scoped telemetry broadcasting
            await Groups.AddToGroupAsync(Context.ConnectionId, request.SessionId);

            _logger.LogInformation("Processing {Action} for Session {SessionId} (Request: {RequestId})",
                request.Action, request.SessionId, request.RequestId);

            try
            {
                // Dispatch the request to the central router
                return await _dispatcher.DispatchAsync(request, Context.ConnectionId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fatal error executing {Action} (Request: {RequestId})", request.Action, request.RequestId);
                return IntelligenceResponse.Fail(request.RequestId, $"An unexpected error occurred: {ex.Message}");
            }
        }
    }
}