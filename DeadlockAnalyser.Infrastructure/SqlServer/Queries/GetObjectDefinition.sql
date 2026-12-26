SELECT OBJECT_DEFINITION(p.object_id)
FROM sys.all_objects AS p
JOIN sys.schemas AS s ON s.schema_id = p.schema_id
WHERE (@expectedId IS NULL OR DB_ID()=@expectedId) AND s.name = @schema AND p.name = @objectName AND p.type IN ('P', 'TR', 'FN', 'IF', 'TF', 'V')
