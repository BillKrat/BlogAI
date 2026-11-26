using BlogEngine.Core.Web.HttpModules;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;

namespace BlogEngine.Tests.WebApi
{
    /// <summary>
    /// The report sent to the new API client-errors endpoint when the data store is down. A SQL exception message names the login
    /// (and a connection string can carry the password), so the report carries the exception type chain and nothing else from it.
    /// </summary>
    [TestClass]
    public class StoreFailureReportTests
    {
        private static readonly Exception Failure = new InvalidOperationException(
            "Login failed for user 'db_admin'. Password=Hunter2;", new TimeoutException("Server=secret-host"));

        [TestMethod]
        public void The_report_names_the_failure_types_but_not_the_message_or_login()
        {
            var json = StoreFailureReport.Build(Failure, "https://global-webnet.com/post/x?token=abc");

            Assert.IsFalse(json.Contains("db_admin"));
            Assert.IsFalse(json.Contains("Hunter2"));
            Assert.IsFalse(json.Contains("secret-host"));
            Assert.IsTrue(json.Contains("System.InvalidOperationException"));
            Assert.IsTrue(json.Contains("System.TimeoutException"));
        }

        [TestMethod]
        public void The_report_has_the_three_fields_the_endpoint_reads_and_no_query_string()
        {
            var o = JObject.Parse(StoreFailureReport.Build(Failure, "https://global-webnet.com/post/x?token=abc"));

            Assert.IsFalse(string.IsNullOrWhiteSpace((string)o["message"]));
            Assert.IsNotNull(o["stack"]);
            Assert.AreEqual("https://global-webnet.com/post/x", (string)o["url"]);
        }

        [TestMethod]
        public void A_report_is_sent_at_most_once_per_window()
        {
            var now = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
            var throttle = new ReportThrottle(TimeSpan.FromMinutes(10), () => now);

            Assert.IsTrue(throttle.TryAcquire());
            now = now.AddMinutes(9);
            Assert.IsFalse(throttle.TryAcquire());
            now = now.AddMinutes(2);
            Assert.IsTrue(throttle.TryAcquire());
        }
    }
}
