SELECT QUOTENAME(s.name) AS QuotedSchema, QUOTENAME(t.name) AS QuotedTable,
       QUOTENAME(c.name) AS QuotedColumn, p.rows AS EstimatedRows,
       QUOTENAME(i.name) AS QuotedIndex, ic.index_id AS ColumnIndexId, i.index_id AS AccessIndexId,
       i.has_filter AS HasFilter, i.filter_definition AS FilterDefinition,
       p.partition_number AS PartitionNumber, ps.function_id AS FunctionId,
       QUOTENAME(pf.name) AS QuotedFunction, QUOTENAME(pc.name) AS QuotedPartitionColumn,
       ci.index_id AS BaseIndexId, ci.is_unique AS BaseIsUnique,
       CASE WHEN i.type=2 AND ic.index_id=i.index_id AND ic.key_ordinal=1 THEN
         (SELECT col.name AS [@name],
                 CASE WHEN i.is_unique=0 AND i.has_filter=0 AND ps.function_id IS NULL THEN ix.key_ordinal END AS [@ordinal],
                 ix.is_descending_key AS [@descending],
                 CASE WHEN ix.column_id IS NOT NULL OR ck.key_ordinal>0 THEN 1 ELSE 0 END AS [@covered],
                 CASE WHEN ix.is_included_column=1 THEN 1 ELSE 0 END AS [@included],
                 CASE WHEN col.system_type_id NOT IN (34,35,99,189) AND col.is_computed=0 AND col.is_hidden=0 THEN 1 ELSE 0 END AS [@eligible]
          FROM sys.columns col
          LEFT JOIN sys.index_columns ix ON ix.object_id=col.object_id AND ix.column_id=col.column_id AND ix.index_id=i.index_id
          LEFT JOIN sys.index_columns ck ON ck.object_id=col.object_id AND ck.column_id=col.column_id AND ck.index_id=1
          WHERE col.object_id=t.object_id ORDER BY col.column_id
          FOR XML PATH('column'), ROOT('columns')) END AS IndexColumns
FROM sys.partitions p
JOIN sys.tables t ON t.object_id=p.object_id
JOIN sys.schemas s ON s.schema_id=t.schema_id
JOIN sys.indexes i ON i.object_id=p.object_id AND i.index_id=p.index_id
LEFT JOIN sys.partition_schemes ps ON ps.data_space_id=i.data_space_id
LEFT JOIN sys.partition_functions pf ON pf.function_id=ps.function_id
LEFT JOIN sys.index_columns pic ON pic.object_id=i.object_id AND pic.index_id=i.index_id AND pic.partition_ordinal=1
LEFT JOIN sys.columns pc ON pc.object_id=pic.object_id AND pc.column_id=pic.column_id
JOIN sys.indexes ci ON ci.object_id=t.object_id AND ci.type IN (0,1) AND ci.is_disabled=0
LEFT JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.key_ordinal>0 AND ic.index_id IN (i.index_id, ci.index_id)
LEFT JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
WHERE DB_ID()=@db AND p.hobt_id=@hobt AND s.name=@schema AND t.name=@table
  AND ((@index IS NULL AND i.type=0) OR (i.name=@index AND i.type IN (1,2) AND ic.key_ordinal>0))
  AND i.is_disabled=0 AND i.is_hypothetical=0
  AND (@object IS NULL OR p.object_id=@object)
ORDER BY CASE WHEN ic.index_id=i.index_id THEN 0 ELSE 1 END, ic.key_ordinal
