#nullable enable
using System;
using System.Collections.Generic;
using NekoLib.Data.Query;

namespace NekoLib.Data.Gateway
{
    /// <summary>Defines a fixed conjunction of trusted column comparisons.</summary>
    public class FilterTemplateBuilder<TRow>
    {
        internal QueryBuilder Builder { get; }
        internal Dictionary<string, Func<TRow, object?>> Assignments { get; } =
            new Dictionary<string, Func<TRow, object?>>(StringComparer.Ordinal);
        internal Dictionary<string, Func<TRow, object?>> Predicates { get; } =
            new Dictionary<string, Func<TRow, object?>>(StringComparer.Ordinal);

        internal FilterTemplateBuilder(QueryBuilder builder) => Builder = builder;

        /// <summary>Adds a required non-null equality comparison.</summary>
        public FilterTemplateBuilder<TRow> WhereEqual(
            string column, Func<TRow, object?> select, Action<LogicalParameterOptions>? configure = null)
        {
            if (select == null)
                throw new ArgumentNullException(nameof(select));
            string name = Builder.AddTemplateEquality(column, configure);
            Predicates.Add(name, select);
            return this;
        }

        /// <summary>Adds a fixed IS NULL predicate alongside a row-specific equality.</summary>
        public FilterTemplateBuilder<TRow> WhereNull(string column)
        {
            Builder.Where(column, QueryOperator.Equal, null);
            return this;
        }

        /// <summary>Adds a fixed IS NOT NULL predicate alongside a row-specific equality.</summary>
        public FilterTemplateBuilder<TRow> WhereNotNull(string column)
        {
            Builder.Where(column, QueryOperator.NotEqual, null);
            return this;
        }

        /// <summary>Sets the timeout for all commands using this template.</summary>
        public FilterTemplateBuilder<TRow> CommandTimeout(int seconds)
        {
            Builder.CommandTimeout(seconds);
            return this;
        }
    }

    /// <summary>Defines assignments before adding row filters.</summary>
    public sealed class UpdateTemplateBuilder<TRow> : FilterTemplateBuilder<TRow>
    {
        internal UpdateTemplateBuilder(string table) : base(new QueryBuilder().Update(table)) { }

        /// <summary>Sets a trusted column from the current row. The selected value can be null.</summary>
        public UpdateTemplateBuilder<TRow> Set(
            string column, Func<TRow, object?> select, Action<LogicalParameterOptions>? configure = null)
        {
            if (select == null)
                throw new ArgumentNullException(nameof(select));
            if (Assignments.ContainsKey(column))
                throw new ArgumentException("An UPDATE column can only appear once.", nameof(column));
            Builder.Set(column, null, configure);
            Assignments.Add(column, select);
            return this;
        }
    }

    public sealed partial class DatabaseGateway
    {
        /// <summary>Compiles an UPDATE with at least one assignment and one row-specific equality.</summary>
        public WriteTemplate<TRow> CompileUpdate<TRow>(
            string table, Action<UpdateTemplateBuilder<TRow>> configure)
        {
            ValidateTemplateRequest(table, configure);
            var map = new UpdateTemplateBuilder<TRow>(table);
            configure(map);
            return CompileFilteredWrite(map);
        }

        /// <summary>Compiles a DELETE with at least one row-specific equality.</summary>
        public WriteTemplate<TRow> CompileDelete<TRow>(
            string table, Action<FilterTemplateBuilder<TRow>> configure)
        {
            ValidateTemplateRequest(table, configure);
            var map = new FilterTemplateBuilder<TRow>(new QueryBuilder().DeleteFrom(table));
            configure(map);
            return CompileFilteredWrite(map);
        }

        private WriteTemplate<TRow> CompileFilteredWrite<TRow>(FilterTemplateBuilder<TRow> map)
        {
            if (map.Predicates.Count == 0)
                throw new InvalidOperationException("Filtered templates require a non-null equality per row.");
            return new WriteTemplate<TRow>(
                ctx.SessionAffinityToken, TranslateDml(map.Builder), map.Assignments, map.Predicates);
        }
    }
}
