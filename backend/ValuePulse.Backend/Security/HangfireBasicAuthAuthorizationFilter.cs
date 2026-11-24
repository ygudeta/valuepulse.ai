using System.Net.Http.Headers;
using System.Text;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;

namespace ValuePulse.Backend.API.Security
{
    /// <summary>Protects <c>/hangfire</c> with HTTP Basic auth using configured credentials (not API JWT).</summary>
    public sealed class HangfireBasicAuthAuthorizationFilter : IDashboardAuthorizationFilter
    {
        public bool Authorize(DashboardContext context)
        {
            var http = context.GetHttpContext();
            var opts = http.RequestServices.GetRequiredService<IOptions<HangfireDashboardOptions>>().Value;

            if (string.IsNullOrEmpty(opts.User) || string.IsNullOrEmpty(opts.Password))
            {
                var env = http.RequestServices.GetRequiredService<IWebHostEnvironment>();
                return env.IsDevelopment();
            }

            var header = http.Request.Headers.Authorization.ToString();
            if (string.IsNullOrEmpty(header) || !AuthenticationHeaderValue.TryParse(header, out var auth) ||
                !string.Equals(auth.Scheme, "Basic", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(auth.Parameter))
                return false;

            string pair;
            try
            {
                pair = Encoding.UTF8.GetString(Convert.FromBase64String(auth.Parameter));
            }
            catch (FormatException)
            {
                return false;
            }

            var colon = pair.IndexOf(':');
            if (colon <= 0)
                return false;

            var user = pair[..colon];
            var password = pair[(colon + 1)..];
            return user == opts.User && password == opts.Password;
        }
    }
}
