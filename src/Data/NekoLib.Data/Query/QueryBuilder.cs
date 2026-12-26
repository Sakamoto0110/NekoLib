#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
namespace NekoLib.Data.Query 
{
    /// <summary>
    /// Builds provider-neutral SELECT, INSERT, UPDATE, and DELETE statements and
    /// produces a <see cref="QueryModel"/> for an <see cref="IDbQueryTranslator"/>.
    /// </summary>
    /// <remarks>
    /// Only values supplied through supported condition placeholders or value
    /// collections are parameterized. Table names, column names, projections,
    /// joins, grouping, ordering, and raw condition text are trusted SQL
    /// fragments. Applications must not pass untrusted input to those fragments.
    /// </remarks>
    public sealed class QueryBuilder
    {
        internal enum QueryType
        {
            Undefined,
            Select,
            Insert,
            Update,
            Delete
        }

        internal bool IsWrite => _queryType is QueryType.Insert or QueryType.Update or QueryType.Delete;

        private QueryType _queryType;
        private string? _table;

        private List<string>? _columns;
        private List<string> ColumnsList => _columns ??= new List<string>();
        private List<string>? _conditions;
        private List<string> Conditions => _conditions ??= new List<string>();

        /// <summary>
        /// Positions in <see cref="_conditions"/> that carry a subquery. Kept so the
        /// WHERE clause can put them first - see <see cref="OrderedConditions"/>.
        /// </summary>
        private HashSet<int>? _subQueryConditions;
        private HashSet<int> SubQueryConditions => _subQueryConditions ??= new HashSet<int>();
        private List<string>? _groupByColumns;
        private List<string> GroupByColumns => _groupByColumns ??= new List<string>();
        private List<string>? _orderByColumns;
        private List<string> OrderByColumns => _orderByColumns ??= new List<string>();
        private List<string>? _joins;
        private List<string> Joins => _joins ??= new List<string>();

        private Dictionary<string, PendingLogicalValue>? _insertValues;
        private Dictionary<string, PendingLogicalValue> InsertValues => _insertValues ??= new Dictionary<string, PendingLogicalValue>();
        private Dictionary<string, PendingLogicalValue>? _updateValues;
        private Dictionary<string, PendingLogicalValue> UpdateValues => _updateValues ??= new Dictionary<string, PendingLogicalValue>();

        private Dictionary<string, object?>? _parameters;
        private Dictionary<string, object?> ParametersMap => _parameters ??= new Dictionary<string, object?>();
        private Dictionary<string, LogicalParameter>? _logicalParameters;
        private Dictionary<string, LogicalParameter> LogicalParameters => _logicalParameters ??= new Dictionary<string, LogicalParameter>();
        private int _paramIndex;

        /// <summary>
        /// Gets the values parameterized by the current statement.
        /// </summary>
        public IReadOnlyDictionary<string, object?> Parameters
        {
            get => ParametersMap;
        }

        private int? _top;
        private int? _commandTimeoutSeconds;

        private bool _isDistinctSelect;
        private string? _countColumn;
        private bool _isDistinctCount;
        private bool _allowAllRowsUpdate;
        private bool _allowAllRowsDelete;

        private void StartStatement(QueryType queryType)
        {
            _queryType = queryType;
            _table = null;
            _columns?.Clear();
            _conditions?.Clear();
            _subQueryConditions?.Clear();
            _groupByColumns?.Clear();
            _orderByColumns?.Clear();
            _joins?.Clear();
            _insertValues?.Clear();
            _updateValues?.Clear();
            _parameters?.Clear();
            _logicalParameters?.Clear();
            _paramIndex = 0;
            _top = null;
            _commandTimeoutSeconds = null;
            _isDistinctSelect = false;
            _countColumn = null;
            _isDistinctCount = false;
            _allowAllRowsUpdate = false;
            _allowAllRowsDelete = false;
        }

        private void RequireQueryType(QueryType queryType, string operation)
        {
            if (_queryType != queryType)
            {
                throw new InvalidOperationException(
                    operation + " is not valid for the current query state.");
            }
        }

        private void RequirePredicateQuery(string operation)
        {
            if (_queryType != QueryType.Select &&
                _queryType != QueryType.Update &&
                _queryType != QueryType.Delete)
            {
                throw new InvalidOperationException(
                    operation + " requires an active SELECT, UPDATE, or DELETE statement.");
            }
        }

        private string NewParamName()
        {
            _paramIndex++;
            return "@p" + _paramIndex;
        }

        private static string NewParamName(ref int paramIndex)
        {
            paramIndex++;
            return "@p" + paramIndex;
        }

        #region TOP

        /// <summary>
        /// Overrides the context command timeout for the current statement.
        /// </summary>
        public QueryBuilder CommandTimeout(int seconds)
        {
            if (_queryType == QueryType.Undefined)
                throw new InvalidOperationException("CommandTimeout requires an active statement.");
            if (seconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(seconds), "Command timeout must be greater than zero.");

            _commandTimeoutSeconds = seconds;
            return this;
        }

        /// <summary>
        /// Sets the provider-neutral row limit for the current SELECT statement.
        /// </summary>
        public QueryBuilder Top(int N)
        {
            RequireQueryType(QueryType.Select, nameof(Top));
            if (N <= 0)
                throw new ArgumentOutOfRangeException(nameof(N), "TOP must be greater than zero.");

            _top = N;
            return this;
        }

        #endregion

        #region SELECT / DISTINCT / COUNT

        /// <summary>
        /// Starts a SELECT statement with trusted projection fragments.
        /// </summary>
        public QueryBuilder Select(params string[] Columns)
        {
            StartStatement(QueryType.Select);
            if (Columns != null && Columns.Length > 0)
                ColumnsList.AddRange(Columns);
            return this;
        }

        /// <summary>
        /// Starts a DISTINCT SELECT statement with trusted projection fragments.
        /// </summary>
        public QueryBuilder SelectDistinct(params string[] Columns)
        {
            StartStatement(QueryType.Select);
            _isDistinctSelect = true;
            if (Columns != null && Columns.Length > 0)
                ColumnsList.AddRange(Columns);
            return this;
        }

        /// <summary>
        /// Applies DISTINCT to the active SELECT projection.
        /// </summary>
        public QueryBuilder Distinct()
        {
            RequireQueryType(QueryType.Select, nameof(Distinct));
            if (_countColumn != null)
            {
                throw new InvalidOperationException(
                    "Distinct cannot modify a COUNT projection. Use DistinctCount instead.");
            }

            _isDistinctSelect = true;
            return this;
        }

        /// <summary>
        /// Starts a COUNT(*) SELECT statement.
        /// </summary>
        public QueryBuilder Count()
        {
            StartStatement(QueryType.Select);
            _countColumn = "*";
            _isDistinctCount = false;
            return this;
        }

        /// <summary>
        /// Starts a COUNT SELECT statement for a trusted column fragment.
        /// </summary>
        public QueryBuilder Count(string Column)
        {
            StartStatement(QueryType.Select);
            _countColumn = Column;
            _isDistinctCount = false;
            return this;
        }

        /// <summary>
        /// Starts a COUNT(DISTINCT ...) SELECT statement for a trusted column fragment.
        /// </summary>
        public QueryBuilder DistinctCount(string Column)
        {
            StartStatement(QueryType.Select);
            _countColumn = Column;
            _isDistinctCount = true;
            return this;
        }

        #endregion

        #region FROM / JOIN

        /// <summary>
        /// Sets the trusted table or table-expression fragment for a SELECT statement.
        /// </summary>
        public QueryBuilder From(string Table)
        {
            RequireQueryType(QueryType.Select, nameof(From));
            _table = Table;
            return this;
        }

        /// <summary>
        /// Adds a structured equality join using trusted table and column fragments.
        /// </summary>
        public QueryBuilder JoinOn(
            string Table,
            string LeftColumn,
            string RightColumn,
            QueryJoinType Type = QueryJoinType.Inner)
        {
            return JoinOn(Table, LeftColumn, QueryOperator.Equal, RightColumn, Type);
        }

        /// <summary>
        /// Adds a structured join using trusted table and column fragments.
        /// </summary>
        public QueryBuilder JoinOn(
            string Table,
            string LeftColumn,
            QueryOperator Operator,
            string RightColumn,
            QueryJoinType Type = QueryJoinType.Inner)
        {
            RequireQueryType(QueryType.Select, nameof(JoinOn));
            RequireFragment(Table, nameof(Table), "A join requires a table fragment.");
            RequireFragment(LeftColumn, nameof(LeftColumn), "A join requires a left column fragment.");
            RequireFragment(RightColumn, nameof(RightColumn), "A join requires a right column fragment.");

            return AddTrustedJoin(
                Table,
                LeftColumn + " " + GetSqlOperator(Operator) + " " + RightColumn,
                GetSqlJoinType(Type));
        }

        /// <summary>
        /// Adds a join from an explicitly trusted ON-expression.
        /// </summary>
        /// <remarks>
        /// The table and ON-expression are emitted as SQL fragments. Do not pass
        /// untrusted input to this method.
        /// </remarks>
        public QueryBuilder JoinTrusted(
            string Table,
            string OnExpression,
            QueryJoinType Type = QueryJoinType.Inner)
        {
            RequireQueryType(QueryType.Select, nameof(JoinTrusted));
            RequireFragment(Table, nameof(Table), "A join requires a table fragment.");
            RequireFragment(OnExpression, nameof(OnExpression), "A trusted join requires an ON-expression.");
            return AddTrustedJoin(Table, OnExpression, GetSqlJoinType(Type));
        }

        private QueryBuilder AddTrustedJoin(string table, string onExpression, string type)
        {
            Joins.Add(type + " JOIN " + table + " ON " + onExpression);
            return this;
        }

        #endregion

        #region WHERE

        /// <summary>
        /// Adds a structured predicate for a trusted column fragment and a
        /// parameterized value.
        /// </summary>
        /// <remarks>
        /// Equality and inequality comparisons against <see langword="null"/>
        /// emit <c>IS NULL</c> and <c>IS NOT NULL</c>, respectively. Other null
        /// comparisons are rejected.
        /// </remarks>
        public QueryBuilder Where(string Column, QueryOperator Operator, object? Value)
        {
            return Where(Column, Operator, Value, null);
        }

        /// <summary>
        /// Adds a structured predicate and neutral adaptation intent for its
        /// logical parameter.
        /// </summary>
        public QueryBuilder Where(
            string Column,
            QueryOperator Operator,
            object? Value,
            Action<LogicalParameterOptions>? Configure)
        {
            RequirePredicateQuery(nameof(Where));
            RequireFragment(Column, nameof(Column), "A structured predicate requires a column fragment.");
            string sqlOperator = GetSqlOperator(Operator);

            if (Value == null)
            {
                if (Operator == QueryOperator.Equal)
                {
                    Conditions.Add(Column + " IS NULL");
                    return this;
                }

                if (Operator == QueryOperator.NotEqual)
                {
                    Conditions.Add(Column + " IS NOT NULL");
                    return this;
                }

                throw new ArgumentException(
                    "Only Equal and NotEqual can compare a structured predicate with null.",
                    nameof(Value));
            }

            AddComparison(Column, sqlOperator, Value, Configure);
            return this;
        }

        // Reserve a parameter with no sample value. A regular Where(column, Equal, null)
        // would generate IS NULL and would not allocate a parameter.
        internal string AddTemplateEquality(string column, Action<LogicalParameterOptions>? configure)
        {
            RequirePredicateQuery(nameof(AddTemplateEquality));
            RequireFragment(column, nameof(column), "A structured predicate requires a column fragment.");
            return AddComparison(column, "=", null, configure);
        }

        private string AddComparison(
            string column, string sqlOperator, object? value, Action<LogicalParameterOptions>? configure)
        {
            string parameterName = NewParamName();
            AddLogicalParameter(parameterName, value, _table, column, configure);
            Conditions.Add(column + " " + sqlOperator + " " + parameterName);
            return parameterName;
        }

        /// <summary>
        /// Adds an explicitly trusted condition template and parameterizes only
        /// canonical <c>@p1</c>, <c>@p2</c>, ... placeholders outside literals
        /// and comments.
        /// </summary>
        /// <remarks>
        /// The condition is emitted as a SQL fragment. Do not pass untrusted input
        /// to the condition template.
        /// </remarks>
        public QueryBuilder WhereTrusted(string Condition, params object[] Values)
        {
            RequirePredicateQuery(nameof(WhereTrusted));
            object[] conditionValues = Values ?? Array.Empty<object>();
            int valueCount = conditionValues.Length;
            if (string.IsNullOrWhiteSpace(Condition))
            {
                if (valueCount != 0)
                    throw new ArgumentException("Condition values were supplied without a condition template.", nameof(Values));
                return this;
            }

            IReadOnlyList<SqlParameterToken> tokens = SqlParameterTokenizer.Tokenize(Condition);
            ValidateConditionTemplate(tokens, valueCount, nameof(Values));

            Dictionary<int, string> replacements = new Dictionary<int, string>();
            for (int index = 1; index <= valueCount; index++)
            {
                string parameterName = NewParamName();
                replacements[index] = parameterName;
                AddLogicalParameter(
                    parameterName,
                    conditionValues[index - 1],
                    _table,
                    null,
                    null);
            }

            Conditions.Add(RewriteParameterTokens(
                Condition,
                tokens,
                token => replacements[token.Index]));

            return this;
        }

        private static void ValidateConditionTemplate(
            IReadOnlyList<SqlParameterToken> tokens,
            int valueCount,
            string valuesParameterName)
        {
            HashSet<int> indexes = new HashSet<int>();
            for (int i = 0; i < tokens.Count; i++)
            {
                SqlParameterToken token = tokens[i];
                string canonicalName = "@p" + token.Index.ToString(CultureInfo.InvariantCulture);
                if (token.Index < 1 ||
                    !string.Equals(token.Name, canonicalName, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException(
                        "Condition placeholders must use the canonical @p1, @p2, ... grammar.",
                        valuesParameterName);
                }

                indexes.Add(token.Index);
            }

            if (indexes.Count != valueCount)
            {
                throw new ArgumentException(
                    "Condition placeholder count must exactly match the supplied value count.",
                    valuesParameterName);
            }

            for (int index = 1; index <= valueCount; index++)
            {
                if (!indexes.Contains(index))
                {
                    throw new ArgumentException(
                        "Condition placeholders must be contiguous and start at @p1.",
                        valuesParameterName);
                }
            }
        }

        /// <summary>
        /// Adds an IN predicate for a trusted column fragment and parameterized values.
        /// </summary>
        public QueryBuilder WhereIn(string Column, IEnumerable<object> Values)
        {
            return AddCollectionCondition(Column, Values, negated: false);
        }

        /// <summary>
        /// Adds a NOT IN predicate for a trusted column fragment and parameterized values.
        /// </summary>
        public QueryBuilder WhereNotIn(string Column, IEnumerable<object> Values)
        {
            return AddCollectionCondition(Column, Values, negated: true);
        }

        private QueryBuilder AddCollectionCondition(
            string column,
            IEnumerable<object> values,
            bool negated)
        {
            RequirePredicateQuery(negated ? nameof(WhereNotIn) : nameof(WhereIn));
            if (column == null)
                throw new ArgumentNullException(nameof(column));
            if (string.IsNullOrWhiteSpace(column))
                throw new ArgumentException("A collection predicate requires a column name.", nameof(column));
            if (values == null)
                throw new ArgumentNullException(nameof(values));

            List<object> list = new List<object>(values);
            if (list.Count == 0)
            {
                Conditions.Add(negated ? "1 = 1" : "1 = 0");
                return this;
            }

            List<string> prmNames = new List<string>();

            foreach (object value in list)
            {
                string paramName = NewParamName();
                prmNames.Add(paramName);
                AddLogicalParameter(paramName, value, _table, column, null);
            }

            string keyword = negated ? " NOT IN (" : " IN (";
            Conditions.Add(column + keyword + string.Join(", ", prmNames) + ")");
            return this;
        }

        /// <summary>
        /// Adds a BETWEEN predicate for a trusted column fragment and parameterized values.
        /// </summary>
        public QueryBuilder WhereBetween(string Column, object Start, object End)
        {
            RequirePredicateQuery(nameof(WhereBetween));
            string p1 = NewParamName();
            string p2 = NewParamName();

            AddLogicalParameter(p1, Start, _table, Column, null);
            AddLogicalParameter(p2, End, _table, Column, null);

            Conditions.Add(Column + " BETWEEN " + p1 + " AND " + p2);
            return this;
        }

        /// <summary>
        /// Adds a LIKE predicate for a trusted column fragment and a parameterized pattern.
        /// </summary>
        public QueryBuilder WhereLike(string Column, string Pattern)
        {
            RequirePredicateQuery(nameof(WhereLike));
            string p = NewParamName();
            AddLogicalParameter(p, Pattern, _table, Column, null);
            Conditions.Add(Column + " LIKE " + p);
            return this;
        }

        /// <summary>Adds an <c>EXISTS</c> predicate from a built SELECT subquery.</summary>
        /// <param name="SubQuery">The provider-neutral SELECT subquery.</param>
        /// <returns>This builder.</returns>
        public QueryBuilder WhereExists(QueryBuilder SubQuery)
        {
            RequirePredicateQuery(nameof(WhereExists));
            if (SubQuery == null) return this;

            AddSubQueryCondition("EXISTS", SubQuery);
            return this;
        }

        /// <summary>Adds a <c>NOT EXISTS</c> predicate from a built SELECT subquery.</summary>
        /// <param name="SubQuery">The provider-neutral SELECT subquery.</param>
        /// <returns>This builder.</returns>
        public QueryBuilder WhereNotExists(QueryBuilder SubQuery)
        {
            RequirePredicateQuery(nameof(WhereNotExists));
            if (SubQuery == null) return this;

            AddSubQueryCondition("NOT EXISTS", SubQuery);
            return this;
        }

        private void AddSubQueryCondition(string keyword, QueryBuilder subQuery)
        {
            QueryModel model = subQuery.Build();
            if (model.Top.HasValue)
            {
                throw new NotSupportedException(
                    "TOP/LIMIT inside a subquery is not supported until nested query models are translated recursively.");
            }

            string sql = model.Sql;

            foreach (LogicalParameter parameter in model.LogicalParameters)
            {
                string newName = NewParamName();
                sql = ReplaceParameterName(sql, parameter.Name, newName);
                LogicalParameter renamed = parameter.WithName(newName);
                ParametersMap[newName] = renamed.Value;
                LogicalParameters[newName] = renamed;
            }

            SubQueryConditions.Add(Conditions.Count);
            Conditions.Add(keyword + " (" + sql + ")");
        }

        /// <summary>
        /// The WHERE conditions with any subquery predicate placed first.
        /// <para/>
        /// Ordering here is not cosmetic; on a positional provider it decides whether
        /// the query is answered correctly. Placeholders are rewritten to <c>?</c> and
        /// bound in the order they appear in the text, but the ACE/Jet engine consumes
        /// them with the subquery's first regardless of where it sits in the clause. A
        /// predicate written before an <c>EXISTS</c> therefore receives the subquery's
        /// value and vice versa.
        /// <para/>
        /// Measured against a real database: with an integer predicate before an
        /// <c>EXISTS</c> carrying a string, Access answered <i>Data type mismatch in
        /// criteria expression</i>. With two compatible predicates it silently returned
        /// zero rows where the correct answer was six — the same builder returning the
        /// right answer on SQLite. Emitting the subquery first makes the text order and
        /// the consumption order agree, and both engines then return the same rows.
        /// <para/>
        /// Predicates combine with AND, so reordering them cannot change the result;
        /// queries without a subquery keep their original order and their original SQL.
        /// <para/>
        /// Verified for a single subquery. Where two or more carry parameters, the
        /// relative order among them is authoring order and has not been measured.
        /// </summary>
        private List<string> OrderedConditions()
        {
            if (SubQueryConditions.Count == 0)
                return Conditions;

            List<string> ordered = new List<string>(Conditions.Count);

            for (int index = 0; index < Conditions.Count; index++)
                if (SubQueryConditions.Contains(index))
                    ordered.Add(Conditions[index]);

            for (int index = 0; index < Conditions.Count; index++)
                if (!SubQueryConditions.Contains(index))
                    ordered.Add(Conditions[index]);

            return ordered;
        }

        private static string ReplaceParameterName(string sql, string oldName, string newName)
        {
            IReadOnlyList<SqlParameterToken> tokens = SqlParameterTokenizer.Tokenize(sql);
            return RewriteParameterTokens(
                sql,
                tokens,
                token => string.Equals(token.Name, oldName, StringComparison.OrdinalIgnoreCase)
                    ? newName
                    : token.Name);
        }

        private static string RewriteParameterTokens(
            string sql,
            IReadOnlyList<SqlParameterToken> tokens,
            Func<SqlParameterToken, string> replacement)
        {
            if (tokens.Count == 0)
                return sql;

            StringBuilder builder = new StringBuilder(sql.Length);
            int position = 0;
            for (int i = 0; i < tokens.Count; i++)
            {
                SqlParameterToken token = tokens[i];
                builder.Append(sql, position, token.Start - position);
                builder.Append(replacement(token));
                position = token.Start + token.Length;
            }

            builder.Append(sql, position, sql.Length - position);
            return builder.ToString();
        }

        #endregion

        #region GROUP BY / ORDER BY

        /// <summary>
        /// Adds trusted GROUP BY fragments to the active SELECT statement.
        /// </summary>
        public QueryBuilder GroupBy(params string[] Columns)
        {
            RequireQueryType(QueryType.Select, nameof(GroupBy));
            if (Columns != null && Columns.Length > 0)
                GroupByColumns.AddRange(Columns);
            return this;
        }

        /// <summary>
        /// Adds trusted ORDER BY fragments to the active SELECT statement.
        /// </summary>
        public QueryBuilder OrderBy(params string[] Columns)
        {
            RequireQueryType(QueryType.Select, nameof(OrderBy));
            if (Columns != null && Columns.Length > 0)
                OrderByColumns.AddRange(Columns);
            return this;
        }

        #endregion

        #region INSERT / UPDATE / DELETE

        /// <summary>
        /// Starts an INSERT statement for a trusted table fragment.
        /// </summary>
        public QueryBuilder InsertInto(string Table)
        {
            StartStatement(QueryType.Insert);
            _table = Table;
            return this;
        }

        /// <summary>
        /// Adds a trusted column and parameterized value to the active INSERT statement.
        /// </summary>
        public QueryBuilder Value(string Column, object? Value)
        {
            return this.Value(Column, Value, null);
        }

        /// <summary>
        /// Adds an INSERT value and neutral adaptation intent for its logical
        /// parameter.
        /// </summary>
        public QueryBuilder Value(
            string Column,
            object? Value,
            Action<LogicalParameterOptions>? Configure)
        {
            RequireQueryType(QueryType.Insert, nameof(Value));
            RequireFragment(Column, nameof(Column), "An INSERT value requires a column fragment.");
            InsertValues[Column] = new PendingLogicalValue(
                Value,
                CreateLogicalParameterOptions(Value, Configure));
            return this;
        }

        /// <summary>
        /// Starts an UPDATE statement for a trusted table fragment.
        /// </summary>
        public QueryBuilder Update(string Table)
        {
            StartStatement(QueryType.Update);
            _table = Table;
            return this;
        }

        /// <summary>
        /// Adds a trusted column and parameterized value to the active UPDATE statement.
        /// </summary>
        public QueryBuilder Set(string Column, object? Value)
        {
            return Set(Column, Value, null);
        }

        /// <summary>
        /// Adds an UPDATE assignment and neutral adaptation intent for its
        /// logical parameter.
        /// </summary>
        public QueryBuilder Set(
            string Column,
            object? Value,
            Action<LogicalParameterOptions>? Configure)
        {
            RequireQueryType(QueryType.Update, nameof(Set));
            RequireFragment(Column, nameof(Column), "An UPDATE assignment requires a column fragment.");
            UpdateValues[Column] = new PendingLogicalValue(
                Value,
                CreateLogicalParameterOptions(Value, Configure));
            return this;
        }

        /// <summary>
        /// Starts a DELETE statement for a trusted table name.
        /// </summary>
        /// <remarks>
        /// DELETE is fail-closed: <see cref="Build"/> requires at least one
        /// predicate unless <see cref="AllowAllRowsDelete"/> is called explicitly.
        /// </remarks>
        public QueryBuilder DeleteFrom(string Table)
        {
            StartStatement(QueryType.Delete);
            _table = Table;
            return this;
        }

        /// <summary>
        /// Explicitly allows the current UPDATE statement to affect every row.
        /// </summary>
        /// <remarks>
        /// This opt-in applies only to the current UPDATE state and is cleared
        /// when <see cref="Update(string)"/> is called again.
        /// </remarks>
        public QueryBuilder AllowAllRowsUpdate()
        {
            if (_queryType != QueryType.Update)
                throw new InvalidOperationException("AllowAllRowsUpdate can be used only after Update.");

            _allowAllRowsUpdate = true;
            return this;
        }

        /// <summary>
        /// Explicitly allows the current DELETE statement to affect every row.
        /// </summary>
        /// <remarks>
        /// The default is <see langword="false"/>. This opt-in applies only to
        /// the current DELETE state and is cleared whenever another statement
        /// is started, including another <see cref="DeleteFrom(string)"/> call.
        /// </remarks>
        public QueryBuilder AllowAllRowsDelete()
        {
            if (_queryType != QueryType.Delete)
                throw new InvalidOperationException("AllowAllRowsDelete can be used only after DeleteFrom.");

            _allowAllRowsDelete = true;
            return this;
        }

        #endregion

        #region BUILD

        /// <summary>Builds an immutable provider-neutral model of the active statement.</summary>
        /// <returns>The SQL, logical parameters, row limit, and command policy.</returns>
        public QueryModel Build()
        {
            string sql;
            var parameters = _parameters == null
                ? new Dictionary<string, object?>()
                : new Dictionary<string, object?>(_parameters);
            var logicalParameters = _logicalParameters == null
                ? new List<LogicalParameter>()
                : new List<LogicalParameter>(_logicalParameters.Values);
            int buildParamIndex = _paramIndex;

            switch (_queryType)
            {
                case QueryType.Select:
                    sql = BuildSelect();
                    break;

                case QueryType.Insert:
                    sql = BuildInsert(parameters, logicalParameters, ref buildParamIndex);
                    break;

                case QueryType.Update:
                    sql = BuildUpdate(parameters, logicalParameters, ref buildParamIndex);
                    break;

                case QueryType.Delete:
                    sql = BuildDelete();
                    break;

                default:
                    throw new InvalidOperationException("Query type was not defined. Call Select/Insert/Update/DeleteFrom first.");
            }

            return new QueryModel(
                sql,
                parameters,
                logicalParameters,
                _top,
                new DbCommandPolicy { TimeoutSeconds = _commandTimeoutSeconds },
                takeOwnership: true);
        }

        private string BuildSelect()
        {
            if (string.IsNullOrEmpty(_table))
                throw new InvalidOperationException("FROM table not specified.");

            string cols;

            if (!string.IsNullOrEmpty(_countColumn))
            {
                if (_isDistinctCount)
                    cols = "COUNT(DISTINCT " + _countColumn + ")";
                else
                    cols = "COUNT(" + _countColumn + ")";
            }
            else
            {
                if (_isDistinctSelect)
                {
                    if (ColumnsList.Count > 0)
                        cols = "DISTINCT " + string.Join(", ", ColumnsList);
                    else
                        cols = "DISTINCT *";
                }
                else
                {
                    cols = ColumnsList.Count > 0 ? string.Join(", ", ColumnsList) : "*";
                }
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("SELECT ").Append(cols).Append(" FROM ").Append(_table);

            if (Joins.Count > 0)
                sb.Append(" ").Append(string.Join(" ", Joins));

            if (Conditions.Count > 0)
                sb.Append(" WHERE ").Append(string.Join(" AND ", OrderedConditions()));

            if (GroupByColumns.Count > 0)
                sb.Append(" GROUP BY ").Append(string.Join(", ", GroupByColumns));

            if (OrderByColumns.Count > 0)
                sb.Append(" ORDER BY ").Append(string.Join(", ", OrderByColumns));

            // The provider translator applies TOP/LIMIT.
            return sb.ToString();
        }

        private string BuildInsert(
            Dictionary<string, object?> parameters,
            List<LogicalParameter> logicalParameters,
            ref int buildParamIndex)
        {
            if (string.IsNullOrEmpty(_table))
                throw new InvalidOperationException("INSERT table not specified.");

            if (InsertValues.Count == 0)
                throw new InvalidOperationException("No values specified for INSERT.");

            var sql = new StringBuilder(64);
            sql.Append("INSERT INTO ").Append(_table).Append(" (");
            int start = logicalParameters.Count;
            foreach (var entry in InsertValues)
            {
                if (logicalParameters.Count != start)
                    sql.Append(", ");
                sql.Append(entry.Key);
                string name = NewParamName(ref buildParamIndex);
                PendingLogicalValue pending = entry.Value;
                parameters[name] = pending.Value;
                logicalParameters.Add(CreateLogicalParameter(
                    name, pending.Value, _table, entry.Key, pending.Options));
            }
            sql.Append(") VALUES (");
            for (int index = start; index < logicalParameters.Count; index++)
            {
                if (index != start)
                    sql.Append(", ");
                sql.Append(logicalParameters[index].Name);
            }

            return sql.Append(')').ToString();
        }

        private string BuildUpdate(
            Dictionary<string, object?> parameters,
            List<LogicalParameter> logicalParameters,
            ref int buildParamIndex)
        {
            if (string.IsNullOrEmpty(_table))
                throw new InvalidOperationException("UPDATE table not specified.");

            if (UpdateValues.Count == 0)
                throw new InvalidOperationException("No values specified for UPDATE.");

            if (Conditions.Count == 0 && !_allowAllRowsUpdate)
            {
                throw new InvalidOperationException(
                    "UPDATE requires a predicate. Call AllowAllRowsUpdate to explicitly affect every row.");
            }

            List<string> sets = new List<string>();

            foreach (KeyValuePair<string, PendingLogicalValue> kv in UpdateValues)
            {
                string paramName = NewParamName(ref buildParamIndex);
                sets.Add(kv.Key + " = " + paramName);
                parameters[paramName] = kv.Value.Value;
                logicalParameters.Add(CreateLogicalParameter(
                    paramName,
                    kv.Value.Value,
                    _table,
                    kv.Key,
                    kv.Value.Options));
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("UPDATE ").Append(_table).Append(" SET ").Append(string.Join(", ", sets));

            if (Conditions.Count > 0)
                sb.Append(" WHERE ").Append(string.Join(" AND ", OrderedConditions()));

            return sb.ToString();
        }

        private string BuildDelete()
        {
            if (string.IsNullOrEmpty(_table))
                throw new InvalidOperationException("DELETE table not specified.");

            if (Conditions.Count == 0 && !_allowAllRowsDelete)
            {
                throw new InvalidOperationException(
                    "DELETE requires a predicate. Call AllowAllRowsDelete to explicitly affect every row.");
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("DELETE FROM ").Append(_table);

            if (Conditions.Count > 0)
                sb.Append(" WHERE ").Append(string.Join(" AND ", OrderedConditions()));

            return sb.ToString();
        }

        private static void RequireFragment(string value, string parameterName, string message)
        {
            if (value == null)
                throw new ArgumentNullException(parameterName);
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException(message, parameterName);
        }

        private void AddLogicalParameter(
            string name,
            object? value,
            string? table,
            string? column,
            Action<LogicalParameterOptions>? configure)
        {
            LogicalParameterOptions? options = CreateLogicalParameterOptions(value, configure);
            LogicalParameter parameter = CreateLogicalParameter(
                name,
                value,
                table,
                column,
                options);
            ParametersMap[name] = value;
            LogicalParameters[name] = parameter;
        }

        private static LogicalParameterOptions? CreateLogicalParameterOptions(
            object? value,
            Action<LogicalParameterOptions>? configure)
        {
            if (configure == null)
                return null;

            LogicalParameterOptions options = new LogicalParameterOptions();
            configure(options);
            options.Validate(value);
            return options.Copy();
        }

        private static LogicalParameter CreateLogicalParameter(
            string name,
            object? value,
            string? table,
            string? column,
            LogicalParameterOptions? options)
        {
            return new LogicalParameter(
                name,
                value,
                table,
                column,
                options?.SemanticTypeValue,
                options?.PromotionRuleValue,
                options?.DecayRulesValue);
        }

        private static string GetSqlOperator(QueryOperator queryOperator)
        {
            switch (queryOperator)
            {
                case QueryOperator.Equal:
                    return "=";
                case QueryOperator.NotEqual:
                    return "<>";
                case QueryOperator.GreaterThan:
                    return ">";
                case QueryOperator.GreaterThanOrEqual:
                    return ">=";
                case QueryOperator.LessThan:
                    return "<";
                case QueryOperator.LessThanOrEqual:
                    return "<=";
                default:
                    throw new ArgumentOutOfRangeException(nameof(queryOperator));
            }
        }

        private static string GetSqlJoinType(QueryJoinType joinType)
        {
            switch (joinType)
            {
                case QueryJoinType.Inner:
                    return "INNER";
                case QueryJoinType.Left:
                    return "LEFT";
                case QueryJoinType.Right:
                    return "RIGHT";
                case QueryJoinType.Full:
                    return "FULL";
                default:
                    throw new ArgumentOutOfRangeException(nameof(joinType));
            }
        }

        #endregion
    }

}

