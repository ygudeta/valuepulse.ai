using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Resources
{
    /// <summary>
    /// Represents a single item within the repository list for a Resource.
    /// Matches the object structure inside the 'repository' array.
    /// </summary>
    public class RepositoryItem
    {
        [JsonProperty("id")]
        public string Id { get; set; } // Assuming UUID is represented as a string

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("path")]
        public string Path { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("note")]
        public string Note { get; set; }
    }

    /*
    // Example JSON structure this class is designed for:
    //{
    //    "id": "resource-a1b2c3d4-e5f6-7890-1234-567890abcdef",
    //    "name": "My Resource",
    //    "connection": {
    //        "id": "conn-xyz",
    //        "name": "My Database Connection"
    //        // ... other Connection.Light properties
    //    },
    //    "repository": [
    //        {
    //            "id": "repo-11223344-5566-7788-99aa-bbccddeeff00",
    //            "name": "Table A",
    //            "type": "table",
    //            "note": "Main data table"
    //        },
    //        {
    //            "id": "repo-aabbccdd-eeff-1122-3344-556677889900",
    //            "name": "View B",
    //            "type": "view",
    //            "note": "Aggregated view"
    //        }
    //        // ... more repository items
    //    ]
    //}

    // Example Usage (assuming you have the JSON string in jsonResourceString):
    // string jsonResourceString = "...";

    // Using Newtonsoft.Json:
    // Resource resource = JsonConvert.DeserializeObject<Resource>(jsonResourceString);

    // Or using System.Text.Json:
    // Resource resource = System.Text.Json.JsonSerializer.Deserialize<Resource>(jsonResourceString);

    // Accessing data:
    // Console.WriteLine($"Resource ID: {resource.Id}");
    // Console.WriteLine($"Resource Name: {resource.Name}");

    // Accessing nested connection:
    // if (resource.Connection != null)
    // {
    //     Console.WriteLine($"Parent Connection Name: {resource.Connection.Name}");
    // }

    // Accessing repository items:
    // if (resource.Repository != null)
    // {
    //     Console.WriteLine($"Number of repository items: {resource.Repository.Count}");
    //     foreach (var repoItem in resource.Repository)
    //     {
    //         Console.WriteLine($"- Repo ID: {repoItem.Id}, Name: {repoItem.Name}, Type: {repoItem.Type}");
    //     }
    // }
    */

}
