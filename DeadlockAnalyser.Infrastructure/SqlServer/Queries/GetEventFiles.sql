SELECT TOP (@limit) timestamp_utc, event_data
FROM sys.fn_xe_file_target_read_file(@pattern, NULL, NULL, NULL)
WHERE object_name = N'xml_deadlock_report'
  AND timestamp_utc >= DATEADD(day, -@days, SYSUTCDATETIME())
ORDER BY timestamp_utc DESC, file_name DESC, file_offset DESC
