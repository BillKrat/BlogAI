namespace BlogEngine.Core.Web.HttpModules
{
    using System;
    using System.Collections.Generic;
    using System.Configuration;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Threading.Tasks;
    using Newtonsoft.Json;

    /// <summary>Allows one thing at most once per window (the report to the API must never become a flood).</summary>
    public sealed class ReportThrottle
    {
        private readonly TimeSpan window;
        private readonly Func<DateTime> clock;
        private readonly object sync = new object();
        private DateTime last = DateTime.MinValue;

        public ReportThrottle(TimeSpan window, Func<DateTime> clock = null)
        {
            this.window = window;
            this.clock = clock ?? (() => DateTime.UtcNow);
        }

        public bool TryAcquire()
        {
            lock (this.sync)
            {
                var now = this.clock();
                if (this.last != DateTime.MinValue && now - this.last < this.window)
                {
                    return false;
                }

                this.last = now;
                return true;
            }
        }
    }

    /// <summary>
    /// Tells the new API (POST api/client-errors, anonymous, itself rate limited, recorded in its exception log) that this site could not
    /// reach its data store. The report carries the exception type chain only: a SQL message names the login and a connection string can
    /// carry the password. Failures to report are swallowed; reporting must never take a request down.
    /// </summary>
    public static class StoreFailureReport
    {
        private const string DefaultEndpoint = "https://api.global-webnet.com/api/client-errors";
        private static readonly ReportThrottle Throttle = new ReportThrottle(TimeSpan.FromMinutes(10));

        /// <summary>The JSON body the endpoint reads: message, stack (the type chain) and url (without a query string).</summary>
        public static string Build(Exception failure, string url)
        {
            var chain = new List<string>();
            for (var e = failure; e != null && chain.Count < 8; e = e.InnerException)
            {
                chain.Add(e.GetType().FullName);
            }

            var path = url ?? string.Empty;
            var q = path.IndexOf('?');
            if (q >= 0)
            {
                path = path.Substring(0, q);
            }

            return JsonConvert.SerializeObject(new
            {
                message = "BlogEngine data store did not answer: " + (chain.Count > 0 ? chain[chain.Count - 1] : "unknown"),
                stack = string.Join(" <- ", chain),
                url = path
            });
        }

        /// <summary>Sends the report in the background, at most once per ten minutes. The address can be changed with the appSetting ErrorReportUrl (empty turns it off).</summary>
        public static void Send(Exception failure, string url)
        {
            try
            {
                var endpoint = ConfigurationManager.AppSettings["ErrorReportUrl"] ?? DefaultEndpoint;
                if (endpoint.Length == 0 || !endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !Throttle.TryAcquire())
                {
                    return;
                }

                var body = Build(failure, url);
                Task.Run(async () =>
                {
                    try
                    {
                        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                        using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
                        using (var content = new StringContent(body, Encoding.UTF8, "application/json"))
                        {
                            await client.PostAsync(endpoint, content).ConfigureAwait(false);
                        }
                    }
                    catch
                    {
                        // the API may be down too; the local log already has the failure
                    }
                });
            }
            catch
            {
                // reporting must never throw from the guard
            }
        }
    }
}
