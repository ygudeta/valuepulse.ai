using System;
using System.Threading;

namespace ValuePulse.Backend.Connectors.AI
{
    /// <summary>Who an AI call is made for, when the caller didn't say: the signed-in user's company.</summary>
    public interface IAiCallerContext
    {
        long? CompanyId { get; }
        long? UserId { get; }
    }

    /// <summary>
    /// Company for AI calls made outside a web request (background jobs): <c>using (AiCallScope.ForCompany(id)) { ... }</c>.
    /// Calls inside the scope use the company's AI Models settings and are logged against it.
    /// </summary>
    public static class AiCallScope
    {
        private static readonly AsyncLocal<long?> Company = new();

        public static long? CompanyId => Company.Value;

        public static IDisposable ForCompany(long companyId)
        {
            var previous = Company.Value;
            Company.Value = companyId;
            return new Restore(() => Company.Value = previous);
        }

        private sealed class Restore : IDisposable
        {
            private Action? _undo;
            public Restore(Action undo) => _undo = undo;
            public void Dispose() { _undo?.Invoke(); _undo = null; }
        }
    }
}
