using System.Text;
using System.Text.Json;

namespace ValuePulse.Backend.Models.Graph
{
    /// <summary>
    /// Single source of truth for the full data-classification taxonomy.
    /// Parsed once at static init; used by both the AI classifier agent and the persistence layer.
    /// </summary>
    public static class ClassificationTaxonomy
    {
        private static readonly Dictionary<string, string> _categoryMap;
        private static readonly Dictionary<string, DataClassification> _attributeMap;
        private static readonly List<ClassificationCategory> _categories;

        public const string TaxonomyJson = @"[
            { ""key"": ""identifiers"", ""label"": ""Identifiers"", ""attributes"": [
                { ""key"": ""class.identifier"", ""label"": ""Primary or surrogate keys"" },
                { ""key"": ""class.uuid"", ""label"": ""Universally unique identifiers"" },
                { ""key"": ""class.account_number"", ""label"": ""System or customer account IDs"" },
                { ""key"": ""class.session_id"", ""label"": ""User or system session identifiers""},
                { ""key"": ""class.household_id"", ""label"": ""Household identifiers""}
            ] },
            { ""key"": ""pii"", ""label"": ""PII"", ""attributes"": [
                { ""key"": ""class.name"", ""label"": ""First name, last name, or full name"" },
                { ""key"": ""class.email_address"", ""label"": ""Email addresses"" },
                { ""key"": ""class.phone_number"", ""label"": ""Phone or mobile numbers"" },
                { ""key"": ""class.date_of_birth"", ""label"": ""Date of birth or a person's age"" },
                { ""key"": ""class.gender"", ""label"": ""Gender field values"" },
                { ""key"": ""class.ssn"", ""label"": ""Social Security Numbers (US)"" },
                { ""key"": ""class.passport_number"", ""label"": ""Passport numbers (global)"" },
                { ""key"": ""class.driver_license"", ""label"": ""Driver's license numbers"" },
                { ""key"": ""class.itin"", ""label"": ""Individual Taxpayer Identification Number"" },
                { ""key"": ""class.national_identifier"", ""label"": ""National ID numbers (e.g., NIN)""},
                { ""key"": ""class.aadhaar_number"", ""label"": ""Aadhaar numbers (India)""},
                { ""key"": ""class.national_insurance_number"", ""label"": ""National Insurance Number (UK)""},
                { ""key"": ""class.nhs_number"", ""label"": ""NHS Number (UK)""},
                { ""key"": ""class.nif_number"", ""label"": ""Número de Identificación Fiscal (Spain)""}
            ] },
            { ""key"": ""financial"", ""label"": ""Financial"", ""attributes"": [
                { ""key"": ""class.monetary_amount"", ""label"": ""Monetary value or amount"" },
                { ""key"": ""class.currency_code"", ""label"": ""ISO 4217 currency code"" },
                { ""key"": ""class.exchange_rate"", ""label"": ""Currency exchange rate"" },
                { ""key"": ""class.credit_card"", ""label"": ""Credit or debit card numbers (PCI)"" },
                { ""key"": ""class.card_expiry"", ""label"": ""Credit or debit card expiration date""},
                { ""key"": ""class.card_cvv_cvc"", ""label"": ""Card verification value/code""},
                { ""key"": ""class.card_pin_block"", ""label"": ""Encrypted Personal Identification Number block""},
                { ""key"": ""class.track_data"", ""label"": ""Magnetic stripe (track 1/2) data""},
                { ""key"": ""class.pan_token"", ""label"": ""Payment Account Number token""},
                { ""key"": ""class.bank_account_number"", ""label"": ""Bank account numbers (domestic)"" },
                { ""key"": ""class.us_bank_number"", ""label"": ""US routing/account numbers"" },
                { ""key"": ""class.iban_code"", ""label"": ""International Bank Account Number"" },
                { ""key"": ""class.swift_bic"", ""label"": ""SWIFT/BIC bank identifiers"" },
                { ""key"": ""class.tax_id"", ""label"": ""Tax IDs (TIN, VAT ID, EIN)"" },
                { ""key"": ""class.loan_number"", ""label"": ""Loan account number""},
                { ""key"": ""class.trading_account"", ""label"": ""Trading or brokerage account number""},
                { ""key"": ""class.sepa_mandate_id"", ""label"": ""SEPA mandate identifier""},
                { ""key"": ""class.payment_instrument_token"", ""label"": ""Generic payment instrument token""},
                { ""key"": ""class.legal_entity_identifier"", ""label"": ""Legal Entity Identifier (LEI)""},
                { ""key"": ""class.mifid_trade_id"", ""label"": ""MiFID trade identifier""}
            ] },
            { ""key"": ""operational"", ""label"": ""Operational"", ""attributes"": [
                { ""key"": ""class.status_flag"", ""label"": ""Boolean status flag (e.g., is_active)"" },
                { ""key"": ""class.lifecycle_state"", ""label"": ""Stage in a process or workflow"" },
                { ""key"": ""class.category"", ""label"": ""A categorical value from a set of options"" },
                { ""key"": ""class.count"", ""label"": ""Count of things (seats, items, events)"" },
                { ""key"": ""class.quantity"", ""label"": ""Quantity, capacity or volume"" },
                { ""key"": ""class.duration"", ""label"": ""Duration or age of a thing (hours, days, years)"" },
                { ""key"": ""class.distance"", ""label"": ""Distance, length or range"" },
                { ""key"": ""class.percentage"", ""label"": ""Percentage, share or ratio"" },
                { ""key"": ""class.rate"", ""label"": ""Rate per unit (per hour, per seat, per mile)"" },
                { ""key"": ""class.score"", ""label"": ""Score, rating or index"" },
                { ""key"": ""class.numeric"", ""label"": ""A generic numeric value or measure"" },
                { ""key"": ""class.text"", ""label"": ""Free-form text"" }
            ] },
            { ""key"": ""location"", ""label"": ""Location"", ""attributes"": [
                { ""key"": ""class.address"", ""label"": ""Full mailing address"" },
                { ""key"": ""class.street_address"", ""label"": ""Street-level address details"" },
                { ""key"": ""class.city"", ""label"": ""City names"" },
                { ""key"": ""class.state_province"", ""label"": ""State or province names"" },
                { ""key"": ""class.zip_postal_code"", ""label"": ""ZIP or postal codes"" },
                { ""key"": ""class.country"", ""label"": ""Country names"" },
                { ""key"": ""class.location"", ""label"": ""Geographic location (lat/long, GPS)"" },
                { ""key"": ""class.precise_location"", ""label"": ""High-precision geographic coordinates""},
                { ""key"": ""class.coarse_location"", ""label"": ""Low-precision or generalized location""},
                { ""key"": ""class.geo_hash"", ""label"": ""Geohash string""},
                { ""key"": ""class.cell_tower_id"", ""label"": ""Cell tower identifier""},
                { ""key"": ""class.icao_iata_code"", ""label"": ""ICAO or IATA airport/location code""}
            ] },
            { ""key"": ""digital_identity"", ""label"": ""Digital Identity"", ""attributes"": [
                { ""key"": ""class.ip_address"", ""label"": ""IP address (IPv4/IPv6)"" },
                { ""key"": ""class.mac_address"", ""label"": ""Device MAC address"" },
                { ""key"": ""class.device_id"", ""label"": ""Unique device identifiers"" },
                { ""key"": ""class.username"", ""label"": ""System or application usernames"" },
                { ""key"": ""class.password"", ""label"": ""Hashed or encrypted passwords"" },
                { ""key"": ""class.biometric"", ""label"": ""Biometric data (fingerprint, retina, etc.)"" },
                { ""key"": ""class.user_agent"", ""label"": ""Browser or client user agent string""},
                { ""key"": ""class.cookie_id"", ""label"": ""Web cookie identifier""},
                { ""key"": ""class.idfa"", ""label"": ""Identifier for Advertisers (Apple)""},
                { ""key"": ""class.gaid"", ""label"": ""Google Advertising ID""},
                { ""key"": ""class.social_handle"", ""label"": ""Social media handle or username""},
                { ""key"": ""class.messaging_id"", ""label"": ""Instant messaging identifier (e.g., Slack ID)""},
                { ""key"": ""class.device_fingerprint"", ""label"": ""Device fingerprint hash""}
            ] },
            { ""key"": ""health_phi"", ""label"": ""Health PHI"", ""attributes"": [
                { ""key"": ""class.medical_record_number"", ""label"": ""Medical record identifiers"" },
                { ""key"": ""class.health_insurance_number"", ""label"": ""Health insurance numbers"" },
                { ""key"": ""class.diagnosis_code"", ""label"": ""ICD or diagnosis codes"" },
                { ""key"": ""class.prescription_number"", ""label"": ""Prescription identifiers"" },
                { ""key"": ""class.lab_result"", ""label"": ""Lab test results"" },
                { ""key"": ""class.provider_id"", ""label"": ""Healthcare provider identifier (e.g., NPI)""},
                { ""key"": ""class.encounter_id"", ""label"": ""Patient encounter or visit identifier""},
                { ""key"": ""class.health_data_generic"", ""label"": ""Generic health-related information""},
                { ""key"": ""class.health_plan_beneficiary_id"", ""label"": ""Health plan beneficiary identifier""},
                { ""key"": ""class.device_serial_health"", ""label"": ""Medical device serial number""},
                { ""key"": ""class.full_face_photo_health"", ""label"": ""Full-face photographic images for health purposes""},
                { ""key"": ""class.biometric_identifier_health"", ""label"": ""Biometric identifiers used in health contexts""}
            ] },
            { ""key"": ""demographic"", ""label"": ""Demographic"", ""attributes"": [
                { ""key"": ""class.ethnicity"", ""label"": ""Ethnicity or racial origin information"" },
                { ""key"": ""class.religion"", ""label"": ""Religious affiliation"" },
                { ""key"": ""class.marital_status"", ""label"": ""Marital status"" },
                { ""key"": ""class.education_level"", ""label"": ""Education details"" },
                { ""key"": ""class.income_bracket"", ""label"": ""Income or salary ranges"" },
                { ""key"": ""class.customer_segment"", ""label"": ""Customer classification or tier"" },
                { ""key"": ""class.political_opinion"", ""label"": ""Political opinions or affiliations""},
                { ""key"": ""class.union_membership"", ""label"": ""Trade union membership""},
                { ""key"": ""class.sexual_orientation"", ""label"": ""Sexual orientation or sex life details""},
                { ""key"": ""class.criminal_offense_data"", ""label"": ""Data on criminal offenses or convictions""}
            ] },
            { ""key"": ""business"", ""label"": ""Business"", ""attributes"": [
                { ""key"": ""class.transaction_id"", ""label"": ""Transaction identifiers"" },
                { ""key"": ""class.invoice_number"", ""label"": ""Invoice identifiers"" },
                { ""key"": ""class.order_id"", ""label"": ""Order identifiers"" },
                { ""key"": ""class.contract_number"", ""label"": ""Contract identifiers"" },
                { ""key"": ""class.franchise_id"", ""label"": ""Franchise identifiers"" },
                { ""key"": ""class.license_plate"", ""label"": ""Vehicle license plate numbers"" },
                { ""key"": ""class.vendor_id"", ""label"": ""Vendor or supplier identifier""}
            ] },
            { ""key"": ""regulatory"", ""label"": ""Regulatory"", ""attributes"": [
                { ""key"": ""class.gdpr_sensitive"", ""label"": ""GDPR-regulated sensitive data"" },
                { ""key"": ""class.hipaa_phi"", ""label"": ""Protected health information (HIPAA)"" },
                { ""key"": ""class.ccpa"", ""label"": ""California Consumer Privacy Act regulated data"" },
                { ""key"": ""class.pci_dss"", ""label"": ""Payment card data (PCI-DSS)"" },
                { ""key"": ""class.export_controlled"", ""label"": ""EAR/ITAR export-controlled data"" },
                { ""key"": ""class.sox_financial"", ""label"": ""Sarbanes-Oxley relevant financial data""},
                { ""key"": ""class.glba"", ""label"": ""Gramm-Leach-Bliley Act regulated data""},
                { ""key"": ""class.cjis"", ""label"": ""Criminal Justice Information Services data""},
                { ""key"": ""class.ferpa"", ""label"": ""Family Educational Rights and Privacy Act data""},
                { ""key"": ""class.coppa"", ""label"": ""Children's Online Privacy Protection Act data""},
                { ""key"": ""class.psd2"", ""label"": ""Payment Services Directive 2 data""},
                { ""key"": ""class.aml_kyc"", ""label"": ""Anti-Money Laundering / Know Your Customer data""},
                { ""key"": ""class.mifid_ii"", ""label"": ""MiFID II regulated financial data""},
                { ""key"": ""class.nis2"", ""label"": ""NIS2 Directive regulated data""},
                { ""key"": ""class.eprivacy"", ""label"": ""ePrivacy Directive regulated data""},
                { ""key"": ""class.pep_status"", ""label"": ""Politically Exposed Person status""},
                { ""key"": ""class.sanctions_hit"", ""label"": ""Sanctions list screening result""}
            ] },
            { ""key"": ""temporal"", ""label"": ""Temporal"", ""attributes"": [
                { ""key"": ""class.timestamp"", ""label"": ""Timestamp with date and time"" },
                { ""key"": ""class.date"", ""label"": ""Date value"" },
                { ""key"": ""class.timezone"", ""label"": ""Timezone information""}
            ] },
            { ""key"": ""security_credentials"", ""label"": ""Security Credentials"", ""attributes"": [
                { ""key"": ""class.api_key"", ""label"": ""API key""},
                { ""key"": ""class.oauth_token"", ""label"": ""OAuth access token""},
                { ""key"": ""class.private_key"", ""label"": ""Private encryption or signing key""},
                { ""key"": ""class.client_secret"", ""label"": ""Application client secret""},
                { ""key"": ""class.ssh_key"", ""label"": ""Secure Shell (SSH) key""},
                { ""key"": ""class.salt_hash_secret"", ""label"": ""Salt, hash, or other cryptographic secret""},
                { ""key"": ""class.session_token"", ""label"": ""User session token""},
                { ""key"": ""class.refresh_token"", ""label"": ""OAuth refresh token""}
            ] },
            { ""key"": ""system_metadata"", ""label"": ""System Metadata"", ""attributes"": [
                { ""key"": ""class.file_path"", ""label"": ""File system path""},
                { ""key"": ""class.file_name"", ""label"": ""File name""},
                { ""key"": ""class.file_size_bytes"", ""label"": ""File size in bytes""},
                { ""key"": ""class.ingestion_ts"", ""label"": ""Data ingestion timestamp""},
                { ""key"": ""class.pipeline_run_id"", ""label"": ""Data pipeline execution ID""},
                { ""key"": ""class.lineage_reference"", ""label"": ""Data lineage reference""},
                { ""key"": ""class.audit_log_event"", ""label"": ""Audit log event type or message""},
                { ""key"": ""class.audit_log_id"", ""label"": ""Audit log entry identifier""}
            ] },
            { ""key"": ""employment_hr"", ""label"": ""Employment & HR"", ""attributes"": [
                { ""key"": ""class.employee_id"", ""label"": ""Employee identifier""},
                { ""key"": ""class.hire_date"", ""label"": ""Employee hire date""},
                { ""key"": ""class.termination_date"", ""label"": ""Employee termination date""},
                { ""key"": ""class.department_code"", ""label"": ""Department or business unit code""},
                { ""key"": ""class.manager_id"", ""label"": ""Manager's employee identifier""},
                { ""key"": ""class.compensation_amount"", ""label"": ""Salary or compensation amount""},
                { ""key"": ""class.employee_badge_id"", ""label"": ""Employee physical access badge ID""},
                { ""key"": ""class.performance_review_text"", ""label"": ""Performance review content""}
            ] },
            { ""key"": ""gdpr_metadata"", ""label"": ""GDPR Processing Metadata"", ""attributes"": [
                { ""key"": ""class.consent_status"", ""label"": ""Status of data subject consent""},
                { ""key"": ""class.legal_basis"", ""label"": ""Legal basis for data processing""},
                { ""key"": ""class.retention_schedule"", ""label"": ""Data retention schedule or policy""},
                { ""key"": ""class.purpose_of_processing"", ""label"": ""Purpose for which data is processed""},
                { ""key"": ""class.data_subject_age"", ""label"": ""Age of the data subject""},
                { ""key"": ""class.parental_consent"", ""label"": ""Status of parental consent for minors""},
                { ""key"": ""class.third_country_transfer_basis"", ""label"": ""Legal basis for international data transfers""}
            ] }
        ]";

        static ClassificationTaxonomy()
        {
            _categories = JsonSerializer.Deserialize<List<ClassificationCategory>>(
                TaxonomyJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new List<ClassificationCategory>();

            _categoryMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _attributeMap = new Dictionary<string, DataClassification>(StringComparer.OrdinalIgnoreCase);

            foreach (var category in _categories)
            {
                _categoryMap[category.Key] = category.Label;

                if (category.Attributes == null) continue;
                foreach (var attr in category.Attributes)
                {
                    _attributeMap[attr.Key] = new DataClassification
                    {
                        CategoryKey = category.Key,
                        CategoryLabel = category.Label,
                        AttributeKey = attr.Key,
                        AttributeLabel = attr.Label
                    };
                }
            }

            _attributeMap["class.unclassified"] = new DataClassification
            {
                CategoryKey = "unclassified",
                CategoryLabel = "Unclassified",
                AttributeKey = "class.unclassified",
                AttributeLabel = "Data that could not be semantically linked to a known business or regulatory concept."
            };
        }

        /// <summary>
        /// Resolves a pair of keys into a fully labeled <see cref="DataClassification"/>.
        /// Tries the attribute map first (most precise), then falls back to the category map,
        /// and ultimately returns the raw keys as labels if nothing matches.
        /// </summary>
        public static DataClassification Resolve(string categoryKey, string attributeKey)
        {
            if (!string.IsNullOrWhiteSpace(attributeKey) && _attributeMap.TryGetValue(attributeKey, out var full))
            {
                return new DataClassification
                {
                    CategoryKey = full.CategoryKey,
                    CategoryLabel = full.CategoryLabel,
                    AttributeKey = full.AttributeKey,
                    AttributeLabel = full.AttributeLabel
                };
            }

            _categoryMap.TryGetValue(categoryKey ?? "", out var categoryLabel);

            return new DataClassification
            {
                CategoryKey = categoryKey,
                CategoryLabel = categoryLabel ?? categoryKey,
                AttributeKey = attributeKey,
                AttributeLabel = attributeKey
            };
        }

        /// <summary>
        /// Looks up a single attribute key and returns a fully labeled classification, or null.
        /// </summary>
        public static DataClassification ResolveByAttributeKey(string attributeKey)
        {
            if (string.IsNullOrWhiteSpace(attributeKey)) return null;
            return _attributeMap.TryGetValue(attributeKey, out var found)
                ? new DataClassification
                {
                    CategoryKey = found.CategoryKey,
                    CategoryLabel = found.CategoryLabel,
                    AttributeKey = found.AttributeKey,
                    AttributeLabel = found.AttributeLabel
                }
                : null;
        }

        /// <summary>Categories whose every value is sensitive (personal, health, credentials, regulated).</summary>
        private static readonly HashSet<string> SensitiveCategories = new(StringComparer.OrdinalIgnoreCase)
        {
            "pii", "health_phi", "security_credentials", "regulatory", "digital_identity", "demographic", "employment_hr", "gdpr_metadata",
        };

        /// <summary>Financial values that identify a person's card or account (amounts, currencies and rates are not sensitive).</summary>
        private static readonly HashSet<string> SensitiveFinancial = new(StringComparer.OrdinalIgnoreCase)
        {
            "class.credit_card", "class.card_expiry", "class.card_cvv_cvc", "class.card_pin_block", "class.track_data", "class.pan_token",
            "class.bank_account_number", "class.us_bank_number", "class.iban_code", "class.tax_id", "class.loan_number",
            "class.trading_account", "class.sepa_mandate_id", "class.payment_instrument_token",
        };

        /// <summary>
        /// True only for personal, financial-account, health, credential or regulated data. Being classified is not
        /// the same as being sensitive: an operational measure or a system timestamp is not.
        /// </summary>
        public static bool IsSensitive(DataClassification? c) =>
            c != null && (SensitiveCategories.Contains(c.CategoryKey ?? "") || SensitiveFinancial.Contains(c.AttributeKey ?? ""));

        /// <summary>The whole taxonomy (for the picker): categories with their attributes.</summary>
        public static IReadOnlyList<ClassificationCategory> Categories => _categories;

        /// <summary>Data that must never leave the people allowed to see it (credentials, card data, health, national IDs).</summary>
        private static readonly HashSet<string> RestrictedAttributes = new(StringComparer.OrdinalIgnoreCase)
        {
            "class.ssn", "class.passport_number", "class.driver_license", "class.itin", "class.national_identifier", "class.aadhaar_number",
            "class.national_insurance_number", "class.nhs_number", "class.nif_number",
            "class.credit_card", "class.card_expiry", "class.card_cvv_cvc", "class.card_pin_block", "class.track_data",
        };

        /// <summary>Sensitivity levels, least to most.</summary>
        public static readonly string[] SensitivityLevels = { "public", "internal", "confidential", "restricted" };

        public static int SensitivityRank(string? level) => Math.Max(0, Array.IndexOf(SensitivityLevels, (level ?? "").ToLowerInvariant()));

        /// <summary>
        /// The least sensitivity a classification implies: restricted for credentials, card data, health and national IDs;
        /// confidential for other personal, account and regulated data; internal for business data. A person or the AI may
        /// raise it, never lower it below this.
        /// </summary>
        public static string DefaultSensitivity(DataClassification? c)
        {
            if (c == null) return "internal";
            var cat = (c.CategoryKey ?? "").ToLowerInvariant();
            if (RestrictedAttributes.Contains(c.AttributeKey ?? "") || cat is "security_credentials" or "health_phi") return "restricted";
            if (IsSensitive(c)) return "confidential";
            return "internal";
        }

        /// <summary>The regulations a classification falls under (a column can be under several).</summary>
        public static List<string> RegulationsFor(DataClassification? c)
        {
            var list = new List<string>();
            if (c == null) return list;
            var cat = (c.CategoryKey ?? "").ToLowerInvariant();
            var attr = (c.AttributeKey ?? "").ToLowerInvariant();
            if (cat is "pii" or "demographic" or "digital_identity" or "employment_hr" or "gdpr_metadata" || attr == "class.precise_location") list.Add("PII");
            if (attr is "class.credit_card" or "class.card_expiry" or "class.card_cvv_cvc" or "class.card_pin_block" or "class.track_data" or "class.pan_token") list.Add("PCI");
            if (cat == "health_phi" || attr == "class.hipaa_phi") list.Add("PHI");
            if (list.Contains("PII") || attr == "class.gdpr_sensitive") list.Add("GDPR");
            if (attr == "class.ccpa") list.Add("CCPA");
            return list.Distinct().ToList();
        }

        /// <summary>What kind of column a classification describes: identifier, measure, category, datetime, location, text or flag.</summary>
        public static string KindFor(DataClassification? c, string? role = null)
        {
            var cat = (c?.CategoryKey ?? "").ToLowerInvariant();
            var attr = (c?.AttributeKey ?? "").ToLowerInvariant();
            if (attr is "class.status_flag") return "flag";
            if (attr is "class.gender") return "category";
            if (attr is "class.date_of_birth") return "datetime";
            if (cat is "pii" or "security_credentials" || attr is "class.email_address" or "class.phone_number" or "class.username") return "text";
            if (attr is "class.count" or "class.quantity" or "class.duration" or "class.distance" or "class.percentage" or "class.rate"
                or "class.score" or "class.numeric" or "class.monetary_amount" or "class.exchange_rate") return "measure";
            if (attr is "class.category" or "class.lifecycle_state" or "class.currency_code" or "class.gender") return "category";
            if (attr is "class.text") return "text";
            if (cat == "temporal" || attr.Contains("date") || attr.Contains("timestamp")) return "datetime";
            if (cat == "location") return "location";
            if (cat is "identifiers" or "business" || attr.EndsWith("_id") || attr.Contains("number") || attr.Contains("identifier")) return "identifier";
            return (role ?? "").ToLowerInvariant() switch { "measure" => "measure", "time" => "datetime", _ => "category" };
        }

        /// <summary>
        /// Returns the "unclassified" sentinel value.
        /// </summary>
        public static DataClassification Unclassified() =>
            ResolveByAttributeKey("class.unclassified");

        /// <summary>
        /// Formats the full taxonomy as a human-readable string for LLM prompts.
        /// </summary>
        public static string FormatForPrompt()
        {
            var builder = new StringBuilder();
            foreach (var category in _categories)
            {
                builder.AppendLine($"*   **{category.Label} (`{category.Key}`)**");
                if (category.Attributes == null) continue;
                foreach (var attribute in category.Attributes)
                {
                    builder.AppendLine($"    - `{attribute.Key}`: {attribute.Label}");
                }
            }
            return builder.ToString();
        }

        #region DTOs
        public class ClassificationCategory
        {
            public string Key { get; set; }
            public string Label { get; set; }
            public List<ClassificationAttribute> Attributes { get; set; }
        }

        public class ClassificationAttribute
        {
            public string Key { get; set; }
            public string Label { get; set; }
        }
        #endregion
    }
}
