namespace BlogEngine.Core.Web.HttpModules
{
    using System;

    /// <summary>
    /// Remembers whether the blog data store answered, and retries at most once per interval while it does not.
    /// A store that is down (a wrong or rotated database password, an unreachable server) must make the health check fail
    /// and the blog pages answer 503, never crash the application at start-up. The probe returns null when the store
    /// answers, otherwise the exception it threw. Only the exception type is kept: its message can name the login.
    /// </summary>
    public sealed class StartupGate
    {
        private readonly Func<Exception> probe;
        private readonly Func<DateTime> clock;
        private readonly TimeSpan retryInterval;
        private readonly object sync = new object();
        private volatile bool ready;
        private DateTime lastAttemptUtc = DateTime.MinValue;
        private string lastErrorType;

        public StartupGate(Func<Exception> probe, TimeSpan retryInterval, Func<DateTime> clock = null)
        {
            this.probe = probe;
            this.retryInterval = retryInterval;
            this.clock = clock ?? (() => DateTime.UtcNow);
        }

        /// <summary>The type name of the last probe failure, or null when the last probe succeeded.</summary>
        public string LastErrorType
        {
            get { lock (this.sync) { return this.lastErrorType; } }
        }

        /// <summary>
        /// True when the store answers. Once it has answered the gate stays open. While it has not, the probe runs at most
        /// once per retry interval (a forced check waits only one second since the last probe).
        /// </summary>
        public bool Check(bool force)
        {
            if (this.ready)
            {
                return true;
            }

            lock (this.sync)
            {
                if (this.ready)
                {
                    return true;
                }

                var now = this.clock();
                var wait = force ? TimeSpan.FromSeconds(1) : this.retryInterval;
                if (this.lastAttemptUtc != DateTime.MinValue && now - this.lastAttemptUtc < wait)
                {
                    return false;
                }

                this.lastAttemptUtc = now;
                Exception error;
                try
                {
                    error = this.probe();
                }
                catch (Exception ex)
                {
                    error = ex;
                }

                if (error == null)
                {
                    this.ready = true;
                    this.lastErrorType = null;
                    return true;
                }

                this.lastErrorType = error.GetBaseException().GetType().FullName;
                return false;
            }
        }
    }
}
