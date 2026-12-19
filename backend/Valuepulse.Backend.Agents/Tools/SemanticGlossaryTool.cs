using System;
using System.Linq;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;

namespace Valuepulse.Backend.Agents.Tools
{
    public class SemanticGlossaryTool : ITool
    {
        public string Name => "semantic_glossary_tool";
        public string Description => "Provides business definitions, comments, and context for a given database table, column, or business term.";
        public string GetParametersSchema() => @"{ ""term"": ""The table, column, or business term to define."" }";

        public Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var term = parameters["term"]?.ToString()?.ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(term))
            {
                throw new ArgumentException("The 'term' parameter is missing.");
            }

            foreach (var table in context.ScopedMetadata)
            {
                // Check table name
                if (table.TableVertex.Name.ToLowerInvariant() == term || table.TableVertex.FullName.ToLowerInvariant() == term)
                {
                    return Task.FromResult<object>(new GlossaryEntry
                    {
                        Term = table.TableVertex.FullName,
                        Type = "Table",
                        Definition = table.TableVertex.Comment ?? table.TableVertex.Summary ?? "No detailed definition available.",
                        TechnicalDetails = $"Schema: {table.TableVertex.SchemaName}, Row Count: {table.TableVertex.RowCount}"
                            + (string.IsNullOrEmpty(table.TableVertex.SourceNote) ? "" : $". {table.TableVertex.SourceNote}")
                    });
                }

                // Check columns within the table
                foreach (var col in table.ColumnVertices)
                {
                    if (col.Name.ToLowerInvariant() == term || col.BusinessRole?.ToLowerInvariant() == term)
                    {
                        var definition = col.BusinessMeaning;
                        if (string.IsNullOrWhiteSpace(definition)) definition = col.Comment;
                        if (string.IsNullOrWhiteSpace(definition)) definition = col.Description;
                        if (string.IsNullOrWhiteSpace(definition)) definition = "No business definition provided.";

                        return Task.FromResult<object>(new GlossaryEntry
                        {
                            Term = col.Name,
                            Type = "Column",
                            ParentTable = table.TableVertex.FullName,
                            Definition = definition,
                            TechnicalDetails = $"Data Type: {col.DataType}, Is Nullable: {col.IsNullable}"
                        });
                    }
                }
            }

            return Task.FromResult<object>(new GlossaryEntry { Term = term, Definition = $"Sorry, I could not find a definition for '{term}' in the current context." });
        }
    }

    public class GlossaryEntry
    {
        public string Term { get; set; }
        public string Type { get; set; } // Table, Column, etc.
        public string ParentTable { get; set; }
        public string Definition { get; set; }
        public string TechnicalDetails { get; set; }
    }
}