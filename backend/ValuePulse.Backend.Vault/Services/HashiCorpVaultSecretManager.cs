using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using VaultSharp;
using VaultSharp.Core;
using VaultSharp.V1.AuthMethods.Token; // Example using Token authentication
using VaultSharp.V1.Commons;

namespace ValuePulse.Backend.Vault.Services
{ 
    /// <summary>
    /// Manages secrets retrieval from HashiCorp Vault, supporting tenant-specific paths.
    /// Requires NuGet package: VaultSharp
    /// Authentication method shown is Token, but VaultSharp supports many others.
    /// </summary>
    public class HashiCorpVaultSecretManager : IDisposable
    {
        private readonly IVaultClient _vaultClient;
        private readonly string _tenantSecretPathPrefix; // Optional path prefix for tenant separation

        /// <summary>
        /// Initializes a new instance of the HashiCorpVaultSecretManager.
        /// </summary>
        /// <param name="vaultAddress">The address of the Vault server (e.g., "http://127.0.0.1:8200/").</param>
        /// <param name="vaultToken">The Vault authentication token.</param> // Using Token auth for simplicity
        /// <param name="tenantId">Optional tenant identifier to include in the secret path (e.g., "tenantA").</param>
        /// <param name="secretsMountPoint">The mount point for the secrets engine (default is "secret").</param>
        public HashiCorpVaultSecretManager(string vaultAddress, string vaultToken, string tenantId = null, string secretsMountPoint = "secret")
        {
            if (string.IsNullOrEmpty(vaultAddress))
            {
                throw new ArgumentNullException(nameof(vaultAddress), "Vault address cannot be null or empty.");
            }
            if (string.IsNullOrEmpty(vaultToken))
            {
                throw new ArgumentNullException(nameof(vaultToken), "Vault token cannot be null or empty.");
            }
            if (string.IsNullOrEmpty(secretsMountPoint))
            {
                throw new ArgumentNullException(nameof(secretsMountPoint), "Secrets mount point cannot be null or empty.");
            }


            // Configure Vault client settings
            var clientSettings = new VaultClientSettings(vaultAddress, new TokenAuthMethodInfo(vaultToken));

            // Initialize the Vault client
            _vaultClient = new VaultClient(clientSettings);

            // Set the path prefix for tenant-specific secrets
            // Using the secrets mount point and optional tenantId
            _tenantSecretPathPrefix = string.IsNullOrEmpty(tenantId) ?
                                      $"{secretsMountPoint}/data/" : // KV Version 2 path structure
                                      $"{secretsMountPoint}/data/{tenantId}/"; // KV Version 2 path structure with tenant

            Console.WriteLine($"HashiCorpVaultSecretManager initialized for Vault: {vaultAddress}");
            Console.WriteLine($"Secrets Mount Point: {secretsMountPoint}");
            if (!string.IsNullOrEmpty(tenantId))
            {
                Console.WriteLine($"Tenant path prefix set: '{_tenantSecretPathPrefix}'");
            }
        }

        /// <summary>
        /// Gets a secret from HashiCorp Vault.
        /// The actual secret path looked up will be '[mount_point]/data/[tenantId]/[secretPath]'
        /// if a tenantId was provided, otherwise '[mount_point]/data/[secretPath]' (for KV v2).
        /// </summary>
        /// <param name="secretPath">The path to the secret within the tenant/mount point.</param>
        /// <param name="secretKey">The specific key within the secret data to retrieve (Vault secrets can store multiple key-value pairs).</param>
        /// <returns>The secret value.</returns>
        /// <exception cref="VaultApiException">Thrown if the secret is not found or an error occurs.</exception>
        /// <exception cref="KeyNotFoundException">Thrown if the specified secret key is not found in the retrieved secret data.</exception>
        public async Task<string> GetSecretAsync(string secretPath, string secretKey)
        {
            if (string.IsNullOrEmpty(secretPath))
            {
                throw new ArgumentNullException(nameof(secretPath), "Secret path cannot be null or empty.");
            }
            if (string.IsNullOrEmpty(secretKey))
            {
                throw new ArgumentNullException(nameof(secretKey), "Secret key cannot be null or empty.");
            }

            // Construct the full secret path using the tenant prefix
            // Note: Vault KV v2 requires "/data/" in the path for read operations
            string fullSecretPath = $"{_tenantSecretPathPrefix}{secretPath}";
            Console.WriteLine($"Attempting to retrieve secret from path: {fullSecretPath} with key: {secretKey}");

            try
            {
                // Read the secret data from the specified path
                // Use ReadSecretAsync for KV version 2
                Secret<SecretData> secret = await _vaultClient.V1.Secrets.KeyValue.V2.ReadSecretAsync(
                    path: secretPath, // The path relative to the mount point and tenant prefix
                    mountPoint: _tenantSecretPathPrefix.Split('/')[0]); // Extract the mount point

                if (secret?.Data?.Data == null)
                {
                    throw new VaultApiException($"Secret data is null at path: {fullSecretPath}");
                }

                // Retrieve the specific key from the secret data
                if (secret.Data.Data.TryGetValue(secretKey, out object secretValueObject))
                {
                    string secretValue = secretValueObject?.ToString();
                    Console.WriteLine($"Successfully retrieved secret key '{secretKey}' from path: {fullSecretPath}");
                    return secretValue;
                }
                else
                {
                    throw new KeyNotFoundException($"Secret key '{secretKey}' not found in data at path: {fullSecretPath}");
                }
            }
            catch (VaultApiException ex)
            {
                Console.Error.WriteLine($"Error retrieving secret from Vault path '{fullSecretPath}': {ex.Message}");
                // Re-throw the exception so the caller can handle it
                throw;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"An unexpected error occurred while retrieving secret from Vault path '{fullSecretPath}': {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Disposes the Vault client if it implements IDisposable (VaultSharp client does not typically require explicit Dispose).
        /// Included for completeness if the underlying client changes or holds disposable resources.
        /// </summary>
        public void Dispose()
        {
            // VaultSharp client typically does not require explicit Dispose for its default HttpClient
            // If you configure it with a custom HttpClient that needs disposing, handle it here.
            Console.WriteLine("HashiCorp Vault client wrapper disposed.");
        }
    }

    // Example Usage:
    /*
    public class Program
    {
        public static async Task Main(string[] args)
        {
            // Replace with your actual Vault Address and Token
            string vaultAddress = "http://127.0.0.1:8200/"; // Default local Vault address
            string vaultToken = "YOUR_VAULT_TOKEN"; // Replace with a valid token

            // Assuming you have a KV Version 2 secrets engine mounted at 'secret'
            // And secrets stored like:
            // secret/data/tenantA/Database -> { "ConnectionString": "..." }
            // secret/data/Api -> { "SecretKey": "..." }

            try
            {
                // --- Example with a specific tenant ---
                string tenantAId = "tenantA";
                using (var tenantASecretManager = new HashiCorpVaultSecretManager(vaultAddress, vaultToken, tenantAId))
                {
                    // Assuming the secret path relative to the tenant prefix is "Database"
                    string tenantADbSecretPath = "Database";
                    string tenantADbSecretKey = "ConnectionString";
                    try
                    {
                        string tenantADbConnectionString = await tenantASecretManager.GetSecretAsync(tenantADbSecretPath, tenantADbSecretKey);
                        Console.WriteLine($"Tenant '{tenantAId}' Database Connection String: {tenantADbConnectionString}");
                    }
                     catch (VaultApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
                     {
                          Console.Error.WriteLine($"Secret not found at path '{tenantAId}/{tenantADbSecretPath}' in Vault.");
                     }
                     catch (KeyNotFoundException ex)
                     {
                          Console.Error.WriteLine($"Secret key '{tenantADbSecretKey}' not found in data at path '{tenantAId}/{tenantADbSecretPath}'.");
                     }
                    catch (Exception ex)
                    {
                         Console.Error.WriteLine($"Error getting secret for tenant '{tenantAId}': {ex.Message}");
                    }
                } // using statement ensures Dispose is called

                // --- Example without a specific tenant ---
                 using (var defaultSecretManager = new HashiCorpVaultSecretManager(vaultAddress, vaultToken))
                {
                    // Assuming the secret path is "Api"
                    string apiSecretPath = "Api";
                    string apiSecretKey = "SecretKey";
                     try
                    {
                        string apiSecretValue = await defaultSecretManager.GetSecretAsync(apiSecretPath, apiSecretKey);
                        Console.WriteLine($"Default Api Secret Key: {apiSecretValue}");
                    }
                     catch (VaultApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
                     {
                          Console.Error.WriteLine($"Secret not found at path '{apiSecretPath}' in Vault.");
                     }
                     catch (KeyNotFoundException ex)
                     {
                          Console.Error.WriteLine($"Secret key '{apiSecretKey}' not found in data at path '{apiSecretPath}'.");
                     }
                    catch (Exception ex)
                    {
                         Console.Error.WriteLine($"Error getting default secret: {ex.Message}");
                    }
                } // using statement ensures Dispose is called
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
