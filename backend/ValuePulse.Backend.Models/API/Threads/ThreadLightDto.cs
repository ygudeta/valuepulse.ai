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
    }

}
