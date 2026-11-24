namespace ValuePulse.Backend.Models.API.Threads
{
    public class ThreadLightDto
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Note { get; set; }
        public DateTime Created { get; set; }
        public DateTime? Updated { get; set; }
        public bool Shared { get; set; }
        public bool Pinned { get; set; }
        public long OwnerId { get; set; } 

        public int ConversationCount { get; set; }
        public int PromptCount { get; set; }
        public int AnswerCount { get; set; }
        /// <summary>PulseIQ made a document, deck or workbook in this thread (Work mode).</summary>
        public bool IsWork { get; set; }
        /// <summary>document | deck | workbook (the latest file)</summary>
        public string? WorkKind { get; set; }
        /// <summary>The data product the file was built from, if any (the sidebar's Work folder).</summary>
        public string? WorkProductId { get; set; }
        public string? WorkProduct { get; set; }
    }

}
