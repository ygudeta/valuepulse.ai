using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using System.IO;
using System.Net.Mime;

namespace ValuePulse.Backend.API.Controllers
{
    [ApiController]
    [AllowAnonymous]
    [Route("[controller]")]
    public class PagesController : ControllerBase
    {
        private readonly IWebHostEnvironment _webHostEnvironment;

        public PagesController(IWebHostEnvironment webHostEnvironment)
        {
            _webHostEnvironment = webHostEnvironment;
        }

        [HttpGet("chat")]
        [Produces(MediaTypeNames.Text.Html)]
        public IActionResult GetSampleHtmlPageFromFile() // Changed return type to IActionResult
        {
            string filePath = Path.Combine(_webHostEnvironment.ContentRootPath, "Page", "chatui.html");

            if (System.IO.File.Exists(filePath))
            {
                string htmlContent;
                try
                {
                    htmlContent = System.IO.File.ReadAllText(filePath);
                }
                catch (IOException ex)
                {
                    Console.WriteLine($"Error reading HTML file: {ex.Message}");
                    return Content("<html><body><h1>Error loading page.</h1></body></html>", MediaTypeNames.Text.Html);
                }

                //return Content(htmlContent, MediaTypeNames.Text.Html);
                return new ContentResult
                {
                    Content = htmlContent,
                    ContentType = "text/html",
                    StatusCode = 200
                };

            }
            else
            {
                return NotFound($"The HTML file was not found at: {filePath}"); // No change needed here
            }
        }
    }
 
 

}
