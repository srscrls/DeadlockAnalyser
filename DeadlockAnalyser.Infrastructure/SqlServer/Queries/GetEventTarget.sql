SELECT x.data.value('(/EventFileTarget/File/@name)[1]', 'nvarchar(4000)')
FROM (
    SELECT CAST(t.target_data AS xml)
    FROM sys.dm_xe_sessions AS s
    JOIN sys.dm_xe_session_targets AS t ON t.event_session_address = s.address
    WHERE s.name = N'system_health' AND t.target_name = @target
) AS x(data)
