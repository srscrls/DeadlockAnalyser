USE [ISL_Develop_DEV];
GO
SET NOCOUNT ON;
-- Only inspect the page while it still maps to the original demo table and index.
IF DB_ID() <> 5 OR NOT EXISTS
(
    SELECT 1
    FROM sys.dm_db_page_info(DB_ID(), 1, 880736, 'DETAILED') AS pi
    JOIN sys.partitions AS p ON p.partition_id = pi.partition_id
        AND p.object_id = pi.object_id AND p.index_id = pi.index_id
    WHERE pi.object_id = OBJECT_ID(N'dbo.DLA_PageDemo_24325328', 'U')
      AND pi.object_id = 652490908 AND pi.index_id = 1
      AND pi.page_type_desc = 'DATA_PAGE' AND p.hobt_id = 72057596444672000
)
    THROW 50001, 'The captured page is no longer mapped to the original demo table and index.', 1;
SELECT Id, Counter, sys.fn_PhysLocFormatter(%%physloc%%) AS [File:Page:Slot]
FROM dbo.DLA_PageDemo_24325328 ORDER BY Id;
DBCC PAGE (N'ISL_Develop_DEV', 1, 880736, 3) WITH TABLERESULTS, NO_INFOMSGS;
GO
