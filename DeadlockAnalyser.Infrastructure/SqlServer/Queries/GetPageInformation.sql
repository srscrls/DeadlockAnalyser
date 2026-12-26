SELECT p.object_id, p.index_id, p.partition_id, p.hobt_id, s.name, o.name,
       i.name, pi.page_type_desc, pi.slot_count
FROM sys.dm_db_page_info(DB_ID(), @file, @page, 'DETAILED') pi
JOIN sys.partitions p ON p.partition_id = pi.partition_id
    AND p.object_id = pi.object_id AND p.index_id = pi.index_id
JOIN sys.tables o ON o.object_id = p.object_id
JOIN sys.schemas s ON s.schema_id = o.schema_id
JOIN sys.indexes i ON i.object_id = p.object_id AND i.index_id = p.index_id
WHERE pi.page_type_desc IN ('DATA_PAGE', 'INDEX_PAGE')
    AND (@hobt IS NULL OR p.hobt_id = @hobt)
    AND (@obj IS NULL OR p.object_id = @obj)
    AND (@schema IS NULL OR s.name = @schema)
    AND (@name IS NULL OR o.name = @name)
    AND (@index IS NULL OR i.name = @index)
