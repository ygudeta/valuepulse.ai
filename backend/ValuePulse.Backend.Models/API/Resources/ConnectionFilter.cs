namespace ValuePulse.Backend.Models.API.Resources
{
    public class ConnectionFilter
    {
        public List<string>? Status { get; set; }
        public List<string>? Platform { get; set; }
        public List<string>? Auth { get; set; }
        public List<string>? Type { get; set; }
    }
}
