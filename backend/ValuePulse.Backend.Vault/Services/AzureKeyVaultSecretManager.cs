using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using System;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Vault.Services
{ 
    /// <summary>
    /// Manages secrets retrieval from Azure Key Vault, supporting tenant-specific naming conventions.
    /// Requires NuGet packages: Azure.Security.KeyVault.Secrets, Azure.Identity
    /// </summary>
    public class AzureKeyVaultSecretManager
    {
        private readonly SecretClient _secretClient;
        private readonly string _tenantSecretNamePrefix; // Optional prefix for tenant separation

        /// <summary>
        /// Initializes a new instance of the AzureKeyVaultSecretManager.
        /// </summary>
        /// <param name="keyVaultUri">The URI of the Azure Key Vault (e.g., "https://YOUR_KEY_VAULT_NAME.vault.azure.net/").</param>
        /// <param name="tenantId">Optional tenant identifier to prepend to secret names (e.g., "tenantA").</param>
        public AzureKeyVaultSecretManager(string keyVaultUri, string tenantId = null)
        {
            if (string.IsNullOrEmpty(keyVaultUri))
            {
                throw new ArgumentNullException(nameof(keyVaultUri), "Key Vault URI cannot be null or empty.");
            }

            // Use DefaultAzureCredential for authentication. This credential type attempts
            // to authenticate in several common environments, including development (Visual Studio,
            // Azure CLI, Azure PowerShell) and production (Azure App Service, Azure Functions,
            // Azure VMs, etc.) using configured identities.
            var credential = new DefaultAzureCredential();

            _secretClient = new SecretClient(new Uri(keyVaultUri), credential);

            // Set the prefix for tenant-specific secret names
            _tenantSecretNamePrefix = string.IsNullOrEmpty(tenantId) ? "" : $"{tenantId}-";

            Console.WriteLine($"AzureKeyVaultSecretManager initialized for Key Vault: {keyVaultUri}");
            if (!string.IsNullOrEmpty(tenantId))
            {
                Console.WriteLine($"Tenant prefix set: '{_tenantSecretNamePrefix}'");
            }
        }

        /// <summary>
        /// Gets a secret from Azure Key Vault.
        /// The actual secret name looked up will be '[tenantId]-[secretName]' if a tenantId was provided during initialization.
        /// </summary>
        /// <param name="secretName">The base name of the secret.</param>
        /// <returns>The secret value.</returns>
        /// <exception cref="Azure.RequestFailedException">Thrown if the secret is not found or an error occurs.</exception>
        public async Task<string> GetSecretAsync(string secretName)
        {
            if (string.IsNullOrEmpty(secretName))
            {
                throw new ArgumentNullException(nameof(secretName), "Secret name cannot be null or empty.");
            }

            // Construct the full secret name using the tenant prefix
            string fullSecretName = $"{_tenantSecretNamePrefix}{secretName}";
            Console.WriteLine($"Attempting to retrieve secret: {fullSecretName}");

            try
            {
                KeyVaultSecret secret = await _secretClient.GetSecretAsync(fullSecretName);
                Console.WriteLine($"Successfully retrieved secret: {fullSecretName}");
                return secret.Value;
            }
            catch (Azure.RequestFailedException ex)
            {
                Console.Error.WriteLine($"Error retrieving secret '{fullSecretName}' from Azure Key Vault: {ex.Message}");
                // Re-throw the exception so the caller can handle it
                throw;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"An unexpected error occurred while retrieving secret '{fullSecretName}': {ex.Message}");
                throw;
            }
        }

        // Note: SecretClient does not require explicit Dispose in this usage pattern
    }

    // Example Usage:
    /*
    public class Program
    {
        public static async Task Main(string[] args)
        {
            // Replace with your actual Key Vault URI
            string keyVaultUri = "https://YOUR_KEY_VAULT_NAME.vault.azure.net/";

            try
            {
                // --- Example with a specific tenant ---
                string tenantAId = "tenantA";
                var tenantASecretManager = new AzureKeyVaultSecretManager(keyVaultUri, tenantAId);

                // Assuming you have a secret named "tenantA-DatabaseConnectionString" in Key Vault
                string tenantADbSecretName = "DatabaseConnectionString";
                try
                {
                    string tenantADbConnectionString = await tenantASecretManager.GetSecretAsync(tenantADbSecretName);
                    Console.WriteLine($"Tenant '{tenantAId}' Database Connection String: {tenantADbConnectionString}");
                }
                catch (Azure.RequestFailedException ex) when (ex.Status == 404)
                {
                     Console.Error.WriteLine($"Secret '{tenantAId}-{tenantADbSecretName}' not found in Key Vault.");
                }
                catch (Exception ex)
                {
                     Console.Error.WriteLine($"Error getting secret for tenant '{tenantAId}': {ex.Message}");
                }


                // --- Example without a specific tenant (using default naming) ---
                var defaultSecretManager = new AzureKeyVaultSecretManager(keyVaultUri);

                // Assuming you have a secret named "ApiSecretKey" in Key Vault
                string apiSecretName = "ApiSecretKey";
                 try
                {
                    string apiSecretValue = await defaultSecretManager.GetSecretAsync(apiSecretName);
                    Console.WriteLine($"Default Api Secret Key: {apiSecretValue}");
                }
                 catch (Azure.RequestFailedException ex) when (ex.Status == 404)
                {
                     Console.Error.WriteLine($"Secret '{apiSecretName}' not found in Key Vault.");
                }
                catch (Exception ex)
                {
                     Console.Error.WriteLine($"Error getting default secret: {ex.Message}");
                }
            }
            catch (ArgumentNullException ex)
            {
                Console.Error.WriteLine($"Configuration Error: {ex.Message}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"An unexpected error occurred during setup: {ex.Message}");
            }

            Console.WriteLine("\nPress any key to exit.");
            Console.ReadKey();
        }
    }
    */

}
