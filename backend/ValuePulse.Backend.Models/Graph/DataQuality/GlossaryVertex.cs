using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{
    /// <summary>
    /// Stores a rich, human-readable Markdown document summarizing a data asset (typically a table).
    /// This content is generated and updated automatically after profiling jobs.
    /// </summary>
    public class GlossaryVertex : ArangoVertex
    {
        /// <summary>
        /// The _key or _id of the TableVertex this glossary describes.
        /// </summary>
        public string TargetTableId { get; set; }

        /// <summary>
        // The full name of the table, used for easy searching.
        /// </summary>
        public string TableFullName { get; set; }

        /// <summary>
        /// The complete, generated Markdown content for the data asset.
        /// </summary>
        public string MarkdownContent { get; set; }

        /// <summary>
        /// The timestamp of the last successful generation.
        /// </summary>
        public DateTime LastGeneratedAt { get; set; }

        /// <summary>
        /// A version hash to track changes in the content.
        /// </summary>
        public string ContentHash { get; set; }
    }
}
