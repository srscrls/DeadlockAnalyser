SELECT TOP (1) 1 FROM sys.partitions p
JOIN sys.tables t ON t.object_id=p.object_id
JOIN sys.indexes i ON i.object_id=p.object_id AND i.index_id=p.index_id
WHERE (@hobt IS NULL OR p.hobt_id=@hobt) AND (@obj IS NULL OR t.object_id=@obj)
  AND (@schema IS NULL OR SCHEMA_NAME(t.schema_id)=@schema)
  AND (@table IS NULL OR t.name=@table) AND (@index IS NULL OR i.name=@index)
  AND i.is_disabled=0 AND i.is_hypothetical=0
