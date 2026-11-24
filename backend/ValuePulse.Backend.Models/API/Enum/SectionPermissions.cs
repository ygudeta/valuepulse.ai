namespace ValuePulse.Backend.Models.API.Enum
{
    /// <summary>
    /// Represents the dictionary of permission key-value pairs within a section.
    /// Matches the object under the "permissions" key for each section.
    /// </summary>
    public class SectionPermissions : Dictionary<string, string>
    {
        // Inheriting from Dictionary<string, string> is a direct way to map
        // the JSON object with string keys and string values.
    }

    /*
    // Example Usage:

    // Create the permissions dictionary
    // Dictionary<string, SectionDetails> permissionsData = PermissionsDictionaryHelper.CreatePermissionsDictionary();

    // Accessing data:

    // Accessing a specific section by its key:
    // if (permissionsData.TryGetValue("products", out SectionDetails productsSection))
    // {
    //     Console.WriteLine($"Section Label: {productsSection.Label}"); // Output: Section Label: Products
    //     Console.WriteLine("Permissions:");
    //     foreach (var permission in productsSection.Permissions)
    //     {
    //         Console.WriteLine($"- Key: {permission.Key}, Description: {permission.Value}");
    //     }
    // }

    // Accessing a specific permission description:
    // if (permissionsData.TryGetValue("resources", out SectionDetails resourcesSection) &&
    //     resourcesSection.Permissions.TryGetValue("modelsCreate", out string createModelsDescription))
    // {
    //      Console.WriteLine($"Create Models Description: {createModelsDescription}"); // Output: Create Models Description: Create models
    // }
    */

}
