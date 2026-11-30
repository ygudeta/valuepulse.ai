using Hangfire;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
 
using Hangfire;
using ValuePulse.Backend.API.Service.Jobs; 
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using System.Threading.Tasks;

namespace ValuePulse.Backend.API.Service
{
    public interface IProductJobScheduler
    {
        Task EnqueueProduct360Discovery(long productId);
        Task EnqueueGlossaryGeneration(long productId);
        /// <summary>Glossary generation for several products as ONE job (a parent with one step per product).</summary>
        Task EnqueueGlossaryGenerationBatch(IReadOnlyList<long> productIds);
    }

    public class HangfireProductJobScheduler : IProductJobScheduler
    {
        private readonly IBackgroundJobClient _backgroundJobClient;
        private readonly AppDbContext _context;

        public HangfireProductJobScheduler(IBackgroundJobClient backgroundJobClient, AppDbContext context)
        {
            _backgroundJobClient = backgroundJobClient;
            _context = context;
        }

        public async Task EnqueueProduct360Discovery(long productId)
        {
            var product = await _context.Products.FindAsync(productId);
            if (product == null) return; // a removed product: nothing to run, and no company to charge it to
            var companyId = product.CompanyId;
            // 1. Create Job Records
            // Parent Job container
            var parentJob = CreateJobRecord(null, productId, JobType.ProductDiscovery, "Product 360 discovery for " + product?.Name, companyId);
            _context.JobExecutions.Add(parentJob);
            _context.SaveChanges();

            // Child Jobs
            var discoveryJob = CreateJobRecord(parentJob.Id, productId, JobType.RelationshipDiscovery, "Relationship Discovery for product " + product?.Name, companyId);
            var ontologyJob = CreateJobRecord(parentJob.Id, productId, JobType.OntologyGeneration, "Ontology Generation for product " + product?.Name, companyId);

            _context.JobExecutions.AddRange(discoveryJob, ontologyJob);
            _context.SaveChanges();

            // 2. Chain Hangfire Jobs

            // A. Discovery (The "SQL Tool")
            string discoveryHfId = _backgroundJobClient.Enqueue<ProductJobService>(
                s => s.RunRelationshipDiscoveryAsync(discoveryJob.Id, productId));
            UpdateHfId(discoveryJob, discoveryHfId);

            // B. Ontology (Runs AFTER Discovery)
            string ontologyHfId = _backgroundJobClient.ContinueJobWith<ProductJobService>(
                discoveryHfId,
                s => s.RunOntologyGenerationAsync(ontologyJob.Id, productId));
            UpdateHfId(ontologyJob, ontologyHfId);

            // Update Parent with initial ID
            parentJob.HangfireJobId = discoveryHfId;
            _context.SaveChanges();
        }

        public async Task EnqueueGlossaryGeneration(long productId)
        {
            var product = await _context.Products.FindAsync(productId);
            if (product == null) return;
            var companyId = product.CompanyId;

            var job = CreateJobRecord(null, productId, JobType.GlossaryGeneration, "Glossary Generation for product " + product?.Name, companyId);
            _context.JobExecutions.Add(job);
            _context.SaveChanges();

            string hfId = _backgroundJobClient.Enqueue<ProductJobService>(
                s => s.RunGlossaryGenerationAsync(job.Id, productId));

            UpdateHfId(job, hfId);
            _context.SaveChanges();
        }

        /// <summary>Marks a parent that only groups child jobs (it has no Hangfire job of its own).</summary>
        public const string GroupHangfireId = "group";

        public async Task EnqueueGlossaryGenerationBatch(IReadOnlyList<long> productIds)
        {
            var ids = productIds.Distinct().ToList();
            if (ids.Count == 0) return;
            if (ids.Count == 1)
            {
                await EnqueueGlossaryGeneration(ids[0]);
                return;
            }

            var products = _context.Products.Where(p => ids.Contains(p.Id)).ToList();
            if (products.Count == 0) return;
            var companyId = products[0].CompanyId;
            var connections = products.Select(p => p.ConnectionId).Distinct().ToList();

            var parent = new JobExecution
            {
                JobName = $"Business glossary generation for {products.Count} products",
                ParentJobId = null,
                ProductId = null,
                ConnectionId = connections.Count == 1 ? connections[0] : null,
                CompanyId = companyId,
                JobType = JobType.GlossaryGeneration,
                Status = JobStatus.Queued,
                HangfireJobId = GroupHangfireId,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            };
            _context.JobExecutions.Add(parent);
            _context.SaveChanges();

            var children = products
                .Select(p => CreateJobRecord(parent.Id, p.Id, JobType.GlossaryGeneration, "Glossary Generation for product " + p.Name, companyId))
                .ToList();
            _context.JobExecutions.AddRange(children);
            _context.SaveChanges();

            foreach (var child in children)
            {
                var productId = child.ProductId!.Value;
                var hfId = _backgroundJobClient.Enqueue<ProductJobService>(s => s.RunGlossaryGenerationAsync(child.Id, productId));
                UpdateHfId(child, hfId);
            }
            _context.SaveChanges();
        }

        private JobExecution CreateJobRecord(long? parentId, long productId, JobType type, string JobName, long companyId)
        {
            return new JobExecution
            {
                JobName = JobName,
                ParentJobId = parentId,
                ProductId = productId,
                CompanyId = companyId,
                JobType = type,
                Status = JobStatus.Queued,
                HangfireJobId = "pending",
                CreatedAt = DateTime.UtcNow
            };
        }

        private void UpdateHfId(JobExecution job, string hfId)
        {
            job.HangfireJobId = hfId;
        }
    }
}