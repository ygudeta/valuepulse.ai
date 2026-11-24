using System;
using System.Collections.Generic;

using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Enum
{
    /// <summary>
    /// Represents a single authentication method.
    /// </summary>
    public class AuthMethod
    {
        [JsonProperty("method")]
        public string Method { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("credentials")]
        public List<AuthCredential> Credentials { get; set; }
    }

    /// <summary>
    /// Represents a single credential parameter for an authentication method.
    /// </summary>
    public class AuthCredential
    {
        [JsonProperty("key")]
        public string Key { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }

        // This property will only be included in the JSON if its value is not null.
        [JsonProperty("required", NullValueHandling = NullValueHandling.Ignore)]
        public bool? Required { get; set; }

        // This property will only be included in the JSON if its value is not null.
        [JsonProperty("defer", NullValueHandling = NullValueHandling.Ignore)]
        public bool? Defer { get; set; }
    }

    /// <summary>
    /// Provides a method to create a list of AuthMethod objects
    /// populated from predefined authentication method data.
    /// </summary>
    public static class AuthMethodProvider
    {
        /// <summary>
        /// Creates and populates a list of AuthMethod objects.
        /// </summary>
        /// <returns>A List of AuthMethod objects.</returns>
        public static List<AuthMethod> CreateAuthMethods()
        {
            var authMethods = new List<AuthMethod>
            {
                // Storage: Amazon S3
                new AuthMethod { Method = "accesskey", Label = "Access key", Credentials = new List<AuthCredential> {
                    new AuthCredential { Key = "accessKeyId", Label = "Access key ID", Required = true },
                    new AuthCredential { Key = "secretAccessKey", Label = "Secret access key", Required = true } } },
                new AuthMethod { Method = "iamrole", Label = "Server IAM role", Credentials = new List<AuthCredential>() },
                // Storage: Azure Data Lake Storage / Blob
                new AuthMethod { Method = "accountkey", Label = "Account key", Credentials = new List<AuthCredential> {
                    new AuthCredential { Key = "accountKey", Label = "Account key", Required = true } } },
                new AuthMethod { Method = "sastoken", Label = "SAS token", Credentials = new List<AuthCredential> {
                    new AuthCredential { Key = "sasToken", Label = "SAS token", Required = true } } },
                new AuthMethod { Method = "connectionstring", Label = "Connection string", Credentials = new List<AuthCredential> {
                    new AuthCredential { Key = "connectionString", Label = "Connection string", Required = true } } },

                // Populate "userpass"
                new AuthMethod
                {
                    Method = "userpass",
                    Label = "Username & Password",
                    Credentials = new List<AuthCredential>
                    {
                        new AuthCredential { Key = "username", Label = "Username", Required = true },
                        new AuthCredential { Key = "password", Label = "Password", Required = true }
                    }
                },

                // Key pair (Snowflake service users: the private key signs a JWT, no password)
                new AuthMethod
                {
                    Method = "keypair",
                    Label = "Key Pair",
                    Credentials = new List<AuthCredential>
                    {
                        new AuthCredential { Key = "username", Label = "Username", Required = true },
                        new AuthCredential { Key = "privateKey", Label = "Private Key (PEM)", Required = true }
                    }
                },

                // Populate "sso"
                new AuthMethod
                {
                    Method = "sso",
                    Label = "Single Sign-On",
                    Credentials = new List<AuthCredential>
                    {
                        new AuthCredential { Key = "token", Label = "JWT/SAML Token", Required = true }
                    }
                },

                // Populate "mfa"
                new AuthMethod
                {
                    Method = "mfa",
                    Label = "Multi-Factor Authentication",
                    Credentials = new List<AuthCredential>
                    {
                        new AuthCredential { Key = "username", Label = "Username", Required = true },
                        new AuthCredential { Key = "password", Label = "Password", Required = true },
                        // The original C# had a "token" for MFA which is not in the target JSON. It has been removed.
                        new AuthCredential { Key = "code", Label = "OTP code", Defer = true }
                    }
                },

                // Populate "ad"
                new AuthMethod
                {
                    Method = "ad",
                    Label = "Active Directory",
                    Credentials = new List<AuthCredential>
                    {
                        new AuthCredential { Key = "username", Label = "Username", Required = true },
                        new AuthCredential { Key = "password", Label = "Password", Required = true }
                    }
                },

                // Populate "ldap"
                new AuthMethod
                {
                    Method = "ldap",
                    Label = "Lightweight Directory Access Protocol",
                    Credentials = new List<AuthCredential>
                    {
                        new AuthCredential { Key = "username", Label = "Username", Required = true },
                        new AuthCredential { Key = "password", Label = "Password", Required = true }
                    }
                },

                // Populate "kerberos"
                new AuthMethod
                {
                    Method = "kerberos",
                    Label = "Kerberos Authentication",
                    Credentials = new List<AuthCredential>
                    {
                        new AuthCredential { Key = "username", Label = "Username", Required = true },
                        new AuthCredential { Key = "password", Label = "Password", Required = true },
                        new AuthCredential { Key = "principal", Label = "Service Principal", Required = true },
                        new AuthCredential { Key = "ticket", Label = "Ticket" }
                    }
                },

                // Populate "pam"
                new AuthMethod
                {
                    Method = "pam",
                    Label = "Pluggable Authentication Modules",
                    Credentials = new List<AuthCredential>
                    {
                        new AuthCredential { Key = "username", Label = "Username", Required = true },
                        new AuthCredential { Key = "password", Label = "Password", Required = true }
                    }
                },

                // Populate "cba"
                new AuthMethod
                {
                    Method = "cba",
                    Label = "Certificate-Based Authentication",
                    Credentials = new List<AuthCredential>
                    {
                        new AuthCredential { Key = "certificate", Label = "Client Certificate", Required = true },
                        new AuthCredential { Key = "privatekey", Label = "Private Key" }
                    }
                },

                // Populate "serviceaccount"
                new AuthMethod
                {
                    Method = "serviceaccount",
                    Label = "Service Account",
                    Credentials = new List<AuthCredential>
                    {
                        new AuthCredential { Key = "private_key_id", Label = "Private Key ID", Required = true },
                        new AuthCredential { Key = "private_key", Label = "Private Key", Required = true },
                        new AuthCredential { Key = "client_email", Label = "Client Email", Required = true },
                        new AuthCredential { Key = "auth_uri", Label = "Auth URI", Required = true },
                        new AuthCredential { Key = "token_uri", Label = "Token URI", Required = true },
                        new AuthCredential { Key = "auth_provider_x509_cert_url", Label = "Auth Provider Cert URL", Required = false },
                        new AuthCredential { Key = "client_x509_cert_url", Label = "Client Cert URL", Required = false },
                        new AuthCredential { Key = "universe_domain", Label = "Universe Domain", Required = false }
                    }
                },

                // Populate "oauth"
                new AuthMethod
                {
                    Method = "oauth",
                    Label = "Open Authentication",
                    Credentials = new List<AuthCredential>
                    {
                        new AuthCredential { Key = "id", Label = "Client ID", Required = true },
                        new AuthCredential { Key = "secret", Label = "Client Secret", Required = true },
                        new AuthCredential { Key = "scope", Label = "Scope" }
                    }
                }
            };

            return authMethods;
        }

        /// <summary>
        /// Human-readable label for a known auth method key (from <see cref="CreateAuthMethods"/>), or the original string if unknown.
        /// </summary>
        public static string GetLabelForAuthMethod(string? method)
        {
            if (string.IsNullOrWhiteSpace(method)) return method ?? string.Empty;
            var trimmed = method.Trim();
            foreach (var x in CreateAuthMethods())
            {
                if (string.Equals(x.Method, trimmed, StringComparison.OrdinalIgnoreCase))
                    return x.Label;
            }

            return trimmed;
        }
    }
}