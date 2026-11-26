namespace BlogEngine.Core.Web.HttpModules
{
    using System;
    using System.IO;
    using System.Web;

    /// <summary>
    /// First module in the pipeline. While the blog data store does not answer (for example the database password changed),
    /// the site stays up: the health address /health.axd reports Unhealthy with 503, files that exist on disk and the
    /// single-page client index page are still served, and every other request gets a plain 503 with Retry-After.
    /// Nothing about the failure (login, server, message) is sent to the visitor. When the store answers again the next
    /// request (at most one probe every 15 seconds) opens the gate without a restart.
    /// </summary>
    public class DatabaseGuardModule : IHttpModule
    {
        private const string HealthPath = "~/health.axd";

        private static readonly StartupGate Gate = new StartupGate(ProbeStore, TimeSpan.FromSeconds(15));

        public void Dispose()
        {
        }

        public void Init(HttpApplication context)
        {
            context.BeginRequest += OnBeginRequest;
        }

        private static Exception ProbeStore()
        {
            try
            {
                var blogs = Blog.Blogs;
                return blogs == null ? new InvalidOperationException("No blog list.") : null;
            }
            catch (Exception ex)
            {
                try
                {
                    // The message goes to the server log only (it can name the login); the visitor never sees it.
                    var inner = ex.GetBaseException();
                    Utils.Log("The data store did not answer: " + inner.GetType().FullName + ": " + inner.Message);
                }
                catch
                {
                    // logging must never throw from the guard
                }

                // Also tell the new API, so the failure shows in its exception log (type only, never the message).
                var current = HttpContext.Current;
                StoreFailureReport.Send(ex, current != null ? current.Request.Url.ToString() : null);
                return ex;
            }
        }

        private const string AnsweredKey = "gwn-store-guard-answered";

        /// <summary>
        /// True when this guard already answered the request because the data store is down. CompleteRequest skips later pipeline steps
        /// but not the other handlers of the same event (and never EndRequest), so any module or Global.asax handler that reads the
        /// data store checks this first and returns.
        /// </summary>
        public static bool Answered(HttpContext context)
        {
            return context != null && context.Items.Contains(AnsweredKey);
        }

        private static void OnBeginRequest(object sender, EventArgs e)
        {
            var context = ((HttpApplication)sender).Context;
            var request = context.Request;
            var response = context.Response;

            if (string.Equals(request.AppRelativeCurrentExecutionFilePath, HealthPath, StringComparison.OrdinalIgnoreCase))
            {
                var ok = Gate.Check(true);
                context.Items[AnsweredKey] = true;
                response.Clear();
                response.StatusCode = ok ? 200 : 503;
                response.ContentType = "application/json";
                response.Cache.SetCacheability(HttpCacheability.NoCache);
                response.Write(ok ? "{\"status\":\"Healthy\"}" : "{\"status\":\"Unhealthy\",\"reason\":\"data store unavailable\"}");
                context.ApplicationInstance.CompleteRequest();
                return;
            }

            if (Gate.Check(false))
            {
                return;
            }

            context.Items[AnsweredKey] = true;
            if (TryServeStaticFile(context))
            {
                return;
            }

            response.Clear();
            response.StatusCode = 503;
            response.StatusDescription = "Service Unavailable";
            response.AppendHeader("Retry-After", "30");
            response.ContentType = "text/html";
            response.Cache.SetCacheability(HttpCacheability.NoCache);
            response.Write("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Temporarily unavailable</title></head>"
                + "<body><h1>Temporarily unavailable</h1><p>This site is having trouble reaching its data. Please try again in a minute.</p></body></html>");
            context.ApplicationInstance.CompleteRequest();
        }

        /// <summary>
        /// Serves what needs no data store: a file that exists on disk (not a page or handler that would use the store), or the
        /// client index page for a route with no file extension.
        /// </summary>
        private static bool TryServeStaticFile(HttpContext context)
        {
            try
            {
                var request = context.Request;
                var path = request.PhysicalPath;
                var extension = Path.GetExtension(path ?? string.Empty).ToLowerInvariant();
                string file = null;

                if (extension.Length > 0)
                {
                    var dynamicFile = extension == ".aspx" || extension == ".ashx" || extension == ".axd" || extension == ".asmx" || extension == ".config" || extension == ".master";
                    if (!dynamicFile && File.Exists(path))
                    {
                        file = path;
                    }
                }
                else
                {
                    var index = Path.Combine(request.PhysicalApplicationPath, "index.html");
                    if (File.Exists(index))
                    {
                        file = index;
                    }
                }

                if (file == null)
                {
                    return false;
                }

                var response = context.Response;
                response.Clear();
                response.StatusCode = 200;
                response.ContentType = MimeMapping.GetMimeMapping(file);
                response.TransmitFile(file);
                context.ApplicationInstance.CompleteRequest();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
