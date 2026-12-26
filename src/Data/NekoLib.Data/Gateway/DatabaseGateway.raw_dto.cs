#nullable enable
 
using NekoLib.Data.Query;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Data.Mapping;




#if NET6_0_OR_GREATER
using System.Diagnostics.CodeAnalysis;
#endif

namespace NekoLib.Data.Gateway
{
    public partial class DatabaseGateway
    {
        #region Raw API (RecordItem)

        /// <inheritdoc/>
        public Task<bool> ContainsData(string Sql, CancellationToken Ct = default)
        {
            return ContainsDataCore(Sql, null, null, Ct);
        }

        /// <inheritdoc/>
        public Task<bool> ContainsData(
            string Sql,
            Dictionary<string, object?>? Parameters,
            CancellationToken Ct = default)
        {
            return ContainsDataCore(Sql, Parameters, null, Ct);
        }

        /// <inheritdoc/>
        public Task<bool> ContainsData(string Sql, DbSession session, CancellationToken Ct = default)
        {
            return ContainsDataCore(Sql, null, session, Ct);
        }

        /// <inheritdoc/>
        public Task<bool> ContainsData(
            string Sql,
            Dictionary<string, object?>? Parameters,
            DbSession session,
            CancellationToken Ct = default)
        {
            return ContainsDataCore(Sql, Parameters, session, Ct);
        }

        private async Task<bool> ContainsDataCore(
            string Sql,
            Dictionary<string, object?>? Parameters,
            DbSession? session,
            CancellationToken Ct)
        {
            bool has = await WithCommandAsync(Sql, Parameters, async delegate (DbCommand cmd)
            {
                using(DbDataReader reader = await ExecuteReaderSafeAsync(cmd, Ct).ConfigureAwait(false))
                {
                    bool any = await ReadSafeAsync(reader, Ct).ConfigureAwait(false);
                    return any;
                }
            }, Ct, session).ConfigureAwait(false);

            return has;
        }

        /// <inheritdoc/>
        public Task<List<Dictionary<string, RecordItem>>> GetRaw(string Sql,CancellationToken Ct = default)
        {
            return GetRawCore(Sql, null, null, Ct);
        }

        /// <inheritdoc/>
        public Task<List<Dictionary<string, RecordItem>>> GetRaw(string Sql, Dictionary<string, object?>? Parameters,CancellationToken Ct = default)
        {
            return GetRawCore(Sql, Parameters, null, Ct);
        }

        /// <inheritdoc/>
        public Task<List<Dictionary<string, RecordItem>>> GetRaw(string Sql, Dictionary<string, object?>? Parameters, DbSession session, CancellationToken Ct = default)
        {
            return GetRawCore(Sql, Parameters, session, Ct);
        }

        internal async Task<List<Dictionary<string, RecordItem>>> GetRawCore(
            string Sql,
            Dictionary<string, object?>? Parameters,
            DbSession? session,
            CancellationToken Ct,
            DbCommandPolicy? commandPolicy = null,
            IReadOnlyList<LogicalParameter>? logicalParameters = null,
            ITemplateValidation? template = null)
        {
            List<Dictionary<string, RecordItem>> result = await WithCommandAsync(Sql,Parameters, async delegate (DbCommand cmd)
            {
                List<Dictionary<string, RecordItem>> list = new List<Dictionary<string, RecordItem>>();

                using(DbDataReader reader = await ExecuteReaderSafeAsync(cmd, Ct).ConfigureAwait(false))
                {
                    SchemaInfo schema = ExtractSchema(reader);

                    while(await ReadSafeAsync(reader, Ct).ConfigureAwait(false))
                    {
                        Ct.ThrowIfCancellationRequested();
                        list.Add(ReadRecordRow(reader, schema));
                    }
                }

                return list;
            }, Ct, session, commandPolicy, logicalParameters, template).ConfigureAwait(false);

            return result;
        }

        /// <inheritdoc/>
        public Task ReadRaw(string Sql,Action<Dictionary<string, RecordItem>> Callback,CancellationToken Ct = default)
        {
            return ReadRawCore(Sql, null, Callback, null, Ct);
        }

        /// <inheritdoc/>
        public Task ReadRaw(string Sql,Dictionary<string, object?>? Parameters,Action<Dictionary<string, RecordItem>> Callback,CancellationToken Ct = default)
        {
            return ReadRawCore(Sql, Parameters, Callback, null, Ct);
        }

        /// <inheritdoc/>
        public Task ReadRaw(string Sql,Dictionary<string, object?>? Parameters,Action<Dictionary<string, RecordItem>> Callback, DbSession session, CancellationToken Ct = default)
        {
            return ReadRawCore(Sql, Parameters, Callback, session, Ct);
        }

        private async Task ReadRawCore(
            string Sql,
            Dictionary<string, object?>? Parameters,
            Action<Dictionary<string, RecordItem>> Callback,
            DbSession? session,
            CancellationToken Ct,
            DbCommandPolicy? commandPolicy = null,
            IReadOnlyList<LogicalParameter>? logicalParameters = null)
        {
            if(Callback == null) throw new ArgumentNullException(nameof(Callback));
            if(ctx == null) throw new ArgumentNullException(nameof(ctx));

            await WithCommandAsync(Sql, Parameters, async delegate (DbCommand cmd)
            {
                using(DbDataReader reader = await ExecuteReaderSafeAsync(cmd, Ct).ConfigureAwait(false))
                {
                    SchemaInfo schema = ExtractSchema(reader);

                    while(await ReadSafeAsync(reader, Ct).ConfigureAwait(false))
                    {
                        Ct.ThrowIfCancellationRequested();
                        Callback(ReadRecordRow(reader, schema));
                    }
                }

                return 0;
            }, Ct, session, commandPolicy, logicalParameters).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public Task<List<Dictionary<string, RecordItem>>> GetRaw(QueryBuilder Builder,CancellationToken Ct = default)
        {
            return GetRawFromBuilder(Builder, null, Ct);
        }

        /// <inheritdoc/>
        public Task<List<Dictionary<string, RecordItem>>> GetRaw(QueryBuilder Builder, DbSession session, CancellationToken Ct = default)
        {
            return GetRawFromBuilder(Builder, session, Ct);
        }

        private async Task<List<Dictionary<string, RecordItem>>> GetRawFromBuilder(QueryBuilder Builder, DbSession? session, CancellationToken Ct)
        {
            if(Builder == null) throw new ArgumentNullException(nameof(Builder));

            var translator = ctx.Translator;
            QueryModel model = Builder.Build();
            DatabaseQuery dbq = translator.Translate(model);
            ctx.RaiseSqlGenerated(dbq.Sql);
            return await GetRawCore(
                dbq.Sql,
                dbq.Parameters,
                session,
                Ct,
                dbq.CommandPolicy,
                dbq.LogicalParameters).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public Task ReadRaw(QueryBuilder Builder ,Action<Dictionary<string, RecordItem>> Callback,CancellationToken Ct = default)
        {
            return ReadRawFromBuilder(Builder, Callback, null, Ct);
        }

        /// <inheritdoc/>
        public Task ReadRaw(QueryBuilder Builder ,Action<Dictionary<string, RecordItem>> Callback, DbSession session, CancellationToken Ct = default)
        {
            return ReadRawFromBuilder(Builder, Callback, session, Ct);
        }

        private async Task ReadRawFromBuilder(QueryBuilder Builder ,Action<Dictionary<string, RecordItem>> Callback, DbSession? session, CancellationToken Ct)
        {
            if(Builder == null) throw new ArgumentNullException(nameof(Builder));
            if(Callback == null) throw new ArgumentNullException(nameof(Callback));

            var translator = ctx.Translator;
            QueryModel model = Builder.Build();
            DatabaseQuery dbq = translator.Translate(model);
            ctx.RaiseSqlGenerated(dbq.Sql);

            await ReadRawCore(
                dbq.Sql,
                dbq.Parameters,
                Callback,
                session,
                Ct,
                dbq.CommandPolicy,
                dbq.LogicalParameters).ConfigureAwait(false);

        }

        /// <inheritdoc/>
        public Task<int> Insert(QueryBuilder Builder , CancellationToken Ct = default)
        {
            return ExecuteBuilderDmlAsync(Builder, null, Ct);
        }

        /// <inheritdoc/>
        public Task<int> Insert(
            QueryBuilder Builder,
            DbSession session,
            CancellationToken Ct = default)
        {
            return ExecuteBuilderDmlAsync(Builder, session, Ct);
        }

        /// <inheritdoc/>
        public Task<int> Update(QueryBuilder Builder , CancellationToken Ct = default)
        {
            return ExecuteBuilderDmlAsync(Builder, null, Ct);
        }

        /// <inheritdoc/>
        public Task<int> Update(
            QueryBuilder Builder,
            DbSession session,
            CancellationToken Ct = default)
        {
            return ExecuteBuilderDmlAsync(Builder, session, Ct);
        }

        /// <inheritdoc/>
        public Task<int> Delete(QueryBuilder Builder, CancellationToken Ct = default)
        {
            return ExecuteBuilderDmlAsync(Builder, null, Ct);
        }

        /// <inheritdoc/>
        public Task<int> Delete(
            QueryBuilder Builder,
            DbSession session,
            CancellationToken Ct = default)
        {
            return ExecuteBuilderDmlAsync(Builder, session, Ct);
        }

        private DatabaseQuery TranslateDml(QueryBuilder builder)
        {
            if (builder == null)
                throw new ArgumentNullException(nameof(builder));

            DatabaseQuery query = ctx.Translator.Translate(builder.Build());
            ctx.RaiseSqlGenerated(query.Sql);
            return query;
        }

        private async Task<int> ExecuteBuilderDmlAsync(
            QueryBuilder builder,
            DbSession? session,
            CancellationToken ct)
        {
            DatabaseQuery dbq = TranslateDml(builder);
            return await ExecuteDmlAsync(
                dbq.Sql,
                dbq.Parameters,
                ct,
                session,
                dbq.CommandPolicy,
                dbq.LogicalParameters).ConfigureAwait(false);
        }

        #endregion

        #region DTO API (strong typed, no IL fallback)
        /*
         *  var qb = new QueryBuilder()
         *               .Select("User_id")
         *               .From("Users")
         *               .where("something").build();
         *               
         *              var list =  new DatabaseWrapper(ctx).GetDto<User>(qb);
         *               
         *               
         *      
         * 
         * 
         * 
         * 
         * 
         */



        /// <inheritdoc/>
        public Task<List<T>> GetDto<
#if NET6_0_OR_GREATER
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)]
#endif
            T>(QueryBuilder Builder , CancellationToken Ct = default) where T : new()
        {
            return GetDtoFromBuilder<T>(Builder, null, Ct);
        }

        /// <inheritdoc/>
        public Task<List<T>> GetDto<
#if NET6_0_OR_GREATER
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)]
#endif
            T>(QueryBuilder Builder , DbSession session, CancellationToken Ct = default) where T : new()
        {
            return GetDtoFromBuilder<T>(Builder, session, Ct);
        }

        private async Task<List<T>> GetDtoFromBuilder<
#if NET6_0_OR_GREATER
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)]
#endif
            T>(QueryBuilder Builder , DbSession? session, CancellationToken Ct) where T : new()
        {
            if(Builder == null) throw new ArgumentNullException(nameof(Builder));

            QueryModel model = Builder.Build();
            DatabaseQuery dbq = ctx.Translator.Translate(model);
            ctx.RaiseSqlGenerated(dbq.Sql);

            return await GetDtoFromSql<T>(
                dbq.Sql,
                dbq.Parameters,
                Ct,
                session,
                dbq.CommandPolicy,
                dbq.LogicalParameters).ConfigureAwait(false);
        }

        internal async Task<List<T>> GetDtoFromSql<
#if NET6_0_OR_GREATER
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)]
#endif
            T>(
                string sql,
                Dictionary<string, object?>? parameters,
                CancellationToken ct = default,
                DbSession? session = null,
                DbCommandPolicy? commandPolicy = null,
                IReadOnlyList<LogicalParameter>? logicalParameters = null,
                ITemplateValidation? template = null) where T : new()
        {
            ReaderDtoMapper.ValidateTargetType(typeof(T));
            List<T> list = new List<T>();

            await WithCommandAsync(sql, parameters, async delegate (DbCommand cmd)
            {
                var mapper = new ReaderDtoMapper.ResultMapper<T>();
                ReadTypeAdaptationContext adaptationContext =
                    CreateReadTypeAdaptationContext(cmd.Connection, Guid.NewGuid());
                using(DbDataReader reader = await ExecuteReaderSafeAsync(cmd, ct).ConfigureAwait(false))
                {
                    while(await ReadSafeAsync(reader, ct).ConfigureAwait(false))
                    {
                        ct.ThrowIfCancellationRequested();
                        list.Add(mapper.Map(
                            reader,
                            ctx.Options.MappingFailureMode,
                            adaptationContext));
                    }
                }

                return 0;
            }, ct, session, commandPolicy, logicalParameters, template).ConfigureAwait(false);

            return list;
        }

        /// <inheritdoc/>
        public Task ReadDto<
#if NET6_0_OR_GREATER
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)]
#endif
            T>( QueryBuilder Builder , Action<T> Callback,CancellationToken Ct = default)where T : new()
        {
            return ReadDtoFromBuilder<T>(Builder, Callback, null, Ct);
        }

        /// <inheritdoc/>
        public Task ReadDto<
#if NET6_0_OR_GREATER
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)]
#endif
            T>( QueryBuilder Builder , Action<T> Callback, DbSession session, CancellationToken Ct = default)where T : new()
        {
            return ReadDtoFromBuilder<T>(Builder, Callback, session, Ct);
        }

        private async Task ReadDtoFromBuilder<
#if NET6_0_OR_GREATER
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)]
#endif
            T>( QueryBuilder Builder , Action<T> Callback, DbSession? session, CancellationToken Ct)where T : new()
        {
            if(Builder == null) throw new ArgumentNullException(nameof(Builder));
            if(Callback == null) throw new ArgumentNullException(nameof(Callback));

            QueryModel model = Builder.Build();
            DatabaseQuery dbq = ctx.Translator.Translate(model);
            ctx.RaiseSqlGenerated(dbq.Sql);

            await ReadDtoFromSql<T>(
                dbq.Sql,
                dbq.Parameters,
                Callback,
                Ct,
                session,
                dbq.CommandPolicy,
                dbq.LogicalParameters).ConfigureAwait(false);
        }

        private async Task ReadDtoFromSql<
#if NET6_0_OR_GREATER
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)]
#endif
            T>(
                string sql,
                Dictionary<string, object?>? parameters,
                Action<T> callback,
                CancellationToken ct = default,
                DbSession? session = null,
                DbCommandPolicy? commandPolicy = null,
                IReadOnlyList<LogicalParameter>? logicalParameters = null) where T : new()
        {
            ReaderDtoMapper.ValidateTargetType(typeof(T));
            await WithCommandAsync(sql, parameters, async delegate (DbCommand cmd)
            {
                var mapper = new ReaderDtoMapper.ResultMapper<T>();
                ReadTypeAdaptationContext adaptationContext =
                    CreateReadTypeAdaptationContext(cmd.Connection, Guid.NewGuid());
                using(DbDataReader reader = await ExecuteReaderSafeAsync(cmd, ct).ConfigureAwait(false))
                {
                    while(await ReadSafeAsync(reader, ct).ConfigureAwait(false))
                    {
                        ct.ThrowIfCancellationRequested();
                        callback(mapper.Map(
                            reader,
                            ctx.Options.MappingFailureMode,
                            adaptationContext));
                    }
                }

                return 0;
            }, ct, session, commandPolicy, logicalParameters).ConfigureAwait(false);
        }

        #endregion

#if NET6_0_OR_GREATER
        #region DataStreaming
 




        /// <inheritdoc/>
        public IAsyncEnumerable<T> StreamDto<
#if NET6_0_OR_GREATER
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)]
#endif
            T>(QueryBuilder builder, CancellationToken ct = default) where T : new()
        {
            return StreamDtoFromBuilder<T>(builder, null, ct);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The <see cref="DbDataReader"/> remains open for the entire enumeration,
        /// so the <paramref name="session"/> connection and transaction remain
        /// occupied while the consumer iterates. Avoid slow per-row I/O inside
        /// an open transaction; consume promptly or materialize the results.
        /// </remarks>
        public IAsyncEnumerable<T> StreamDto<
#if NET6_0_OR_GREATER
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)]
#endif
            T>(QueryBuilder builder, DbSession session, CancellationToken ct = default) where T : new()
        {
            return StreamDtoFromBuilder<T>(builder, session, ct);
        }

        private IAsyncEnumerable<T> StreamDtoFromBuilder<
#if NET6_0_OR_GREATER
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)]
#endif
            T>(QueryBuilder builder, DbSession? session, CancellationToken ct) where T : new()
        {
            if(builder == null) throw new ArgumentNullException(nameof(builder));
            ReaderDtoMapper.ValidateTargetType(typeof(T));

            QueryModel model = builder.Build();
            DatabaseQuery dbq = ctx.Translator.Translate(model);

            ctx.RaiseSqlGenerated(dbq.Sql);

            return StreamDtoCore<T>(dbq, session, ct);
        }

        private async IAsyncEnumerable<T> StreamDtoCore<T>(DatabaseQuery dbq, DbSession? session, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) where T : new()
        {
            DbConnection? conn = null;
            bool ownsConnection = false;
            DbCommand? cmd = null;
            DbDataReader? reader = null;
            var mapper = new ReaderDtoMapper.ResultMapper<T>();
            ReadTypeAdaptationContext? adaptationContext = null;
            StreamTerminalState terminal = new StreamTerminalState();

            try
            {
                try
                {
                    if(session != null)
                    {
                        conn = GetSessionConnection(session);
                    }
                    else
                    {
                        conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
                        ownsConnection = true;
                    }

                    cmd = conn.CreateCommand();
                    cmd.CommandText = dbq.Sql;
                    ApplyCommandPolicy(cmd, dbq.CommandPolicy);
                    if(session?.Transaction != null)
                        cmd.Transaction = session.Transaction;
                    Dictionary<string, object?>? effectiveParameters =
                        await PrepareLogicalParametersAsync(
                            cmd.Connection,
                            dbq.Parameters,
                            dbq.LogicalParameters,
                            session,
                            ct).ConfigureAwait(false);
                    ApplyParameters(cmd, effectiveParameters);
                    ctx.RaiseSqlDispatch(dbq.Sql);

                    reader = await ExecuteReaderSafeAsync(cmd, ct).ConfigureAwait(false);
                    adaptationContext =
                        CreateReadTypeAdaptationContext(cmd.Connection, Guid.NewGuid());
                }
                catch(OperationCanceledException ex)
                {
                    terminal.Cancel(ex);
                    throw;
                }
                catch(Exception ex)
                {
                    terminal.Fail(ex);
                    ctx.RaiseError(dbq.Sql, ex);
                    throw;
                }

                while(true)
                {
                    T item;
                    try
                    {
                        if(!await ReadSafeAsync(reader, ct).ConfigureAwait(false))
                            break;

                        ct.ThrowIfCancellationRequested();
                        item = mapper.Map(
                            reader,
                            ctx.Options.MappingFailureMode,
                            adaptationContext!);
                    }
                    catch(OperationCanceledException ex)
                    {
                        terminal.Cancel(ex);
                        throw;
                    }
                    catch(Exception ex)
                    {
                        terminal.Fail(ex);
                        ctx.RaiseError(dbq.Sql, ex);
                        throw;
                    }

                    yield return item;
                }

                terminal.Complete();
            }
            finally
            {
                FinishStreamLifetime(
                    dbq.Sql,
                    terminal,
                    reader,
                    cmd,
                    ownsConnection,
                    conn);
            }
        }

        private async IAsyncEnumerable<Dictionary<string, RecordItem>> StreamRawCore(DatabaseQuery dbq, DbSession? session, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            DbConnection? conn = null;
            bool ownsConnection = false;
            DbCommand? cmd = null;
            DbDataReader? reader = null;
            SchemaInfo? schema = null;
            StreamTerminalState terminal = new StreamTerminalState();

            try
            {
                try
                {
                    if(session != null)
                    {
                        conn = GetSessionConnection(session);
                    }
                    else
                    {
                        conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
                        ownsConnection = true;
                    }

                    cmd = conn.CreateCommand();
                    cmd.CommandText = dbq.Sql;
                    ApplyCommandPolicy(cmd, dbq.CommandPolicy);
                    if(session?.Transaction != null)
                        cmd.Transaction = session.Transaction;
                    Dictionary<string, object?>? effectiveParameters =
                        await PrepareLogicalParametersAsync(
                            cmd.Connection,
                            dbq.Parameters,
                            dbq.LogicalParameters,
                            session,
                            ct).ConfigureAwait(false);
                    ApplyParameters(cmd, effectiveParameters);
                    ctx.RaiseSqlDispatch(dbq.Sql);

                    reader = await ExecuteReaderSafeAsync(cmd, ct).ConfigureAwait(false);
                    schema = ExtractSchema(reader);
                }
                catch(OperationCanceledException ex)
                {
                    terminal.Cancel(ex);
                    throw;
                }
                catch(Exception ex)
                {
                    terminal.Fail(ex);
                    ctx.RaiseError(dbq.Sql, ex);
                    throw;
                }

                while(true)
                {
                    Dictionary<string, RecordItem> row;
                    try
                    {
                        if(!await ReadSafeAsync(reader, ct).ConfigureAwait(false))
                            break;

                        ct.ThrowIfCancellationRequested();
                        row = ReadRecordRow(reader, schema!);
                    }
                    catch(OperationCanceledException ex)
                    {
                        terminal.Cancel(ex);
                        throw;
                    }
                    catch(Exception ex)
                    {
                        terminal.Fail(ex);
                        ctx.RaiseError(dbq.Sql, ex);
                        throw;
                    }

                    yield return row;
                }

                terminal.Complete();
            }
            finally
            {
                FinishStreamLifetime(
                    dbq.Sql,
                    terminal,
                    reader,
                    cmd,
                    ownsConnection,
                    conn);
            }
        }


        #endregion DataStreaming
#endif
    }
}
