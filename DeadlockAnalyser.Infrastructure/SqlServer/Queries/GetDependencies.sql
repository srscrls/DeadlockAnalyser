DECLARE @nodes TABLE (id int PRIMARY KEY, depth int);
INSERT @nodes SELECT object_id, 0 FROM sys.objects
WHERE (@expectedId IS NULL OR DB_ID()=@expectedId) AND schema_id = SCHEMA_ID(@schema) AND name = @objectName;
DECLARE @depth int = 0;
WHILE @depth < 33
BEGIN
    INSERT @nodes
    SELECT DISTINCT d.object_id, @depth + 1
    FROM @nodes n
    JOIN sys.sql_expression_dependencies e ON e.referencing_id = n.id
    JOIN sys.objects d ON d.object_id = e.referenced_id
    WHERE n.depth = @depth AND d.type IN ('V','IF','U')
      AND NOT EXISTS (SELECT 1 FROM @nodes seen WHERE seen.id = d.object_id);
    IF @@ROWCOUNT = 0 BREAK;
    SET @depth += 1;
END;
SELECT SCHEMA_NAME(d.schema_id), d.name, d.type, OBJECT_DEFINITION(d.object_id)
FROM @nodes n JOIN sys.objects d ON n.id = d.object_id WHERE n.depth > 0;
