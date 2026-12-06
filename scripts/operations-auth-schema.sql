-- SQL Server catalog only. No row data is selected.
SELECT
    JSON_QUERY((
        SELECT t.name AS [table], c.column_id AS ordinal, c.name AS [column],
               SCHEMA_NAME(ty.schema_id) AS typeSchema, ty.name AS [type],
               c.max_length AS maxLength, c.precision, c.scale, c.collation_name AS collation,
               c.is_nullable AS nullable, c.is_identity AS [identity], c.is_computed AS computed,
               cc.definition AS computedDefinition, cc.is_persisted AS computedPersisted
        FROM sys.tables AS t
        JOIN sys.columns AS c ON c.object_id = t.object_id
        JOIN sys.types AS ty ON ty.user_type_id = c.user_type_id
        LEFT JOIN sys.computed_columns AS cc ON cc.object_id = c.object_id AND cc.column_id = c.column_id
        WHERE t.schema_id = SCHEMA_ID('auth')
        ORDER BY t.name, c.column_id
        FOR JSON PATH, INCLUDE_NULL_VALUES
    )) AS columns,
    JSON_QUERY((
        SELECT SCHEMA_NAME(child.schema_id) AS childSchema, child.name AS childTable,
               fk.name, fc.constraint_column_id AS ordinal,
               sourceColumn.name AS childColumn, SCHEMA_NAME(parent.schema_id) AS referencedSchema,
               parent.name AS referencedTable, targetColumn.name AS referencedColumn,
               fk.delete_referential_action_desc AS [onDelete], fk.update_referential_action_desc AS [onUpdate],
               fk.is_disabled AS disabled, fk.is_not_trusted AS notTrusted,
               fk.is_not_for_replication AS notForReplication
        FROM sys.foreign_keys AS fk
        JOIN sys.foreign_key_columns AS fc ON fc.constraint_object_id = fk.object_id
        JOIN sys.tables AS child ON child.object_id = fk.parent_object_id
        JOIN sys.tables AS parent ON parent.object_id = fk.referenced_object_id
        JOIN sys.columns AS sourceColumn ON sourceColumn.object_id = child.object_id AND sourceColumn.column_id = fc.parent_column_id
        JOIN sys.columns AS targetColumn ON targetColumn.object_id = parent.object_id AND targetColumn.column_id = fc.referenced_column_id
        WHERE child.schema_id = SCHEMA_ID('auth') OR parent.schema_id = SCHEMA_ID('auth')
        ORDER BY SCHEMA_NAME(child.schema_id), child.name, fk.name, fc.constraint_column_id
        FOR JSON PATH, INCLUDE_NULL_VALUES
    )) AS foreignKeys,
    JSON_QUERY((
        SELECT t.name AS [table], kc.name, kc.type_desc AS [type], i.name AS enforcingIndex
        FROM sys.key_constraints AS kc
        JOIN sys.tables AS t ON t.object_id = kc.parent_object_id
        JOIN sys.indexes AS i ON i.object_id = t.object_id AND i.index_id = kc.unique_index_id
        WHERE t.schema_id = SCHEMA_ID('auth')
        ORDER BY t.name, kc.name
        FOR JSON PATH, INCLUDE_NULL_VALUES
    )) AS keyConstraints,
    JSON_QUERY((
        SELECT t.name AS [table], i.name, i.type_desc AS [type], i.is_unique AS [unique],
               i.is_primary_key AS primaryKey, i.is_unique_constraint AS uniqueConstraint,
               i.is_disabled AS disabled, i.ignore_dup_key AS ignoreDuplicateKey, i.filter_definition AS [filter],
               c.name AS [column], ic.key_ordinal AS keyOrdinal, ic.is_descending_key AS descending,
               ic.is_included_column AS included, ic.partition_ordinal AS partitionOrdinal
        FROM sys.tables AS t
        JOIN sys.indexes AS i ON i.object_id = t.object_id
        JOIN sys.index_columns AS ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        LEFT JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        WHERE t.schema_id = SCHEMA_ID('auth') AND i.index_id > 0
        ORDER BY t.name, i.name, ic.key_ordinal, c.name
        FOR JSON PATH, INCLUDE_NULL_VALUES
    )) AS indexColumns,
    JSON_QUERY((
        -- System-assigned names can change when EF recreates an equivalent default.
        SELECT t.name AS [table], c.name AS [column], dc.definition,
               CASE WHEN dc.is_system_named = 0 THEN dc.name END AS explicitName
        FROM sys.default_constraints AS dc
        JOIN sys.tables AS t ON t.object_id = dc.parent_object_id
        JOIN sys.columns AS c ON c.object_id = t.object_id AND c.column_id = dc.parent_column_id
        WHERE t.schema_id = SCHEMA_ID('auth')
        ORDER BY t.name, c.name
        FOR JSON PATH, INCLUDE_NULL_VALUES
    )) AS defaults,
    JSON_QUERY((
        SELECT t.name AS [table], c.name AS [column], ck.name, ck.definition,
               ck.is_disabled AS disabled, ck.is_not_trusted AS notTrusted,
               ck.is_not_for_replication AS notForReplication, ck.uses_database_collation AS usesDatabaseCollation
        FROM sys.check_constraints AS ck
        JOIN sys.tables AS t ON t.object_id = ck.parent_object_id
        LEFT JOIN sys.columns AS c ON c.object_id = t.object_id AND c.column_id = ck.parent_column_id
        WHERE t.schema_id = SCHEMA_ID('auth')
        ORDER BY t.name, ck.name
        FOR JSON PATH, INCLUDE_NULL_VALUES
    )) AS checks,
    JSON_QUERY((
        SELECT MigrationId, ProductVersion
        FROM auth.__EFMigrationsHistory
        ORDER BY MigrationId
        FOR JSON PATH
    )) AS migrations
FOR JSON PATH, WITHOUT_ARRAY_WRAPPER;
