
// Extends the create model with an optional Id for the generate/upsert operation.
using ValuePulse.Backend.Models.API.Explorer;

public class ExplorerUpsertGenerateModel : ExplorerCreateModel
    {
        public string? Id { get; set; }
    }

