# Resolve conflicting function relationships

Use this procedure for PostgreSQL error `23514` from
[`20261015050045_PairFunctionInverseRelationships`](../../Shared/ConduitLLM.Configuration/Migrations/20261015050045_PairFunctionInverseRelationships.cs).
The migration removes two redundant foreign keys. It stops before dropping
either column when a child row names two different parents. Null shadow
values and references equal to the canonical parent are safe.

## Identify conflicts

Confirm the failed migration ID and database in the migrator logs. Run both
read-only checks while the legacy columns still exist. If a column is already
gone, inspect the [applied history](deployment/migration-deployment-strategy.md#before-tagging)
before deciding whether this recovery applies.

```sql
SELECT "Id", "FunctionConfigurationId", "FunctionCostId", "FunctionCostId1"
FROM "FunctionCostMappings"
WHERE "FunctionCostId1" IS NOT NULL
  AND "FunctionCostId1" IS DISTINCT FROM "FunctionCostId";

SELECT "Id", "FunctionExecutionId", "FunctionExecutionId1"
FROM "FunctionExecutionAudits"
WHERE "FunctionExecutionId1" IS NOT NULL
  AND "FunctionExecutionId1" IS DISTINCT FROM "FunctionExecutionId";
```

## Reconcile and retry

1. Stop legacy writers. The migration locks both tables exclusively while
   checking and dropping columns. Older clients may still try to write the
   removed columns afterward.
2. Review each conflict with the configuration or audit owner. Record the
   affected rows and the decision. The columns ending in `1` are the
   shadow references. **Do not clear them in bulk.**
3. Apply reviewed changes in a transaction. If the canonical parent is
   correct, set the shadow reference to that value or null. If the shadow
   parent is correct, check pricing, audit ownership and the unique
   configuration/cost constraint before updating the canonical reference.
   Keep both cost associations as separate mappings if both are required.
   Each audit event needs an explicit ownership decision.
4. Repeat both checks with writers still paused. When neither returns a
   row, retry the [release migrator](deployment/migration-deployment-strategy.md)
   for the same candidate. Verify the resulting schema and both APIs'
   readiness before resuming writes.

## Rollback

For production, [roll back the applications](dotnet11-managed-qualification.md#managed-rollout-and-rollback-procedure)
to a set tested on the upgraded schema. Keep the migrated database in place.

For isolated EF testing, the down migration restores the nullable columns,
indexes and foreign keys.
It copies each current canonical parent into the shadow column, including
for children added after the upgrade. Historical null values become equal
references. See the [EF migration tools](../../scripts/migrations/README.md)
for schema development and validation.
