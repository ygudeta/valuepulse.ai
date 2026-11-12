namespace ValuePulse.Backend.Connectors.Search
{
    public class SuccessApiResponse
    {
        public string Status => "Success";
        public string Intent { get; set; }
        public string ExecutedDslQuery { get; set; }
        public SearchDataResult Data { get; set; }
    }
}
