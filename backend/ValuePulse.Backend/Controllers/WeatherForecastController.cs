using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using System.Windows.Input;
using ValuePulse.Backend.Connectors;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.Controllers;

[ApiController]
[AllowAnonymous]
[Route("[controller]")]
public class WeatherForecastController : ControllerBase
{
    private static readonly string[] Summaries = new[]
    {
        "Freezing", "Bracing", "Chilly", "Cool", "Mild", "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
    };

    private readonly ILogger<WeatherForecastController> _logger;

    public WeatherForecastController(ILogger<WeatherForecastController> logger)
    {
        _logger = logger;
    }

    [HttpGet(Name = "GetWeatherForecast")]
    public async Task<IEnumerable<WeatherForecast>> Get()
    {

        return Enumerable.Range(1, 5).Select(index => new WeatherForecast
        {
            Date = DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
            TemperatureC = Random.Shared.Next(-20, 55),
            Summary = Summaries[Random.Shared.Next(Summaries.Length)]
        })
        .ToArray();
    }

    //[HttpGet(Name = "GetMetaData")]
    //public async Task<IEnumerable<DatabaseHierarchy>> GetMetaData()
    //{
    //    var graphHelper = new ArangoGraphService("http://localhost:8529", "ValuePulse", "valuepulse", "valuepulse!Root");

    //    var traversalService = new MetadataTraversalService(graphHelper._client);
    //    var res = await traversalService.GetFullMetadataHierarchy("ValuePulseSample2");

    //    string jsonString = JsonSerializer.Serialize(res);
    //    return res;
    //}
}
