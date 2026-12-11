namespace ValuePulse.Backend.API.Services.AiModels;

public sealed class AiComponentSelectionException : Exception
{
    public AiComponentSelectionException(string message, int statusCode)
        : base(message)
    {
        StatusCode = statusCode;
    }

    public int StatusCode { get; }
}
