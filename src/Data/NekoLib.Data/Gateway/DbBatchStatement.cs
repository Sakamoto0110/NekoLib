using System;
using System.Collections.Generic;

namespace NekoLib.Data.Gateway
{
    /// <summary>Chooses how the gateway submits a batch of writes.</summary>
    public enum DbBatchMode
    {
        /// <summary>Executes one parameterized command at a time in the shared transaction.</summary>
        Portable,

        /// <summary>Uses provider batching where available and portable execution otherwise.</summary>
        PreferNative,

        /// <summary>Requires a native provider batch for nonempty input and fails before any writes if unavailable.</summary>
        RequireNative
    }

    /// <summary>Describes one parameterized non-query command in a gateway batch.</summary>
    public sealed class DbBatchStatement
    {
        /// <summary>Gets the trusted provider SQL for this command.</summary>
        public string Sql { get; }

        internal Dictionary<string, object?>? Parameters { get; }
        internal DbCommandPolicy? CommandPolicy { get; }

        internal DbBatchStatement(string sql, Dictionary<string, object?>? parameters, DbCommandPolicy commandPolicy)
            : this(sql, parameters)
        {
            CommandPolicy = commandPolicy;
        }

        /// <summary>Creates a command from trusted SQL and optional input parameters.</summary>
        /// <param name="sql">Provider SQL for a write that participates in the transaction.</param>
        /// <param name="parameters">Values or input parameter specifications keyed by logical name.</param>
        /// <remarks>Keep the parameter dictionary and its values unchanged during execution.</remarks>
        public DbBatchStatement(string sql, Dictionary<string, object?>? parameters = null)
        {
            if (string.IsNullOrWhiteSpace(sql))
                throw new ArgumentException("Batch SQL must be nonempty.", nameof(sql));

            Sql = sql;
            Parameters = parameters;
        }
    }
}
