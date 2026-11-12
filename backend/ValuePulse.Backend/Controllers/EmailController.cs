using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

[ApiController]
[EnableCors("Email")]
[AllowAnonymous]
[Route("api/[controller]")]
public class EmailController : ControllerBase
{
    private readonly AppDbContext _db;

    public EmailController(AppDbContext db)
    {
        _db = db;
    }

    [HttpPost]
    public async Task<IActionResult> Post([FromBody] EmailSubmission model)
    {
        if (string.IsNullOrWhiteSpace(model.Email))
            return BadRequest("Email is required.");

        _db.EmailSubmissions.Add(model);
        await _db.SaveChangesAsync();
        return Ok(new { id = model.Id });
    }
}
