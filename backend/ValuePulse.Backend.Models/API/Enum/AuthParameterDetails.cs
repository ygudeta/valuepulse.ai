namespace ValuePulse.Backend.Models.API.Enum
{

    using Newtonsoft.Json; // Or using System.Text.Json.Serialization;
                           // --- Classes to Match the JSON Structure ---


    /// <summary>
    /// Represents the details of a parameter within an authentication method's credentials.
    /// Matches the objects under the "credentials" properties.
    /// </summary>
    public class AuthParameterDetails
    {
        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("required")]
        public bool Required { get; set; }

        [JsonProperty("defer")]
        // Use bool? as 'defer' is optional (only present in 'code' parameter for 'mfa')
        public bool? Defer { get; set; }
    }

    /*
    // Example Usage:

    // Create the authentication method dictionary
    // Dictionary<string, AuthMethodDetails> authMethodDictionary = AuthMethodDictionaryHelper.CreateAuthMethodDictionary();

    // Accessing a specific authentication method by its key:
    // if (authMethodDictionary.TryGetValue("userpass", out AuthMethodDetails userPassMethod))
    // {
    //     Console.WriteLine($"Auth Method Label: {userPassMethod.Label}"); // Output: Auth Method Label: Username & Password
    //     Console.WriteLine("Credentials:");
    //     foreach (var credentialEntry in userPassMethod.Credentials)
    //     {
    //         string paramName = credentialEntry.Key;
    //         AuthParameterDetails paramDetails = credentialEntry.Value;
    //         Console.WriteLine($"- Parameter: {paramName}, Label: {paramDetails.Label}, Required: {paramDetails.Required}, Defer: {paramDetails.Defer ?? false}");
    //     }
    // }

    // Accessing a parameter detail directly:
    // if (authMethodDictionary.TryGetValue("mfa", out AuthMethodDetails mfaMethod) &&
    //     mfaMethod.Credentials.TryGetValue("code", out AuthParameterDetails otpCodeParam))
    // {
    //      Console.WriteLine($"OTP Code Parameter Label: {otpCodeParam.Label}"); // Output: OTP Code Parameter Label: OTP code
    //      Console.WriteLine($"OTP Code Required: {otpCodeParam.Required}");     // Output: OTP Code Required: False
    //      Console.WriteLine($"OTP Code Defer: {otpCodeParam.Defer ?? false}");   // Output: OTP Code Defer: True
    // }
    */


}
