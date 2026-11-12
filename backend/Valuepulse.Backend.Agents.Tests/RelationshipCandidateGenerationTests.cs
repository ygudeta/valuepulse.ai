using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Models.Graph;

namespace Valuepulse.Backend.Agents.Tests
{
    public class RelationshipCandidateGenerationTests
    {
        private readonly DataRelationshipDiscoveryTool _tool = new(null!, null!, null!);

        [Theory]
        [InlineData("customer_id", true)]
        [InlineData("order_key", true)]
        [InlineData("account_pk", true)]
        [InlineData("line_fk", true)]
        [InlineData("session_uuid", true)]
        [InlineData("status_code", true)]
        [InlineData("cust_ref", true)]
        [InlineData("phone_number", true)]
        [InlineData("invoice_no", true)]
        [InlineData("policy_num", true)]
        [InlineData("client_identifier", true)]
        [InlineData("name", false)]
        [InlineData("created_at", false)]
        [InlineData("amount", false)]
        public void IsIdentifierColumn_recognizes_business_identifiers(string name, bool expected)
        {
            var col = new ColumnVertex { Name = name };
            _tool.IsIdentifierColumn(col).Should().Be(expected);
        }

        [Fact]
        public void IsIdentifierColumn_recognizes_classification_and_business_role()
        {
            var byClassification = new ColumnVertex
            {
                Name = "cust",
                Classification = new DataClassification { CategoryKey = "identifiers" }
            };
            _tool.IsIdentifierColumn(byClassification).Should().BeTrue();

            var bySemanticRole = new ColumnVertex
            {
                Name = "cust",
                SemanticProfile = new SemanticProfile { PrimaryRole = "Identifier" }
            };
            _tool.IsIdentifierColumn(bySemanticRole).Should().BeTrue();

            var byBusinessRole = new ColumnVertex
            {
                Name = "cust",
                BusinessRole = "Identifier"
            };
            _tool.IsIdentifierColumn(byBusinessRole).Should().BeTrue();
        }

        [Theory]
        [InlineData("customer_id", "customer_id", true)]
        [InlineData("customer_id", "customer_key", true)]
        [InlineData("customer_id", "cust_id", false)]
        [InlineData("customer_id", "order_id", false)]
        [InlineData("customer_uuid", "customer_code", true)]
        [InlineData("account_number", "account_no", true)]
        [InlineData("policy_ref", "policy_identifier", true)]
        public void IsNameHeuristicMatch_detects_equivalent_identifier_names(string a, string b, bool expected)
        {
            _tool.IsNameHeuristicMatch(a, b).Should().Be(expected);
        }

        [Fact]
        public void HasSemanticOverlap_detects_equivalent_meanings()
        {
            var a = new ColumnVertex
            {
                Name = "cust_id",
                Classification = new DataClassification { AttributeKey = "class.customer_id" }
            };
            var b = new ColumnVertex
            {
                Name = "client_id",
                Classification = new DataClassification { AttributeKey = "class.customer_id" }
            };
            _tool.HasSemanticOverlap(a, b).Should().BeTrue();

            var c = new ColumnVertex
            {
                Name = "cust_id",
                BusinessMeaning = "Customer Identifier"
            };
            var d = new ColumnVertex
            {
                Name = "client_id",
                BusinessMeaning = "Customer Identifier"
            };
            _tool.HasSemanticOverlap(c, d).Should().BeTrue();

            var e = new ColumnVertex
            {
                Name = "cust_id",
                SemanticProfile = new SemanticProfile
                {
                    DisplayName = "Customer",
                    Synonyms = new List<string> { "client", "buyer" }
                }
            };
            var f = new ColumnVertex
            {
                Name = "client_id",
                SemanticProfile = new SemanticProfile
                {
                    DisplayName = "Customer",
                    Synonyms = new List<string> { "account" }
                }
            };
            _tool.HasSemanticOverlap(e, f).Should().BeTrue();
        }

        [Fact]
        public void HasSemanticOverlap_ignores_unrelated_columns()
        {
            var a = new ColumnVertex { Name = "order_id" };
            var b = new ColumnVertex { Name = "product_id" };
            _tool.HasSemanticOverlap(a, b).Should().BeFalse();
        }

        [Theory]
        [InlineData("int", "bigint", true)]
        [InlineData("varchar(50)", "text", true)]
        [InlineData("uuid", "uuid", true)]
        [InlineData("int", "varchar", false)]
        [InlineData("decimal", "int", false)]
        public void AreDataTypesCompatible_matches_compatible_types(string a, string b, bool expected)
        {
            _tool.AreDataTypesCompatible(a, b).Should().Be(expected);
        }

        [Fact]
        public void AreClassificationsCompatible_allows_identifier_matches_and_blocks_unrelated_categories()
        {
            var date = new ColumnVertex
            {
                Name = "created_at",
                Classification = new DataClassification { CategoryKey = "dates" }
            };
            var measure = new ColumnVertex
            {
                Name = "revenue",
                Classification = new DataClassification { CategoryKey = "measures" }
            };
            _tool.AreClassificationsCompatible(date, measure).Should().BeFalse();

            var id1 = new ColumnVertex
            {
                Name = "user_id",
                Classification = new DataClassification { CategoryKey = "identifiers" }
            };
            var id2 = new ColumnVertex
            {
                Name = "customer_id",
                Classification = new DataClassification { CategoryKey = "identifiers" }
            };
            _tool.AreClassificationsCompatible(id1, id2).Should().BeTrue();
        }
    }
}
