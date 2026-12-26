DECLARE @data xml = (
    SELECT CAST(t.target_data AS xml)
    FROM sys.dm_xe_sessions AS s
    JOIN sys.dm_xe_session_targets AS t ON t.event_session_address = s.address
    WHERE s.name = N'system_health' AND t.target_name = @target
);
SELECT @data.value('(/RingBufferTarget/@truncated)[1]', 'int');
SELECT TOP (@limit) e.value('(@timestamp)[1]', 'datetime2'), CONVERT(nvarchar(max), e.query('.'))
FROM @data.nodes('/RingBufferTarget/event[@name="xml_deadlock_report"]') AS n(e)
WHERE e.value('(@timestamp)[1]', 'datetime2') >= DATEADD(day, -@days, SYSUTCDATETIME())
ORDER BY 1 DESC
