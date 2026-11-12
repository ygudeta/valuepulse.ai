using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.Masking
{
    /// <summary>
    /// Defines a data masking or row-level security rule. It specifies the
    /// condition under which data should be filtered or masked.
    /// </summary>
    public class MaskingRuleVertex : ArangoVertex
    {
        /// <summary>
        /// A user-friendly name for the rule (e.g., "Filter Sales by User Region").
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// A detailed explanation of the rule's purpose.
        /// </summary>
        public string Description { get; set; }

        /// <summary>
        /// The type of rule, primarily for row-level filtering.
        /// Examples: "ROW_FILTER", "COLUMN_MASK_SHOW_LAST_4"
        /// </summary>
        public string RuleType { get; set; }

        /// <summary>
        /// The SQL condition to be injected. This is the core logic.
        /// Can use placeholders that will be replaced by user attributes.
        /// Example: "region = '{user.region}'" or "company_id = {user.company_id}"
        /// </summary>
        public string ConditionExpression { get; set; }

        /// <summary>
        /// Indicates if the rule is currently being enforced.
        /// </summary>
        public bool IsActive { get; set; }
    }
}
