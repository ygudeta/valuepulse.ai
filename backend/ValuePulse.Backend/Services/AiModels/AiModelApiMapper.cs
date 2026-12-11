using ValuePulse.Backend.Models.API.AIModels;

namespace ValuePulse.Backend.API.Services.AiModels;

internal static class AiModelApiMapper
{
    public static AiModelDto ToApiModel(AiModelDto model) =>
        new()
        {
            Id = model.Id,
            Name = model.Name,
            Description = model.Description,
            Image = model.Image,
            Costs = ToApiCosts(model.Costs),
            Limits = ToApiLimits(model.Limits)
        };

    private static AiModelCostsDto ToApiCosts(AiModelCostsDto costs) =>
        new()
        {
            Input = costs.Input,
            Output = costs.Output,
            Reason = costs.Reason is > 0 ? costs.Reason : null,
            Cache = costs.Cache is > 0 ? costs.Cache : null
        };

    private static AiModelLimitsDto ToApiLimits(AiModelLimitsDto limits) =>
        new()
        {
            Context = limits.Context,
            Output = limits.Output is > 0 ? limits.Output : null
        };
}
