using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ValuePulse.Backend.API.Services.Auth;


namespace ValuePulse.Backend.API.Controllers
{

    [Route("[controller]")]
    [ApiController]
    public class CompaniesController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserContext _currentUser;

        /// <summary>
        /// Constructor for the CompanyController, injecting the database context.
        /// </summary>
        /// <param name="context">The application database context.</param>
        public CompaniesController(AppDbContext context, ICurrentUserContext currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        /// <summary>
        /// Gets a list of companies in a light format, with support for filtering, sorting, and paging.
        /// Returns the response wrapped in ApiResponse with metadata including total count, paging, and filtering details.
        /// </summary>
        /// <param name="query">The query parameters for filtering, sorting, and paging (search, limit, skip, sort, order, model).</param>
        /// <param name="filter">The filter parameters (status, owner).</param>
        /// <returns>An ApiResponse containing a list of CompanyLight objects and metadata.</returns>
        [HttpGet]
        public async Task<ActionResult<ApiResponse<IEnumerable<CompanyLight>>>> List([FromQuery] Query? query, [FromQuery] Filter? filter)
        {
            // Start with the base query — scoped to the authenticated user's organization
            IQueryable<CompanyDB> companies = _context.Companies.Where(c => c.Id == _currentUser.CompanyId);

            // Apply filtering based on search term from the Query object
            if (!string.IsNullOrEmpty(query?.Search))
            {
                // Case-insensitive search on relevant string properties
                companies = companies.Where(c => c.Name.Contains(query.Search, StringComparison.OrdinalIgnoreCase) ||
                                           (c.Address != null && c.Address.Contains(query.Search, StringComparison.OrdinalIgnoreCase)) ||
                                           (c.Note != null && c.Note.Contains(query.Search, StringComparison.OrdinalIgnoreCase)) ||
                                           (c.Email != null && c.Email.Contains(query.Search, StringComparison.OrdinalIgnoreCase)) ||
                                           (c.Phone != null && c.Phone.Contains(query.Search, StringComparison.OrdinalIgnoreCase)) ||
                                           (c.Handle != null && c.Handle.Contains(query.Search, StringComparison.OrdinalIgnoreCase)));
            }

            // Apply filtering based on status from the Filter object
            if (!string.IsNullOrEmpty(filter?.Status))
            {
                // Case-insensitive status filter
                companies = companies.Where(c => c.Status != null && c.Status.Equals(filter.Status, StringComparison.OrdinalIgnoreCase));
            }

            // Apply filtering based on owner (CompanyId) from the Filter object
            // Based on your provided CompanyDB, 'owner' in Filter maps to CompanyId,
            // which seems to represent a parent company or similar relationship.
            if (!string.IsNullOrEmpty(filter?.Owner))
            {
                // Split the owner string by comma to support multiple owner IDs
                var ownerIds = filter.Owner.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                          .Select(idStr => long.TryParse(idStr.Trim(), out long id) ? id : (long?)null)
                                          .Where(id => id.HasValue)
                                          .Select(id => id.Value)
                                          .ToList();

                //if (ownerIds.Any())
                //{
                //    companies = companies.Where(c => ownerIds.Contains(c.Id));
                //}
            }

            // Get the total count *before* applying paging
            var totalCount = await companies.CountAsync();

            // Apply sorting from the Query object
            if (!string.IsNullOrEmpty(query?.Sort))
            {
                // Determine the sorting property dynamically
                // Note: Ensure the property name in query.Sort exists on the CompanyDB class
                var parameter = Expression.Parameter(typeof(CompanyDB), "c");
                var property = Expression.Property(parameter, query.Sort);
                var lambda = Expression.Lambda(property, parameter);

                // Apply sorting based on order (ASC or DESC)
                if (query.Order?.ToUpper() == "DESC")
                {
                    companies = Queryable.OrderByDescending(companies, (dynamic)lambda);
                }
                else // Default to ASC if order is not specified or is not DESC
                {
                    companies = Queryable.OrderBy(companies, (dynamic)lambda);
                }
            }
            else
            {
                // Default sorting if none is specified (e.g., by Id or CreatedDate)
                companies = companies.OrderBy(c => c.Id);
            }


            // Apply paging from the Query object
            var skip = query?.Skip ?? 0; // Default skip to 0 if query is null or Skip is null
            if (skip > 0)
            {
                companies = companies.Skip(skip);
            }

            var limit = query?.Limit;
            if (limit.HasValue)
            {
                companies = companies.Take(limit.Value);
            }

            // Execute the query and retrieve the filtered, sorted, and paged results
            var companyList = await companies.ToListAsync();

            // Map CompanyDB entities to CompanyLight DTOs
            var companyLights = companyList.Select(c => new CompanyLight
            {
                Id = c.Id.ToString(), // Assuming Id in CompanyLight is string, converting from long
                Name = c.Name
            }).ToList();

            // Create the API response object
            var apiResponse = new ApiResponse<IEnumerable<CompanyLight>>
            {
                Meta = new Metadata
                {
                    Total = totalCount,
                    Limit = limit ?? 0, // Use 0 if limit was not provided or query was null
                    Skip = skip,
                    Search = query?.Search,
                    Model = query?.Model,
                    Sort = query?.Sort,
                    Order = query?.Order,
                    //Message = "Companies retrieved successfully"
                },
                Data = companyLights
            };

            return Ok(apiResponse);
        }
        /// <summary>
        /// Gets the details of a specific company by its ID.
        /// Returns the response wrapped in ApiResponse.
        /// </summary>
        /// <param name="id">The ID of the company.</param>
        /// <returns>An ApiResponse containing a CompanyProfile object if found, otherwise NotFound.</returns>
        [HttpGet("{id}")]
        public async Task<ActionResult<ApiResponse<CompanyProfile>>> Get(long id)
        {
            // Find the company by ID. You might need to include related entities
            // like Departments if you want to populate them in CompanyProfile.
            var companyDb = await _context.Companies
                                          .FirstOrDefaultAsync(c => c.Id == id && c.Id == _currentUser.CompanyId);

            if (companyDb == null)
            {
                // Return a NotFound response wrapped in ApiResponse
                var notFoundResponse = new ApiResponse<CompanyProfile>
                {
                    Meta = new Metadata
                    {
                        Total = 0, // No item found
                        //Message = $"Company with ID {id} not found."
                        // Other metadata properties like Limit, Skip, Search, etc. are not applicable here
                    },
                    Data = null // Data is null for not found
                };
                return NotFound(notFoundResponse); // Return 404 with the ApiResponse body
            }

            var counts = new Counts();
            counts.Connections = await _context.Connections.CountAsync(c => c.CompanyId == id);
            counts.Users = await _context.Users.CountAsync(c => c.CompanyId == id);
            counts.Roles = await _context.Roles.CountAsync(c => c.CompanyId == id);
            counts.Threads = 0;
            counts.Tasks = 0;
            // Map CompanyDB entity to CompanyProfile DTO
            // Note: This mapping is simplified. You'll need to fill in the details
            // for properties like Payment and Departments based on your application's logic
            // and related entities.
            var companyProfile = new CompanyProfile
            {
                Id = companyDb.Id,
                Name = companyDb.Name,
                Status = companyDb.Status,
                Address = companyDb.Address,
                Note = companyDb.Note,
                Email = companyDb.Email,
                Phone = companyDb.Phone,
                Handle = companyDb.Handle,
                Industry = companyDb.Industry,
                Counts = counts,
                // Placeholder mappings for nested objects - replace with actual logic
                Payment = companyDb.Payment,
                Departments = companyDb.Departments
            };

            // Create the API response object for success
            var apiResponse = new ApiResponse<CompanyProfile>
            {
                Meta = new Metadata
                {
                    Total = 1, // One item found
                    // Message = "Company retrieved successfully."
                    // Other metadata properties like Limit, Skip, Search, etc. are not applicable here
                },
                Data = companyProfile
            };

            return Ok(apiResponse);
        }

        /// <summary>
        /// Creates a new company.
        /// Returns the created company wrapped in ApiResponse.
        /// </summary>
        /// <param name="companyPost">The CompanyPost object containing the new company data.</param>
        /// <returns>An ApiResponse containing the created CompanyDB object with its generated ID.</returns>
        [Microsoft.AspNetCore.Authorization.Authorize(Policy = "BackofficeAdmin")] // creating/removing a tenant is the operator's job (back office)
        [HttpPost]
        public async Task<ActionResult<ApiResponse<CompanyDB>>> Create([FromBody] CompanyPost companyPost)
        {
            foreach (var dept in companyPost.Departments)
            {
                dept.Id = Guid.NewGuid().ToString();
            }
            // Map CompanyPost DTO to CompanyDB entity
            var companyDb = new CompanyDB
            {

                Name = companyPost.Name,
                Status = companyPost.Status,
                Address = companyPost.Address,
                Note = companyPost.Note,
                Email = companyPost.Email,
                Phone = companyPost.Phone,
                Handle = companyPost.Handle,
                Industry = companyPost.Industry,
                Departments = companyPost.Departments,
                Payment = companyPost.Payment,
                CreatedDate = DateTime.Now, // Set creation date

            };

            // Add the new company to the database context
            _context.Companies.Add(companyDb); // Assuming your DbContext has a DbSet<CompanyDB> named Companies
                                               // Save changes to the database
            await _context.SaveChangesAsync();

            // Create the API response object for the created company
            var apiResponse = new ApiResponse<CompanyDB>
            {
                Meta = new Metadata
                {
                    Total = 1, // One item created
                    // Message = "Company created successfully."
                    // Other metadata properties like Limit, Skip, Search, etc. are not applicable here
                },
                Data = companyDb // Returning the DB model for now, could map to a DTO if preferred
            };

            return CreatedAtAction(nameof(Get), new { id = companyDb.Id }, apiResponse);
        }

        /// <summary>
        /// Updates an existing company.
        /// Returns NoContent if successful, NotFound if the company is not found.
        /// </summary>
        /// <param name="id">The ID of the company to update.</param>
        /// <param name="companyPost">The CompanyPost object containing the updated company data.</param>
        /// <returns>NoContent if successful, NotFound if the company is not found.</returns>
        [HttpPut("{id}")]
        public async Task<IActionResult> Edit(long id, [FromBody] CompanyPost companyPost)
        {

            var companyDb = await _context.Companies.FindAsync(id);

            if (companyDb == null || companyDb.Id != _currentUser.CompanyId)
            {
                return NotFound();
            }
            // company settings are for those who manage them (this endpoint only checked the company before)
            if (!ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "company", "companyUpdate"))
                return StatusCode(403, new { message = "You can't change company settings." });

            foreach (var dept in companyPost.Departments)
            {
                if (string.IsNullOrEmpty(dept.Id))
                    dept.Id = Guid.NewGuid().ToString();
            }

            companyDb.Name = companyPost.Name;
            companyDb.Status = companyPost.Status;
            companyDb.Address = companyPost.Address;
            companyDb.Note = companyPost.Note;
            companyDb.Email = companyPost.Email;
            companyDb.Phone = companyPost.Phone;
            companyDb.Handle = companyPost.Handle;
            companyDb.Industry = companyPost.Industry;
            if (companyPost.Payment != null)
                companyDb.Payment = companyPost.Payment;
            // domains are managed in Access › Domains (rename, delete only when unused); saving the company only adds new ones
            // (the industry picker's suggestions), so it never drops or renames a domain someone else changed
            var kept = companyDb.Departments?.ToList() ?? new();
            foreach (var dept in companyPost.Departments ?? new())
                if (!kept.Any(k => k.Id == dept.Id) && !string.IsNullOrWhiteSpace(dept.Name)) kept.Add(dept);
            companyDb.Departments = kept;


            _context.Entry(companyDb).State = EntityState.Modified;

            try
            {
                // Save changes to the database
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                // Check if the company still exists
                if (!CompanyDBExists(id)) // Assuming a helper method exists
                {
                    return NotFound(); // Return 404 if the company was deleted concurrently
                }
                else
                {
                    throw; // Re-throw the exception if it's a different concurrency issue
                }
            }

            return NoContent(); // Return 204 on successful update
        }

        /// <summary>
        /// Deletes a company by its ID.
        /// Returns NoContent if successful, NotFound if the company is not found.
        /// </summary>
        /// <param name="id">The ID of the company to delete.</param>
        /// <returns>NoContent if successful, NotFound if the company is not found.</returns>
        [Microsoft.AspNetCore.Authorization.Authorize(Policy = "BackofficeAdmin")] // creating/removing a tenant is the operator's job (back office)
        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(long id)
        {
            // Find the company to delete
            var companyDb = await _context.Companies.FindAsync(id);

            if (companyDb == null || companyDb.Id != _currentUser.CompanyId)
            {
                return NotFound(); // Return 404 if company is not found
            }

            // Remove the company from the database context
            _context.Companies.Remove(companyDb);
            // Save changes to the database
            await _context.SaveChangesAsync();

            return NoContent(); // Return 204 on successful deletion
        }

        /// <summary>
        /// Helper method to check if a CompanyDB with the given ID exists.
        /// </summary>
        /// <param name="id">The ID to check.</param>
        /// <returns>True if a company with the ID exists, false otherwise.</returns>
        private bool CompanyDBExists(long id)
        {
            return _context.Companies.Any(e => e.Id == id); // Assuming your DbContext has a DbSet<CompanyDB> named Companies
        }
    }



}
