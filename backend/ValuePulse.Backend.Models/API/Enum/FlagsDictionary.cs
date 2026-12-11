using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Enum
{
     
    /// <summary>
    /// Represents the detailed structure for a status entry in the JSON.
    /// Matches the objects under the "status" key.
    /// </summary>
    public class StatusDetails
    {
        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("hide")]
        public bool? Hide { get; set; } // Use bool? as 'hide' is optional
    }

    /// <summary>
    /// Helper class to represent the entire JSON structure as a dictionary in C#.
    /// </summary>
    public static class FlagsDictionary
    {
        /// <summary>
        /// Creates and populates a dictionary representing the provided JSON data.
        /// </summary>
        /// <returns>A dictionary mapping top-level keys to their corresponding data structures.</returns>
        public static Dictionary<string, object> CreateDataDictionary()
        {
            var dataDictionary = new Dictionary<string, object>();

            // Populate "platforms"
            dataDictionary.Add("platforms", new Dictionary<string, string>
        {
            { "database", "Database" },
            { "file", "File" },
            { "dashboard", "Dashboard" },
            { "api", "API" }
        });

            // Populate "products"
            dataDictionary.Add("products", new Dictionary<string, string>
        {
            { "database", "Database" },
            { "schema", "Schema" },
            { "table", "Table" },
            { "file", "File" },
            { "dashboard", "Dashboard" },
            { "api", "API" },
            { "view", "View" },
            { "procedure", "Procedure" }
        });

            // Populate "workflows"
            dataDictionary.Add("workflows", new Dictionary<string, string>
        {
            { "pending", "Pending" },
            { "approved", "Approved" },
            { "tracked", "Tracked" },
            { "rejected", "Rejected" },
            { "escalated", "Escalated" }
        });

            // Populate "threads"
            dataDictionary.Add("threads", new Dictionary<string, string>
        {
            { "collection", "Collection" },
            { "dispersed", "Dispersed" }
        });

            // Populate "conversations"
            dataDictionary.Add("conversations", new Dictionary<string, string>
        {
            { "prompt", "Prompt" },
            { "response", "Response" }
        });

            // Populate "modalities"
            dataDictionary.Add("modalities", new Dictionary<string, string>
        {
            { "html", "HTML" },
            { "markdown", "Markdown" },
            { "list", "List" },
            { "buttons", "Buttons" },
            { "cards", "Cards" },
            { "table", "Table" },
            { "disks", "Disks" },
            { "chart", "Chart" }
        });

            // Populate "status" with nested StatusDetails objects
            dataDictionary.Add("status", new Dictionary<string, StatusDetails>
        {
            { "active", new StatusDetails { Label = "Active" } },
            { "disabled", new StatusDetails { Label = "Disabled" } },
            { "suspended", new StatusDetails { Label = "Suspended" } },
            { "certified", new StatusDetails { Label = "Certified" } },
            { "pending", new StatusDetails { Label = "Pending", Hide = true } },
            { "archived", new StatusDetails { Label = "Archived", Hide = true } },
            { "deleted", new StatusDetails { Label = "Deleted", Hide = true } }
        });

            return dataDictionary;
        }
    }

    /*
    // Example Usage:

    // Create the dictionary
    // Dictionary<string, object> jsonData = JsonDataAsDictionary.CreateDataDictionary();

    // Accessing data:

    // Accessing a simple string-to-string dictionary:
    // if (jsonData.TryGetValue("platforms", out object platformsObj) && platformsObj is Dictionary<string, string> platforms)
    // {
    //     if (platforms.TryGetValue("database", out string dbLabel))
    //     {
    //         Console.WriteLine($"Database Platform Label: {dbLabel}"); // Output: Database Platform Label: Database
    //     }
    // }

    // Accessing the dictionary with StatusDetails objects:
    // if (jsonData.TryGetValue("status", out object statusObj) && statusObj is Dictionary<string, StatusDetails> statuses)
    // {
    //     if (statuses.TryGetValue("pending", out StatusDetails pendingStatus))
    //     {
    //         Console.WriteLine($"Pending Status Label: {pendingStatus.Label}"); // Output: Pending Status Label: Pending
    //         Console.WriteLine($"Pending Status Hide: {pendingStatus.Hide}");   // Output: Pending Status Hide: True
    //     }
    //      if (statuses.TryGetValue("active", out StatusDetails activeStatus))
    //     {
    //         Console.WriteLine($"Active Status Label: {activeStatus.Label}"); // Output: Active Status Label: Active
    //         Console.WriteLine($"Active Status Hide: {activeStatus.Hide}");   // Output: Active Status Hide:
    //     }
    // }
    */

}
