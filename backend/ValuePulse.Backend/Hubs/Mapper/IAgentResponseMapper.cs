using ValuePulse.Backend.API.Hubs.Mapper;

public interface IAgentResponseMapper
{
    List<FormatCompoundBaseDto> MapToResponseChunks(object agentResult);
}

// --- END OF COMPLETE AgentResponseMapper.cs ---