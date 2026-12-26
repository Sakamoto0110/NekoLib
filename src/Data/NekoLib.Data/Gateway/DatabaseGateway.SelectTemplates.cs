#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Data.Query;
#if NET6_0_OR_GREATER
using System.Diagnostics.CodeAnalysis;
#endif

namespace NekoLib.Data.Gateway
{
    /// <summary>Defines a trusted fixed projection, ordered filters and optional row limit.</summary>
    public sealed class SelectTemplateBuilder<TArgs>
    {
        private readonly string _table;
        private FilterTemplateBuilder<TArgs>? _filters;
        internal FilterTemplateBuilder<TArgs> Filters =>
            _filters ?? throw new InvalidOperationException("Specify the SELECT columns first.");

        internal SelectTemplateBuilder(string table) => _table = table;

        /// <summary>Sets the trusted projection once, before adding filters or ordering.</summary>
        public SelectTemplateBuilder<TArgs> Select(params string[] columns)
        {
            if (_filters != null)
                throw new InvalidOperationException("The projection has already been specified.");
            if (columns == null || columns.Length == 0 || Array.Exists(columns, string.IsNullOrWhiteSpace))
                throw new ArgumentException("Specify at least one trusted projection.", nameof(columns));
            _filters = new FilterTemplateBuilder<TArgs>(new QueryBuilder().Select(columns).From(_table));
            return this;
        }

        /// <summary>Adds a non-null comparison bound separately on every read.</summary>
        public SelectTemplateBuilder<TArgs> WhereEqual(
            string column, Func<TArgs, object?> select, Action<LogicalParameterOptions>? configure = null)
        {
            Filters.WhereEqual(column, select, configure);
            return this;
        }

        /// <summary>Appends a fixed IS NULL predicate.</summary>
        public SelectTemplateBuilder<TArgs> WhereNull(string column)
        {
            Filters.WhereNull(column);
            return this;
        }

        /// <summary>Appends a fixed IS NOT NULL predicate.</summary>
        public SelectTemplateBuilder<TArgs> WhereNotNull(string column)
        {
            Filters.WhereNotNull(column);
            return this;
        }

        /// <summary>Appends trusted ordering expressions.</summary>
        public SelectTemplateBuilder<TArgs> OrderBy(params string[] columns)
        {
            if (columns == null || columns.Length == 0 || Array.Exists(columns, string.IsNullOrWhiteSpace))
                throw new ArgumentException("Specify at least one trusted ordering expression.", nameof(columns));
            Filters.Builder.OrderBy(columns);
            return this;
        }

        /// <summary>Sets a fixed row limit for the translator.</summary>
        public SelectTemplateBuilder<TArgs> Top(int count)
        {
            Filters.Builder.Top(count);
            return this;
        }

        /// <summary>Overrides the command timeout for this query.</summary>
        public SelectTemplateBuilder<TArgs> CommandTimeout(int seconds)
        {
            Filters.CommandTimeout(seconds);
            return this;
        }
    }

    /// <summary>Reuses translated SELECT text and parameter metadata within one context.</summary>
    public sealed class SelectTemplate<TArgs>
    {
        private readonly DatabaseGateway _gateway;
        private readonly QueryExecutionContext _context;
        private readonly TemplatePlan<TArgs> _plan;

        internal SelectTemplate(DatabaseGateway gateway, QueryExecutionContext context, TemplatePlan<TArgs> plan)
        {
            _gateway = gateway;
            _context = context;
            _plan = plan;
        }

        private Dictionary<string, object?> Bind(TArgs args, DbSession? session, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            _context.ThrowIfDisposed();
            session?.ValidateFor(_plan.Affinity);
            var values = _plan.Bind(args, ct);
            ct.ThrowIfCancellationRequested();
            return values;
        }

        /// <summary>Reads fresh rows using the gateway's standard RecordItem representation.</summary>
        public async Task<List<Dictionary<string, RecordItem>>> GetRaw(
            TArgs args, DbSession? session = null, CancellationToken ct = default)
            => await _gateway.GetRawCore(_plan.Sql, Bind(args, session, ct), session, ct,
                _plan.Policy, _plan.Slots, _plan).ConfigureAwait(false);

        /// <summary>Reads fresh rows through the gateway's existing typed result mapper.</summary>
        public async Task<List<T>> GetDto<
#if NET6_0_OR_GREATER
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)]
#endif
            T>(TArgs args, DbSession? session = null, CancellationToken ct = default) where T : new()
            => await _gateway.GetDtoFromSql<T>(_plan.Sql, Bind(args, session, ct), ct, session,
                _plan.Policy, _plan.Slots, _plan).ConfigureAwait(false);
    }

    public sealed partial class DatabaseGateway
    {
        /// <summary>Compiles the fixed query shape once. Values and results are specific to each read.</summary>
        /// <remarks>Use trusted identifiers and projections. Limit template lifetime to the gateway context.</remarks>
        public SelectTemplate<TArgs> CompileSelect<TArgs>(
            string table, Action<SelectTemplateBuilder<TArgs>> configure)
        {
            ctx.ThrowIfDisposed();
            ValidateTemplateRequest(table, configure);
            var map = new SelectTemplateBuilder<TArgs>(table);
            configure(map);
            var filters = map.Filters;
            DatabaseQuery query = ctx.Translator.Translate(filters.Builder.Build());
            ctx.RaiseSqlGenerated(query.Sql);
            var plan = new TemplatePlan<TArgs>(
                ctx.SessionAffinityToken, query, filters.Assignments, filters.Predicates);
            return new SelectTemplate<TArgs>(this, ctx, plan);
        }
    }
}
