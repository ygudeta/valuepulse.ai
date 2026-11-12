using Amazon;
using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;
using System;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Vault.Services
{
    /// <summary>
    /// Manages secrets retrieval from AWS Secrets Manager, supporting tenant-specific naming conventions.
    /// Requires NuGet package: AWSSDK.SecretsManager
    /// AWS credentials should be configured via standard AWS methods (environment variables,
    /// shared credential file, IAM roles, etc.).
    /// </summary>
    public class AwsSecretsManagerSecretManager
    {
        private readonly IAmazonSecretsManager _secretsManagerClient;
        private readonly string _tenantSecretNamePrefix; // Optional prefix for tenant separation

        /// <summary>
        /// Initializes a new instance of the AwsSecretsManagerSecretManager.
        /// </summary>
        /// <param name="regionEndpoint">The AWS region endpoint (e.g., RegionEndpoint.USWest2).</param>
        /// <param name="tenantId">Optional tenant identifier to prepend to secret names (e.g., "tenantA").</param>
        public AwsSecretsManagerSecretManager(RegionEndpoint regionEndpoint, string tenantId = null)
        {
            if (regionEndpoint == null)
            {
                throw new ArgumentNullException(nameof(regionEndpoint), "AWS RegionEndpoint cannot be null.");
            }

            // The AmazonSecretsManagerClient will automatically use the default AWS credential
            // provider chain to find credentials.
            _secretsManagerClient = new AmazonSecretsManagerClient(regionEndpoint);

            // Set the prefix for tenant-specific secret names
            _tenantSecretNamePrefix = string.IsNullOrEmpty(tenantId) ? "" : $"{tenantId}/"; // Using '/' for path-like structure

            Console.WriteLine($"AwsSecretsManagerSecretManager initialized for region: {regionEndpoint.SystemName}");
            if (!string.IsNullOrEmpty(tenantId))
            {
                Console.WriteLine($"Tenant prefix set: '{_tenantSecretNamePrefix}'");
            }
        }

        /// <summary>
        /// Gets a secret from AWS Secrets Manager.
        /// The actual secret name looked up will be '[tenantId]/[secretName]' if a tenantId was provided during initialization.
        /// </summary>
        /// <param name="secretName">The base name of the secret.</param>
        /// <returns>The secret value.</returns>
        /// <exception cref="ResourceNotFoundException">Thrown if the secret is not found.</exception>
        /// <exception cref="Exception">Thrown for other AWS Secrets Manager errors.</exception>
        public async Task<string> GetSecretAsync(string secretName)
        {
            if (string.IsNullOrEmpty(secretName))
            {
                throw new ArgumentNullException(nameof(secretName), "Secret name cannot be null or empty.");
            }

            // Construct the full secret name using the tenant prefix
            // AWS Secrets Manager often uses '/' for path-like organization
            string fullSecretName = $"{_tenantSecretNamePrefix}{secretName}";
            Console.WriteLine($"Attempting to retrieve secret: {fullSecretName}");

            var request = new GetSecretValueRequest
            {
                SecretId = fullSecretName,
                VersionStage = "AWSCURRENT", // Get the current version
            };

            try
            {
                GetSecretValueResponse response = await _secretsManagerClient.GetSecretValueAsync(request);

                // Decrypts secret using the associated KMS key.
                // Depending on whether the secret is a string or binary, one of these fields will be populated.
                if (response.SecretString != null)
                {
                    Console.WriteLine($"Successfully retrieved secret: {fullSecretName}");
                    return response.SecretString;
                }
                else if (response.SecretBinary != null)
                {
                    // Handle binary secret if necessary
                    // For connection strings, SecretString is typically used
                    Console.Error.WriteLine($"Retrieved secret '{fullSecretName}' is binary, not string.");
                    throw new InvalidOperationException($"Secret '{fullSecretName}' is binary, expected string.");
                }
                else
                {
                    Console.Error.WriteLine($"Retrieved secret '{fullSecretName}' has no value.");
                    throw new InvalidOperationException($"Secret '{fullSecretName}' has no value.");
                }
            }
            catch (ResourceNotFoundException ex)
            {
                Console.Error.WriteLine($"Secret '{fullSecretName}' was not found in AWS Secrets Manager.");
                // Re-throw the exception so the caller can handle it
                throw ex;
            }
            catch (InvalidRequestException ex)
            {
                Console.Error.WriteLine($"Invalid request to AWS Secrets Manager for secret '{fullSecretName}': {ex.Message}");
                throw ex;
            }
            catch (InvalidParameterException ex)
            {
                Console.Error.WriteLine($"Invalid parameter for AWS Secrets Manager request for secret '{fullSecretName}': {ex.Message}");
                throw ex;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"An unexpected AWS Secrets Manager error occurred for secret '{fullSecretName}': {ex.Message}");
                throw ex;
            }
        }

        /// <summary>
        /// Disposes the AWS Secrets Manager client.
        /// </summary>
        public void Dispose()
        {
            _secretsManagerClient?.Dispose();
            Console.WriteLine("AWS Secrets Manager client disposed.");
        }
    }

    // Example Usage:
    /*
    public class Program
    {
        public static async Task Main(string[] args)
        {
            // Replace with your actual AWS Region Endpoint
            RegionEndpoint awsRegion = RegionEndpoint.USWest2; // Example region

            try
            {
                // --- Example with a specific tenant ---
                string tenantAId = "tenantA";
                using (var tenantASecretManager = new AwsSecretsManagerSecretManager(awsRegion, tenantAId))
                {
                    // Assuming you have a secret named "tenantA/DatabaseConnectionString" in Secrets Manager
                    string tenantADbSecretName = "DatabaseConnectionString";
                    try
                    {
                        string tenantADbConnectionString = await tenantASecretManager.GetSecretAsync(tenantADbSecretName);
                        Console.WriteLine($"Tenant '{tenantAId}' Database Connection String: {tenantADbConnectionString}");
                    }
                     catch (ResourceNotFoundException)
                     {
                          Console.Error.WriteLine($"Secret '{tenantAId}/{tenantADbSecretName}' not found in AWS Secrets Manager.");
                     }
                    catch (Exception ex)
                    {
                         Console.Error.WriteLine($"Error getting secret for tenant '{tenantAId}': {ex.Message}");
                    }
                } // using statement ensures Dispose is called

                // --- Example without a specific tenant (using default naming) ---
                using (var defaultSecretManager = new AwsSecretsManagerSecretManager(awsRegion))
                {
                    // Assuming you have a secret named "ApiSecretKey" in Secrets Manager
                    string apiSecretName = "ApiSecretKey";
                     try
                    {
                        string apiSecretValue = await defaultSecretManager.GetSecretAsync(apiSecretName);
                        Console.WriteLine($"Default Api Secret Key: {apiSecretValue}");
                    }
                     catch (ResourceNotFoundException)
                     {
                          Console.Error.WriteLine($"Secret '{apiSecretName}' not found in AWS Secrets Manager.");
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
