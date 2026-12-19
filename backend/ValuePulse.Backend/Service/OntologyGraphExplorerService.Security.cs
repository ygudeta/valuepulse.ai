using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// Ontology security per entity and attribute. An entity or attribute marked "owners" — and any column the catalog
    /// classifies as restricted — is seen only by the product's owner, custodians and approvers. Everyone else gets the
    /// entity left out (Data tab, graph, questions) and the values masked. Fails closed: a read path that hasn't asked who
    /// the viewer is shows masked values.
    /// </summary>
    public partial class OntologyGraphExplorerService
    {
        public const string Masked = "•••";
        private bool _viewerIsOwner;

        /// <summary>Who is reading this product: called once at the start of every read path.</summary>
        public async Task<bool> UseViewerAsync(string productId)
        {
            _viewerIsOwner = false;
            if (!long.TryParse(productId, out var pid)) return false;
            var user = _services.GetService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
            if (user == null || user.UserId <= 0) return false;
            var p = await _dbContext.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pid && x.CompanyId == user.CompanyId);
            if (p == null) return false;
            var me = user.UserId.ToString();
            bool Owns(long id) => p.OwnerId == id
                             // products without custodians or approvals store null: a non-owner must not fail here
                             || (p.Custodians?.Any(u => string.Equals(u.Id?.ToString(), id.ToString(), StringComparison.Ordinal)) ?? false)
                             || (p.Approvals?.Any(a => string.Equals(a.Signatory, id.ToString(), StringComparison.Ordinal)) ?? false);
            _viewerIsOwner = Owns(user.UserId);
            // "View as": the intersection of the caller's and the other person's view, so it can only ever show less
            if (_viewAsUser is { } other && other != user.UserId) _viewerIsOwner = _viewerIsOwner && Owns(other);
            return _viewerIsOwner;
        }

        private long? _viewAsUser;
        public void ViewAs(long? userId) => _viewAsUser = userId;

        private bool EntityHidden(BusinessEntity e) => !_viewerIsOwner && string.Equals(e?.Access, "owners", StringComparison.OrdinalIgnoreCase);

        /// <summary>Physical columns this viewer may not see on the entity's table.</summary>
        private HashSet<string> HiddenColumns(BusinessEntity e, IReadOnlyList<ColumnVertex> cols)
        {
            var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_viewerIsOwner) return hidden;
            foreach (var a in e?.KeyAttributes ?? new())
                if (string.Equals(a.Access, "owners", StringComparison.OrdinalIgnoreCase))
                {
                    var col = a.Column ?? cols?.FirstOrDefault(c => string.Equals(c.Name, a.Name, StringComparison.OrdinalIgnoreCase))?.Name;
                    if (col != null) hidden.Add(col);
                }
            foreach (var c in cols ?? Array.Empty<ColumnVertex>())
                if (string.Equals(c.Classification?.Sensitivity, "restricted", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c.Sensitivity, "restricted", StringComparison.OrdinalIgnoreCase))
                    hidden.Add(c.Name);
            return hidden;
        }

        /// <summary>Masks what the viewer may not see on rows already built (keys and joins were made from the real values).</summary>
        private void MaskItems(List<ConceptItem> items, BusinessEntity entity, IReadOnlyList<ColumnVertex> cols)
        {
            var hidden = HiddenColumns(entity, cols);
            if (hidden.Count == 0 || items.Count == 0) return;
            var attrs = entity?.KeyAttributes ?? new();
            foreach (var it in items)
            {
                var secret = new List<string>();
                for (var i = 0; i < attrs.Count && i < it.Values.Count; i++)
                {
                    var col = attrs[i].Column ?? attrs[i].Name;
                    if (hidden.Contains(col) || string.Equals(attrs[i].Access, "owners", StringComparison.OrdinalIgnoreCase))
                    {
                        if (it.Values[i] != null) secret.Add(it.Values[i].ToString());
                        it.Values[i] = Masked;
                    }
                }
                foreach (var col in hidden)
                    if (it.Raw.TryGetValue(col, out var v) && v != null) secret.Add(v.ToString());
                it.Hidden = hidden;
                // a display name built from a hidden value would give it away
                if (it.Name != null && secret.Any(s => !string.IsNullOrEmpty(s) && s.Length > 1 && it.Name.Contains(s, StringComparison.OrdinalIgnoreCase)))
                    it.Name = $"{entity?.Name} ({Masked})";
            }
        }
    }
}
