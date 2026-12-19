using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Service
{
    public sealed partial class OntologyEditService
    {
        /// <summary>
        /// Saves one computed property (add or change) or removes one on an entity, already checked by the explorer. The change
        /// goes into the ontology's history (who, what), like every other ontology edit. The caller checked cycles and types.
        /// </summary>
        public async Task<List<ComputedProperty>> SaveComputedAsync(long productId, string entityId, ComputedProperty? rule, string? removeId, CancellationToken ct = default)
        {
            var current = await _arango.GetOntologyByProductIdAsync(productId.ToString());
            var (ontology, who) = await LoadForChangeAsync(productId, Math.Max(1, current?.Version ?? 1), ct);
            var entity = ontology.Content.Entities.FirstOrDefault(e => e.Id == entityId)
                         ?? throw new OntologyEditException(StatusCodes.Status404NotFound, "This object type isn't in the ontology.");
            entity.Computed ??= new();
            var now = DateTime.UtcNow;
            string summary;
            if (rule != null)
            {
                var old = entity.Computed.FirstOrDefault(c => c.Id == rule.Id);
                rule.UpdatedBy = who.Name; rule.UpdatedAt = now;
                if (old == null) { entity.Computed.Add(rule); summary = $"Added computed property \"{rule.Name}\" on {entity.Name}: {rule.Sentence ?? rule.Description ?? rule.Conditions.Count + " condition(s)"}."; }
                else { entity.Computed[entity.Computed.IndexOf(old)] = rule; summary = $"Changed computed property \"{rule.Name}\" on {entity.Name}: {rule.Sentence ?? rule.Conditions.Count + " condition(s)"}."; }
            }
            else
            {
                var old = entity.Computed.FirstOrDefault(c => c.Id == removeId)
                          ?? throw new OntologyEditException(StatusCodes.Status404NotFound, "That computed property doesn't exist.");
                entity.Computed.Remove(old);
                summary = $"Removed computed property \"{old.Name}\" from {entity.Name}.";
            }
            Record(ontology, who, "edit", summary, now);
            ontology.Version = Math.Max(1, ontology.Version) + 1;
            await _arango.UpsertVertexAsync("Ontology", ontology.Key, ontology);
            return entity.Computed;
        }
    }
}
