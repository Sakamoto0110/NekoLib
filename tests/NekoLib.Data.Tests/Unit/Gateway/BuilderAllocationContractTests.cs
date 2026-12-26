using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NekoLib.Data.Gateway;
using NekoLib.Data.Query;
using Xunit;

namespace NekoLib.Data.Tests.Unit.Gateway
{
    public sealed class BuilderAllocationContractTests
    {
        [Fact]
        public void ReplacingAnExistingDefaultRuleStillRevalidatesTheCollection()
        {
            var options = new DatabaseGatewayOptions();
            options.Validate();
            options.AutomaticPromotionRules[1] = options.AutomaticPromotionRules[0];
            Assert.Throws<ArgumentException>(() => options.Validate());
        }

        [Fact]
        public void TranslationsAndBuilderReuseKeepValuesAndPoliciesIndependent()
        {
            var builder = new QueryBuilder().InsertInto("Inventory").Value("Quantity", 7).CommandTimeout(20);
            var model = builder.Build();
            var translator = new SqlServerQueryTranslator();
            var first = translator.Translate(model);
            var second = translator.Translate(model);

            first.Parameters["@p1"] = 42;
            first.CommandPolicy.TimeoutSeconds = 15;
            builder.InsertInto("OtherInventory").Value("Quantity", 3).CommandTimeout(12);

            Assert.Equal(7, model.Parameters["@p1"]);
            Assert.Equal(20, model.CommandPolicy.TimeoutSeconds);
            Assert.Equal(7, second.Parameters["@p1"]);
            Assert.Equal(20, second.CommandPolicy.TimeoutSeconds);
            Assert.Equal("Inventory", Assert.Single(first.LogicalParameters).Table);
            Assert.Equal(42, Assert.Single(first.LogicalParameters).Value);
            Assert.Equal(3, builder.Build().Parameters["@p1"]);
        }

        [Fact]
        public void InvalidTimeoutAfterBuild_RetainsTheTranslatorParameterName()
        {
            var model = new QueryBuilder().InsertInto("Inventory").Value("Quantity", 7).Build();
            model.CommandPolicy.TimeoutSeconds = 0;

            IDbQueryTranslator[] translators =
            {
                new SqlServerQueryTranslator(), new SqliteQueryTranslator(), new AccessQueryTranslator()
            };
            foreach (var translator in translators)
            {
                var error = Assert.Throws<ArgumentOutOfRangeException>(() => translator.Translate(model));
                Assert.Equal("commandPolicy", error.ParamName);
            }
        }

        [Fact]
        public void LogicalSnapshotReflectsEqualButDistinctReplacementsAndAddedOrRemovedValues()
        {
            var original = new string('a', 3);
            var replacement = new string('a', 3);
            var model = new QueryBuilder().InsertInto("Inventory").Value("Name", original).Build();
            var query = new SqliteQueryTranslator().Translate(model);
            var previous = query.LogicalParameters;
            query.Parameters["@p1"] = replacement;
            Assert.Same(original, Assert.Single(previous).Value);
            Assert.Same(replacement, Assert.Single(query.LogicalParameters).Value);
            Assert.Equal("Name", Assert.Single(query.LogicalParameters).Column);
            query.Parameters.Remove("@p1");
            query.Parameters.Add("@more", 4);
            Assert.Null(Assert.Single(query.LogicalParameters).Column);
            Assert.Equal(4, Assert.Single(query.LogicalParameters).Value);
        }

        [Fact]
        public async Task CustomTranslatorReplacementIsAdaptedWithoutMutatingItsDictionary()
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 1 });
            var translator = new ReplacingTranslator();
            using var context = new QueryExecutionContext(factory, translator);
            var gateway = new DatabaseGateway(context);
            var write = new QueryBuilder().InsertInto("Inventory")
                .Value("Quantity", "41", p => p.AllowPromotion(TypePromotions.StringToInt32));
            int adaptations = 0;
            gateway.OnTypeAdaptation += _ => adaptations++;

            Assert.Equal(1, await gateway.ExecuteBatchAsync(new[] { write }));

            Assert.Equal(1, adaptations);
            Assert.Equal(42, factory.LastConnection.LastCommand.Parameters["@p1"].Value);
            Assert.Equal("42", translator.Parameters["@p1"]);
            Assert.Equal("41", write.Build().Parameters["@p1"]);
        }

        private sealed class ReplacingTranslator : IDbQueryTranslator
        {
            public Dictionary<string, object> Parameters { get; private set; }

            public DatabaseQuery Translate(QueryModel model)
            {
                var query = DatabaseQuery.FromLogicalParameters(model.Sql, model.LogicalParameters, model.CommandPolicy);
                Parameters = query.Parameters;
                Parameters["@p1"] = "42";
                return query;
            }
        }
    }
}
