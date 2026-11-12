using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Newtonsoft.Json;
using System;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Resources;

namespace ValuePulse.Backend.API.Utility
{
    public interface IAzureKeyVaultService
    {
        Task<ConnectionPost> GetConnectionInfoAsync(string connectionName);
        Task SetConnectionInfoAsync(string connectionName, ConnectionPost connectionInfo);
    }

    public class AzureKeyVaultService : IAzureKeyVaultService
    {
        private readonly SecretClient _secretClient;
        private readonly SecretClient _client;

        public AzureKeyVaultService(IConfiguration config)
        {
            var vaultUrl = config["KeyVault:VaultUrl"];
            var tenantId = "20045e6e-b8dc-442c-8e21-6f68bef76300";
            var clientId = "10f0cad4-54c7-47bf-9904-3c9dc8ff9a9c";
            var clientSecret = "__SET_VIA_ENV_OR_USER_SECRETS__";

            var credentials = new ClientSecretCredential(
                tenantId,
                clientId,
                clientSecret
            );

            _client = new SecretClient(new Uri(vaultUrl), credentials);
        }

        public AzureKeyVaultService(string keyVaultUrl)
        {
            // Connect to Azure Key Vault using DefaultAzureCredential (works for managed identity or environment credentials)
            _secretClient = new SecretClient(new Uri(keyVaultUrl), new DefaultAzureCredential());
        }

        // Get the connection info from Key Vault
        public async Task<ConnectionPost> GetConnectionInfoAsync(string connectionName)
        {
            try
            {
                // Retrieve the secret from Key Vault
                var secret = await _secretClient.GetSecretAsync(connectionName);
                // Deserialize the secret value (JSON string) into the ConnectionInfo object
                return JsonConvert.DeserializeObject<ConnectionPost>(secret.Value.Value);
            }
            catch (Exception ex)
            {
                // Handle error - connection not found or other issues
                throw new InvalidOperationException($"Failed to retrieve the connection info for {connectionName}.", ex);
            }
        }

        // Save the connection info to Key Vault
        public async Task SetConnectionInfoAsync(string connectionName, ConnectionPost connectionInfo)
        {
            try
            {
                // Serialize the ConnectionInfo object into a JSON string
                string json = JsonConvert.SerializeObject(connectionInfo);

                // Store the secret in Key Vault with the connection name
                await _secretClient.SetSecretAsync(connectionName, json);
            }
            catch (Exception ex)
            {
                // Handle error while saving to Key Vault
                throw new InvalidOperationException($"Failed to store the connection info for {connectionName}.", ex);
            }
        }
    }

}



