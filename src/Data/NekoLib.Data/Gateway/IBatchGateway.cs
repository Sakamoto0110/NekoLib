using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Data.Query;

namespace NekoLib.Data.Gateway
{
    /// <summary>Optional capability for transactional batches of parameterized writes.</summary>
    public interface IBatchGateway
    {
        /// <inheritdoc cref="DatabaseGateway.ExecuteBatchAsync(IReadOnlyList{QueryBuilder}, DbBatchMode, DbSession, CancellationToken)"/>
        Task<int> ExecuteBatchAsync(
            IReadOnlyList<QueryBuilder> statements,
            DbBatchMode mode = DbBatchMode.Portable,
            DbSession? session = null,
            CancellationToken ct = default);

        /// <inheritdoc cref="DatabaseGateway.ExecuteBatchAsync(IReadOnlyList{DbBatchStatement}, DbBatchMode, DbSession, CancellationToken)"/>
        Task<int> ExecuteBatchAsync(
            IReadOnlyList<DbBatchStatement> statements,
            DbBatchMode mode = DbBatchMode.Portable,
            DbSession? session = null,
            CancellationToken ct = default);
    }

    /// <summary>Provides access to batching through the existing DML and database gateway views.</summary>
    public static class BatchGatewayExtensions
    {
        /// <summary>Submits ordered writes to a gateway that implements the batch capability.</summary>
        /// <param name="gateway">The database or DML gateway.</param>
        /// <param name="statements">Parameterized writes in execution order.</param>
        /// <param name="mode">Requested provider execution policy.</param>
        /// <param name="session">An optional session. An existing transaction stays caller-owned.</param>
        /// <param name="ct">Cancellation token for preparation and dispatch.</param>
        /// <returns>The provider-reported affected-row total.</returns>
        /// <exception cref="NotSupportedException">The gateway lacks the batch capability or required native support.</exception>
        public static Task<int> ExecuteBatchAsync(
            this IDmlGateway gateway,
            IReadOnlyList<DbBatchStatement> statements,
            DbBatchMode mode = DbBatchMode.Portable,
            DbSession? session = null,
            CancellationToken ct = default)
            => GetBatchGateway(gateway).ExecuteBatchAsync(statements, mode, session, ct);

        /// <summary>Translates and submits ordered INSERT, UPDATE and DELETE builders.</summary>
        /// <param name="gateway">The database or DML gateway.</param>
        /// <param name="statements">Write builders in execution order.</param>
        /// <param name="mode">Requested provider execution policy.</param>
        /// <param name="session">An optional session. An existing transaction stays caller-owned.</param>
        /// <param name="ct">Cancellation token for preparation and dispatch.</param>
        /// <returns>The provider-reported affected-row total.</returns>
        /// <exception cref="NotSupportedException">The gateway lacks the batch capability or required native support.</exception>
        public static Task<int> ExecuteBatchAsync(
            this IDmlGateway gateway,
            IReadOnlyList<QueryBuilder> statements,
            DbBatchMode mode = DbBatchMode.Portable,
            DbSession? session = null,
            CancellationToken ct = default)
            => GetBatchGateway(gateway).ExecuteBatchAsync(statements, mode, session, ct);

        private static IBatchGateway GetBatchGateway(IDmlGateway gateway)
        {
            if (gateway == null)
                throw new ArgumentNullException(nameof(gateway));
            if (!(gateway is IBatchGateway batches))
                throw new NotSupportedException("This gateway does not implement IBatchGateway.");

            return batches;
        }
    }
}
