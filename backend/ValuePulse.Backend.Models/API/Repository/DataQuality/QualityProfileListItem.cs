using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    /// <summary>
    /// Represents a summarized quality profile for list views, omitting bulky fields.
    /// Corresponds to TypeData.ProfileList item in TypeScript.
    /// </summary>
    public class QualityProfileListItem : DataCommon
    {
        [JsonPropertyName("created")]
        public DateTime Created { get; set; }

        [JsonPropertyName("owner")]
        public UserLight? Owner { get; set; }

        [JsonPropertyName("repository")]
        public RepositoryInfo Repository { get; set; }
    }


}
