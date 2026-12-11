using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.Shared;

public interface IResourceMappingService
{
    UserLight MapUserToLight(UserDB user);
    Task<ProductBaseLight> MapProductToLightAsync(ProductDB product);
    Task<object> HydrateSourceEntityAsync(string from, string entityId);
    Task<ExplorerQueryModel> MapExplorerToQueryModelAsync(ExplorerDb d);
}

public class ResourceMappingService : IResourceMappingService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RepositoryService _repositoryService;
    private readonly AzureBlobStorage _azureBlob;

    public ResourceMappingService(
        IServiceScopeFactory scopeFactory,
        RepositoryService repositoryService,
        AzureBlobStorage azureBlob)
    {
        _scopeFactory = scopeFactory;
        _repositoryService = repositoryService;
        _azureBlob = azureBlob;
    }

    public UserLight MapUserToLight(UserDB user)
    {
        
        if (user == null) return null;
        return new UserLight
        {
            Id = user.Id.ToString(),
            Name = user.Name,
            Email = user.Email,
            Status = user.Status,
            Image = !string.IsNullOrEmpty(user.Image)
                ? _azureBlob.GetBlobUrl(user.Image, ContainerNames.maincontainer)
                : null,
            Role = user.Role != null
                ? new RoleLight { Id = user.Role.Id.ToString(), Name = user.Role.Name }
                : null,
            Department = user.Company?.Departments?.FirstOrDefault(dep => dep.Id == user.DepartmentId)
        };
    }

    public async Task<ProductBaseLight> MapProductToLightAsync(ProductDB product)
    {
        if (product == null) return null;

        var department = product.Company?.Departments?.FirstOrDefault(d => d.Id.ToString() == product.Department);
        var certification = product.Certification ?? new Certification { Status = "pending" };

        if (product.Kit == "asset")
        {
            RepositoryBase repository = null;
            if (!string.IsNullOrEmpty(product.RepositoryId))
            {
                repository = await _repositoryService.GetRepositoryDetailsAsync("Table/" + product.RepositoryId);
                if (repository != null) repository.Definitions = null;
            }

            var assetLight = new ProductAssetLight
            {
                Id = product.Id.ToString(),
                Name = product.Name,
                Note = product.Note,
                Status = product.Status,
                Kit = product.Kit,
                Certification = certification,
                Department = department,
                Connection = product.Connection != null ? new ConnectionLight
                {
                    Id = product.Connection.Id,
                    Name = product.Connection.Name,
                    Platform = GetPlatformProfile(product.Connection.PlatformName)
                } : null,
                Repository = repository
            };
            ProductLightMappingHelper.ApplyTableVisuals(assetLight, repository);
            return assetLight;
        }

        // --- CORRECTED 360 MAPPING LOGIC ---
        var assetProducts = new List<ProductAssetLight>();
        if (product.Assets?.Any() == true)
        {
            // Create a temporary scope to resolve a fresh DbContext.
            // This is the correct pattern to avoid DbContext lifetime issues in a service.
            using (var scope = _scopeFactory.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                // Fetch the full asset objects using the IDs
                var assetDbList = await dbContext.Products
                    .Where(p => product.Assets.Contains(p.Id))
                    .Include(p => p.Connection) // Include dependencies needed for mapping
                    .Include(p => p.Company) 
                    .ToListAsync();

                // Now recursively map the fully loaded asset objects
                foreach (var assetDb in assetDbList)
                {
                    assetProducts.Add((ProductAssetLight)await MapProductToLightAsync(assetDb));
                }
            }
        }

        return new ProductThreeSixtyLight
        {
            Id = product.Id.ToString(),
            Name = product.Name,
            Note = product.Note,
            Status = product.Status,
            Kit = product.Kit,
            Certification = certification,
            Department = department,
            Assets = assetProducts
        };
    }

    public async Task<object> HydrateSourceEntityAsync(string from, string entityId)
    {
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(entityId)) return entityId;

        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (from.Equals("product", StringComparison.OrdinalIgnoreCase))
        {
            if (long.TryParse(entityId, out long pid))
            {
                var productDb = await dbContext.Products.AsNoTracking()
                    .Include(p => p.Connection)
                    .Include(p => p.Company)
                    .FirstOrDefaultAsync(p => p.Id == pid);

                if (productDb != null)
                    return await MapProductToLightAsync(productDb);
            }
        }
        else if (from.Equals("query", StringComparison.OrdinalIgnoreCase) ||
                 from.Equals("explorer", StringComparison.OrdinalIgnoreCase))
        {
            if (long.TryParse(entityId, out long qid))
            {
                var explorerDb = await dbContext.Explorers.AsNoTracking().FirstOrDefaultAsync(e => e.Id == qid);
                if (explorerDb != null)
                    return await MapExplorerToQueryModelAsync(explorerDb);
            }
        }

        return entityId; // Fallback to raw ID if mapping fails
    }

    public async Task<ExplorerQueryModel> MapExplorerToQueryModelAsync(ExplorerDb d)
    {
        object entity = null;

        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (d.SourceFrom == "product")
        {
            var productWithCompany = await dbContext.Products.AsNoTracking()
                .Include(p => p.Company) 
                .Include(p => p.Connection)
                .FirstOrDefaultAsync(p => p.Id.ToString() == d.SourceEntity);

            if (productWithCompany != null)
            {
                var department = productWithCompany.Company?.Departments?
                    .FirstOrDefault(dep => dep.Id.ToString() == productWithCompany.Department);

                var platform = GetPlatformProfile(productWithCompany.Connection?.PlatformName);
                var repository = await _repositoryService.GetRepositoryDetailsAsync("Table/" + productWithCompany.RepositoryId);

                if (repository != null)
                {
                    repository.Definitions = null;
                    repository.Platform = platform;
                }

                string? icon = null;
                string? color = null;
                if (string.Equals(productWithCompany.Kit, "asset", StringComparison.OrdinalIgnoreCase)
                    && repository is RepositoryTable rt)
                {
                    icon = rt.Icon;
                    color = rt.Color;
                }

                entity = new
                {
                    id = productWithCompany.Id.ToString(),
                    status = productWithCompany.Status,
                    name = productWithCompany.Name,
                    kit = productWithCompany.Kit,
                    note = productWithCompany.Note,
                    department,
                    repository,
                    icon,
                    color,
                    connection = productWithCompany.Connection != null
                        ? new { id = productWithCompany.Connection.Id.ToString(), name = productWithCompany.Connection.Name, platform }
                        : null,
                    certification = productWithCompany.Certification ?? new Certification { Status = "pending" }
                };
            }
        }
        else if (d.SourceFrom == "repository")
        {
            var repository = await _repositoryService.GetRepositoryDetailsAsync("Table/" + d.SourceEntity);
            if (repository != null)
            {
                repository.Definitions = null;
                repository.Platform = GetPlatformProfile(repository.Platform?.Key ?? "");
                entity = repository;
            }
        }

        return new ExplorerQueryModel
        {
            Id = d.Id.ToString(),
            Created = d.CreatedDate,
            Name = d.Name,
            Note = d.Note,
            Pinned = d.Pinned,
            Input = d.Input,
            Semantic = d.Semantic,
            Source = new ExplorerSourceModel
            {
                From = d.SourceFrom,
                Entity = entity ?? d.SourceEntity // Fallback to raw ID if entity lookup fails
            }
        };
    }

    private PlatformProfile GetPlatformProfile(string platformKey)
    {
       
        var platformMap = PlatformProvider.GetPlatforms();
        var platformInfo = platformMap.FirstOrDefault(p => p.Key == platformKey);
        return new PlatformProfile
        {
            Key = platformKey,
            Label = platformInfo?.Label ?? platformKey,
            Type = platformInfo?.Type ?? "unknown",
            Image = platformInfo?.Image
        };
    }
}