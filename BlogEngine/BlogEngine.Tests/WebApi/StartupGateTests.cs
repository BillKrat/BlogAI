using BlogEngine.Core.Web.HttpModules;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

namespace BlogEngine.Tests.WebApi
{
    /// <summary>
    /// A data store that is down (a rotated database password) must never crash the site: the gate reports not ready, probes at most once per
    /// interval, opens when the store answers again, and keeps only the exception type (its message can name the login).
    /// </summary>
    [TestClass]
    public class StartupGateTests
    {
        private DateTime now;

        [TestInitialize]
        public void Setup()
        {
            now = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        }

        private StartupGate Gate(Func<Exception> probe) => new StartupGate(probe, TimeSpan.FromSeconds(15), () => now);

        [TestMethod]
        public void A_store_that_answers_opens_the_gate_and_it_stays_open()
        {
            var probes = 0;
            var gate = Gate(() => { probes++; return null; });

            Assert.IsTrue(gate.Check(false));
            Assert.IsTrue(gate.Check(false));
            Assert.AreEqual(1, probes);
            Assert.IsNull(gate.LastErrorType);
        }

        [TestMethod]
        public void A_store_that_is_down_keeps_the_gate_closed_without_throwing()
        {
            var gate = Gate(() => new InvalidOperationException("Login failed for user 'x'."));

            Assert.IsFalse(gate.Check(false));
            Assert.AreEqual(typeof(InvalidOperationException).FullName, gate.LastErrorType);
        }

        [TestMethod]
        public void A_probe_that_throws_is_treated_as_down()
        {
            var gate = Gate(() => { throw new TimeoutException("no reply"); });

            Assert.IsFalse(gate.Check(false));
            Assert.AreEqual(typeof(TimeoutException).FullName, gate.LastErrorType);
        }

        [TestMethod]
        public void The_probe_runs_at_most_once_per_interval_while_down()
        {
            var probes = 0;
            var gate = Gate(() => { probes++; return new InvalidOperationException("down"); });

            Assert.IsFalse(gate.Check(false));
            now = now.AddSeconds(5);
            Assert.IsFalse(gate.Check(false));
            Assert.AreEqual(1, probes);

            now = now.AddSeconds(11);
            Assert.IsFalse(gate.Check(false));
            Assert.AreEqual(2, probes);
        }

        [TestMethod]
        public void The_gate_opens_without_a_restart_when_the_store_comes_back()
        {
            var down = true;
            var gate = Gate(() => down ? new InvalidOperationException("down") : null);

            Assert.IsFalse(gate.Check(false));
            down = false;
            now = now.AddSeconds(16);

            Assert.IsTrue(gate.Check(false));
            Assert.IsNull(gate.LastErrorType);
        }

        [TestMethod]
        public void A_health_check_may_probe_sooner_than_a_page_request()
        {
            var probes = 0;
            var gate = Gate(() => { probes++; return new InvalidOperationException("down"); });

            Assert.IsFalse(gate.Check(false));
            now = now.AddSeconds(2);

            Assert.IsFalse(gate.Check(true));
            Assert.AreEqual(2, probes);
        }

        [TestMethod]
        public void The_error_type_never_carries_the_message()
        {
            var gate = Gate(() => new InvalidOperationException("Login failed for user 'db_admin'."));

            gate.Check(false);

            Assert.IsFalse(gate.LastErrorType.Contains("db_admin"));
        }
    }
}
