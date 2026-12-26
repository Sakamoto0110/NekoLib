#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Data.Query;

namespace NekoLib.Data.Gateway
{
    /// <summary>Defines the ordered columns of one reusable INSERT.</summary>
    public sealed class InsertTemplateBuilder<TRow>
    {
        internal QueryBuilder Builder { get; }
        internal Dictionary<string, Func<TRow, object?>> Selectors { get; } =
            new Dictionary<string, Func<TRow, object?>>(StringComparer.Ordinal);

        internal InsertTemplateBuilder(string table)
        {
            Builder = new QueryBuilder().InsertInto(table);
        }

        /// <summary>Adds a trusted column and a selector evaluated once for each row.</summary>
        public InsertTemplateBuilder<TRow> Value(
            string column,
            Func<TRow, object?> select,
            Action<LogicalParameterOptions>? configure = null)
        {
            if (select == null)
                throw new ArgumentNullException(nameof(select));
            if (Selectors.ContainsKey(column))
                throw new ArgumentException("An INSERT column can only appear once.", nameof(column));

            // The empty slot carries the declared rules, with no sample row or inferred type.
            Builder.Value(column, null, configure);
            Selectors.Add(column, select);
            return this;
        }

        /// <summary>Sets the command timeout shared by this template's rows.</summary>
        public InsertTemplateBuilder<TRow> CommandTimeout(int seconds)
        {
            Builder.CommandTimeout(seconds);
            return this;
        }
    }

    /// <summary>Translated INSERT text and binding instructions for one gateway context.</summary>
    public sealed class InsertTemplate<TRow> : WriteTemplate<TRow>
    {
        internal InsertTemplate(object affinity, DatabaseQuery query, InsertTemplateBuilder<TRow> map)
            : base(affinity, query, map.Selectors, null) { }
    }

    /// <summary>One fixed write shape compiled by a query execution context.</summary>
    public class WriteTemplate<TRow>
    {
        internal TemplatePlan<TRow> Plan { get; }

        internal WriteTemplate(
            object affinity, DatabaseQuery query,
            Dictionary<string, Func<TRow, object?>> assignments,
            Dictionary<string, Func<TRow, object?>>? predicates)
        {
            Plan = new TemplatePlan<TRow>(affinity, query, assignments, predicates);
        }
    }

    internal interface ITemplateValidation
    {
        void ValidateComparisons(Dictionary<string, object?> values);
    }

    // A SELECT shares binding metadata with writes but cannot enter a batch of writes.
    internal sealed class TemplatePlan<TRow> : ITemplateValidation
    {
        internal object Affinity { get; }
        internal string Sql { get; }
        internal DbCommandPolicy Policy { get; }
        internal IReadOnlyList<LogicalParameter> Slots { get; }
        private readonly Func<TRow, object?>[] _selectors;

        private readonly bool[]? _predicates;

        internal TemplatePlan(
            object affinity, DatabaseQuery query,
            Dictionary<string, Func<TRow, object?>> assignments,
            Dictionary<string, Func<TRow, object?>>? predicates)
        {
            Affinity = affinity;
            Sql = query.Sql;
            Policy = query.CommandPolicy.Copy();
            Slots = query.LogicalParameters;
            _selectors = new Func<TRow, object?>[Slots.Count];
            if (predicates != null)
                _predicates = new bool[Slots.Count];

            // Predicate slots are identified by parameter name. SET and WHERE
            // can use the same column and appear in different SQL/binding orders.
            for (int i = 0; i < Slots.Count; i++)
            {
                var slot = Slots[i];
                if (predicates != null && predicates.TryGetValue(slot.Name, out var select))
                {
                    _selectors[i] = select;
                    _predicates![i] = true;
                }
                else
                    _selectors[i] = assignments[slot.Column!];
            }
        }

        private static void RequireComparisonValue(object? value)
        {
            if (value is DbParameterSpec spec)
                value = spec.Value;
            if (value == null || value is DBNull || value is System.Data.SqlTypes.INullable { IsNull: true })
                throw new ArgumentException("An equality selector must supply a non-null value.", nameof(value));
        }

        public void ValidateComparisons(Dictionary<string, object?> values)
        {
            if (_predicates == null)
                return;
            for (int i = 0; i < Slots.Count; i++)
                if (_predicates[i])
                    RequireComparisonValue(values[Slots[i].Name]);
        }

        internal Dictionary<string, object?> Bind(TRow row, CancellationToken ct)
        {
            var values = new Dictionary<string, object?>(Slots.Count, StringComparer.Ordinal);
            for (int i = 0; i < Slots.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                LogicalParameter slot = Slots[i];
                object? value = _selectors[i](row);
                if (_predicates != null && _predicates[i])
                    RequireComparisonValue(value);
                if (slot.PromotionRule != null && value != null &&
                    !slot.PromotionRule.SourceType.IsInstanceOfType(value))
                {
                    throw new ArgumentException(
                        "The promotion rule source type does not match the supplied value.", nameof(value));
                }
                values.Add(slot.Name, value);
            }
            return values;
        }
    }

    public sealed partial class DatabaseGateway
    {
        /// <summary>Translates one fixed INSERT shape with the built-in translator.</summary>
        /// <remarks>
        /// Use trusted table and column names. Keep selectors free of side effects.
        /// Each execution reads the current rows. Keep selected values stable during execution.
        /// </remarks>
        public InsertTemplate<TRow> CompileInsert<TRow>(
            string table, Action<InsertTemplateBuilder<TRow>> configure)
        {
            ValidateTemplateRequest(table, configure);
            var map = new InsertTemplateBuilder<TRow>(table);
            configure(map);
            return new InsertTemplate<TRow>(ctx.SessionAffinityToken, TranslateDml(map.Builder), map);
        }

        private void ValidateTemplateRequest(string table, Delegate configure)
        {
            if (table == null)
                throw new ArgumentNullException(nameof(table));
            if (string.IsNullOrWhiteSpace(table))
                throw new ArgumentException("A table is required.", nameof(table));
            if (configure == null)
                throw new ArgumentNullException(nameof(configure));
            if (ctx.Translator is not (SqlServerQueryTranslator or SqliteQueryTranslator or AccessQueryTranslator))
                throw new NotSupportedException("Use ordinary builders for custom or value-dependent translators.");
        }

        /// <summary>Evaluates each row and then executes the batch in one transaction.</summary>
        /// <remarks>
        /// Keep the rows and their selected values stable until execution completes.
        /// The template belongs to the context that compiled it. An active transaction
        /// remains caller-owned. A gateway-owned transaction rolls back on failure.
        /// </remarks>
        public Task<int> ExecuteBatchAsync<TRow>(
            InsertTemplate<TRow> template,
            IReadOnlyList<TRow> rows,
            DbBatchMode mode = DbBatchMode.Portable,
            DbSession? session = null,
            CancellationToken ct = default)
            => ExecuteBatchAsync((WriteTemplate<TRow>)template, rows, mode, session, ct);

        /// <summary>Binds every row and validates its predicates before the first write.</summary>
        public async Task<int> ExecuteBatchAsync<TRow>(
            WriteTemplate<TRow> template,
            IReadOnlyList<TRow> rows,
            DbBatchMode mode = DbBatchMode.Portable,
            DbSession? session = null,
            CancellationToken ct = default)
        {
            if (template == null)
                throw new ArgumentNullException(nameof(template));
            var plan = template.Plan;
            if (!ReferenceEquals(plan.Affinity, ctx.SessionAffinityToken))
                throw new InvalidOperationException("The template belongs to another gateway context.");
            if (rows == null)
                throw new ArgumentNullException(nameof(rows));
            ValidateBatchRequest(rows, mode, session, ct);
            int count = rows.Count;
            if (count == 0)
                return 0;

            using DbSession? owned = session == null ? await OpenSessionAsync(ct).ConfigureAwait(false) : null;
            DbSession active = session ?? owned!;
            var statements = new DbBatchStatement[count];
            for (int i = 0; i < statements.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var values = plan.Bind(rows[i], ct);
                    var prepared = await PrepareLogicalParametersAsync(
                        active.Connection, values, plan.Slots, active, ct, ownsValues: true).ConfigureAwait(false);
                    ValidateBatchParameters(prepared);
                    plan.ValidateComparisons(prepared!);
                    statements[i] = new DbBatchStatement(plan.Sql, prepared, plan.Policy);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    ctx.RaiseError(plan.Sql, error);
                    throw;
                }
            }
            return await ExecuteTransactionalBatchAsync(statements, mode, active, ct).ConfigureAwait(false);
        }
    }
}
