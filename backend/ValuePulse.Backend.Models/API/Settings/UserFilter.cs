namespace ValuePulse.Backend.Models.API.Settings
{
    public class UserFilter
    {
        public List<string>? Ids { get; set; }
        public List<string>? Status { get; set; }
        public List<string>? Role { get; set; }
        public List<string>? Department { get; set; }
        public List<string>? Domain { get; set; }
    }
}
