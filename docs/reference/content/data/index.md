# NekoLib.Data for {{target}}

**Kind:** guide

**Lifecycle:** current

**Subject:** getting-started article that DocFX renders for each NekoLib.Data target in the HTML reference

Use a [QueryExecutionContext](xref:NekoLib.Data.Query.QueryExecutionContext) to connect a provider to a [DatabaseGateway](xref:NekoLib.Data.Gateway.DatabaseGateway). Use [QueryBuilder](xref:NekoLib.Data.Query.QueryBuilder) to express statements and bind their values.

## Update one inventory item

```csharp
var update = new QueryBuilder()
    .Update("Inventory")
    .Set("Quantity", quantity)
    .Where("Id", QueryOperator.Equal, id);
```

The predicate binds the row ID to `@p1`. The assignment binds the new quantity to `@p2`.

## Read next

- [Migrate inserts, updates, predicates and joins from 1.x](../../../modules/Data/migrations/querybuilder-structured-api.md)
- [QueryBuilder methods and overloads](xref:NekoLib.Data.Query.QueryBuilder)
- [DatabaseGateway methods and overloads](xref:NekoLib.Data.Gateway.DatabaseGateway)
- [DbSession lifetime and transactions](xref:NekoLib.Data.DbSession)
