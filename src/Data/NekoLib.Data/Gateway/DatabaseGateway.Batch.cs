using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Data.Internal.Gateway;
using NekoLib.Data.Query;

namespace NekoLib.Data.Gateway
{
    public sealed partial class DatabaseGateway : IBatchGateway
    {
        /// <summary>Executes ordered writes within one database transaction.</summary>
        /// <param name="statements">Trusted, parameterized non-query commands. Do not modify the list during execution.</param>
        /// <param name="mode">Whether to prefer native batching. Portable execution is the default.</param>
        /// <param name="session">An optional open session affiliated with this gateway context.</param>
        /// <param name="ct">Cancellation observed during preparation and execution.</param>
        /// <returns>The affected-row total, -1 when no counts are reported, or zero for an empty list.</returns>
        /// <exception cref="NotSupportedException">A nonempty batch requires unavailable native support.</exception>
        /// <remarks>
        /// With no active session transaction, the gateway starts and commits its own
        /// transaction and rolls back on execution failure. A supplied active transaction
        /// is owned by the caller. Success in that case leaves the writes pending and
        /// failure can leave partial work pending or cause a provider-side abort. The caller
        /// decides how to resolve that transaction. A connection loss during commit can
        /// leave the outcome uncertain.
        ///
        /// Supply transactional DML without transaction control or output parameters.
        /// Native execution requires a modern target and a provider with named-parameter
        /// batch support. The batch is submitted as one provider batch with separate
        /// parameters for each statement. Provider limits apply, and the gateway does
        /// not split a batch or retry a dispatched native batch. Provider errors are
        /// propagated. When rollback also fails, both exceptions are retained.
        /// </remarks>
        public async Task<int> ExecuteBatchAsync(
            IReadOnlyList<DbBatchStatement> statements,
            DbBatchMode mode = DbBatchMode.Portable,
            DbSession? session = null,
            CancellationToken ct = default)
        {
            ValidateBatchRequest(statements, mode, session, ct);
            if (statements.Count == 0)
                return 0;

            for (int index = 0; index < statements.Count; index++)
            {
                DbBatchStatement statement = statements[index] ??
                    throw new ArgumentException("Batch statements cannot be null.", nameof(statements));
                ValidateBatchParameters(statement.Parameters);
            }

            using DbSession? ownedSession = session == null
                ? await OpenSessionAsync(ct).ConfigureAwait(false)
                : null;
            return await ExecuteTransactionalBatchAsync(statements, mode, session ?? ownedSession!, ct)
                .ConfigureAwait(false);
        }

        /// <summary>Translates and executes ordered INSERT, UPDATE and DELETE builders in one transaction.</summary>
        /// <param name="statements">Write builders. Use trusted identifiers and parameterized values.</param>
        /// <param name="mode">Portable by default. A native batch needs a single effective timeout.</param>
        /// <param name="session">An optional open session. An active transaction remains caller-owned.</param>
        /// <param name="ct">Cancellation token for preparation and dispatch.</param>
        /// <returns>The affected-row total, -1 for unknown counts, or zero for an empty list.</returns>
        /// <remarks>
        /// Translation, write guards and logical type adaptation run before the first write.
        /// A gateway-owned transaction is committed on success and rolled back on execution failure.
        /// An existing transaction can retain partial work after failure. The caller must resolve it.
        /// Mixed timeouts use individual commands in PreferNative mode. No dispatched batch is replayed.
        /// </remarks>
        /// <exception cref="ArgumentException">A builder is missing or does not represent a write.</exception>
        /// <exception cref="NotSupportedException">Required native execution is unavailable.</exception>
        public async Task<int> ExecuteBatchAsync(
            IReadOnlyList<QueryBuilder> statements,
            DbBatchMode mode = DbBatchMode.Portable,
            DbSession? session = null,
            CancellationToken ct = default)
        {
            ValidateBatchRequest(statements, mode, session, ct);
            if (statements.Count == 0)
                return 0;

            var queries = new DatabaseQuery[statements.Count];
            for (int index = 0; index < queries.Length; index++)
            {
                ct.ThrowIfCancellationRequested();
                QueryBuilder builder = statements[index];
                if (builder == null || !builder.IsWrite)
                    throw new ArgumentException("Batch builders must be INSERT, UPDATE or DELETE statements.", nameof(statements));

                DatabaseQuery query = TranslateDml(builder);
                query.CommandPolicy.Validate(nameof(statements));
                ValidateBatchParameters(query.Parameters);
                queries[index] = query;
            }

            // DbBatch has one timeout. Keep per-command overrides on the portable path.
            if (mode != DbBatchMode.Portable)
            {
                int? timeout = GetCommandTimeout(queries[0].CommandPolicy);
                for (int index = 1; index < queries.Length; index++)
                {
                    if (timeout == GetCommandTimeout(queries[index].CommandPolicy))
                        continue;
                    if (mode == DbBatchMode.RequireNative)
                        throw new NotSupportedException("Native batches require a common command timeout.");

                    mode = DbBatchMode.Portable;
                    break;
                }
            }

            using DbSession? ownedSession = session == null
                ? await OpenSessionAsync(ct).ConfigureAwait(false)
                : null;
            DbSession activeSession = session ?? ownedSession!;

            // Resolve schema-dependent conversions before starting a gateway-owned transaction.
            var prepared = new DbBatchStatement[queries.Length];
            for (int index = 0; index < queries.Length; index++)
            {
                ct.ThrowIfCancellationRequested();
                DatabaseQuery query = queries[index];
                try
                {
                    var parameters = await PrepareLogicalParametersAsync(
                        activeSession.Connection, query.Parameters, query.LogicalParameters, activeSession, ct)
                        .ConfigureAwait(false);
                    // A custom conversion can itself return a parameter specification.
                    ValidateBatchParameters(parameters);
                    prepared[index] = new DbBatchStatement(query.Sql, parameters, query.CommandPolicy);
                }
                catch (Exception error) when (!(error is OperationCanceledException))
                {
                    ctx.RaiseError(query.Sql, error);
                    throw;
                }
            }

            return await ExecuteTransactionalBatchAsync(prepared, mode, activeSession, ct).ConfigureAwait(false);
        }

        private void ValidateBatchRequest<T>(
            IReadOnlyList<T> statements, DbBatchMode mode, DbSession? session, CancellationToken ct)
        {
            if (statements == null)
                throw new ArgumentNullException(nameof(statements));
            if (mode != DbBatchMode.Portable && mode != DbBatchMode.PreferNative && mode != DbBatchMode.RequireNative)
                throw new ArgumentOutOfRangeException(nameof(mode));

            ct.ThrowIfCancellationRequested();
            if (session != null)
                GetSessionConnection(session);
        }

        private static void ValidateBatchParameters(Dictionary<string, object?>? parameters)
        {
            if (parameters == null)
                return;

            foreach (var parameter in parameters)
            {
                if (!(parameter.Value is DbParameterSpec specification))
                    continue;

                specification.Validate(parameter.Key);
                if (specification.Direction != ParameterDirection.Input)
                    throw new ArgumentException("Batch parameters must be input parameters.", nameof(parameters));
            }
        }

        private async Task<int> ExecuteTransactionalBatchAsync(
            IReadOnlyList<DbBatchStatement> statements,
            DbBatchMode mode,
            DbSession activeSession,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            bool ownsTransaction = activeSession.Transaction == null;
            if (ownsTransaction)
                activeSession.BeginTransaction();

            try
            {
                int result = await ExecuteBatchCoreAsync(statements, mode, activeSession, ct)
                    .ConfigureAwait(false);
                if (ownsTransaction)
                {
                    ct.ThrowIfCancellationRequested();
                    activeSession.Commit();
                }

                return result;
            }
            catch (Exception executionError)
            {
                if (ownsTransaction && activeSession.Transaction != null)
                {
                    try
                    {
                        activeSession.Rollback();
                    }
                    catch (Exception rollbackError)
                    {
                        throw new AggregateException("Batch execution and rollback failed.", executionError, rollbackError);
                    }
                }

                throw;
            }
        }

        private async Task<int> ExecuteBatchCoreAsync(
            IReadOnlyList<DbBatchStatement> statements,
            DbBatchMode mode,
            DbSession session,
            CancellationToken ct)
        {
#if NET9_0_OR_GREATER
            if (mode != DbBatchMode.Portable &&
                ctx.Options.ParameterBindingMode != DbParameterBindingMode.Positional &&
                session.Connection.CanCreateBatch)
            {
                int? nativeResult = await TryExecuteNativeBatchAsync(statements, session, ct)
                    .ConfigureAwait(false);
                if (nativeResult.HasValue)
                    return nativeResult.Value;
            }
#endif

            if (mode == DbBatchMode.RequireNative)
            {
                throw new NotSupportedException(
                    "This target, connection or parameter binding cannot execute the requested native batch.");
            }

            int total = -1;
            for (int index = 0; index < statements.Count; index++)
            {
                ct.ThrowIfCancellationRequested();
                DbBatchStatement statement = statements[index];
                int count = await ExecuteDmlAsync(statement.Sql, statement.Parameters, ct, session, statement.CommandPolicy)
                    .ConfigureAwait(false);
                if (count >= 0)
                    total = checked(Math.Max(0, total) + count);
            }

            return total;
        }

#if NET9_0_OR_GREATER
        private async Task<int?> TryExecuteNativeBatchAsync(
            IReadOnlyList<DbBatchStatement> statements,
            DbSession session,
            CancellationToken ct)
        {
            using DbBatch batch = session.Connection.CreateBatch();
            batch.Transaction = session.Transaction;
            if (GetCommandTimeout(statements[0].CommandPolicy) is int timeout)
                batch.Timeout = timeout;

            for (int index = 0; index < statements.Count; index++)
            {
                ct.ThrowIfCancellationRequested();
                DbBatchStatement statement = statements[index];
                DbBatchCommand command = batch.CreateBatchCommand();
                command.CommandText = statement.Sql;
                command.CommandType = CommandType.Text;
                if (statement.Parameters != null && statement.Parameters.Count != 0)
                {
                    if (!command.CanCreateParameter)
                        return null;

                    foreach (KeyValuePair<string, object?> entry in statement.Parameters)
                    {
                        DbParameter parameter = command.CreateParameter();
                        DbParameterFactory.Configure(parameter, entry.Key, entry.Value, includeName: true);
                        command.Parameters.Add(parameter);
                    }
                }

                batch.BatchCommands.Add(command);
            }

            ct.ThrowIfCancellationRequested();
            // Check demand at each stage so dispatch observers can subscribe to later events.
            string? formattedSql = null;
            if (ctx.HasSqlDispatchObservers)
                ctx.RaiseSqlDispatch(GetBatchEventSql(statements, ref formattedSql));

            try
            {
                int result = await batch.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (ctx.HasSuccessObservers)
                    ctx.RaiseSuccess(GetBatchEventSql(statements, ref formattedSql), result);
                return result;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                if (ctx.HasErrorObservers)
                    ctx.RaiseError(GetBatchEventSql(statements, ref formattedSql), exception);
                throw;
            }
        }

        private string GetBatchEventSql(IReadOnlyList<DbBatchStatement> statements, ref string? formattedSql)
        {
            if (!ctx.Options.EmitRawSqlInEvents)
                return string.Empty;

            return formattedSql ??= string.Join(Environment.NewLine, statements.Select(statement => statement.Sql));
        }
#endif
    }
}
