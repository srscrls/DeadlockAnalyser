-- SQL Server lab only. Run each numbered section separately in SSMS.
-- Use two new connections on localhost. Do not run the entire file.
-- 1. Setup in window A. These objects last until cleanup or SQL Server restart.
USE tempdb;
GO
CREATE TABLE dbo.DLA_PageDemo_24325328
(
    Id int NOT NULL PRIMARY KEY CLUSTERED,
    Counter int NOT NULL
);
INSERT dbo.DLA_PageDemo_24325328 VALUES (1, 0), (2, 0), (3, 0);
GO
CREATE PROCEDURE dbo.DLA_PageConvert_24325328 @Id int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
    SET LOCK_TIMEOUT 30000;
    IF @@TRANCOUNT <> 0 THROW 50001, 'Use a fresh connection without an open transaction.', 1;
    IF @Id IS NULL OR @Id NOT IN (1,2) THROW 50002, 'Use 1 or 2.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        -- Different keys on the same clustered leaf page. Retain write locks.
        UPDATE dbo.DLA_PageDemo_24325328 WITH (ROWLOCK, XLOCK)
        SET Counter = Counter + 1 WHERE Id = @Id;
        WAITFOR DELAY '00:00:12';
        -- Read an untouched key on that page so the intended conflict is at page level.
        SELECT Counter FROM dbo.DLA_PageDemo_24325328 WITH (PAGLOCK, HOLDLOCK)
        WHERE Id = 3;
        ROLLBACK TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO

-- 2. Window A. Select and run just this EXEC.
-- EXEC tempdb.dbo.DLA_PageConvert_24325328 @Id = 1;

-- 3. Window B. Run within 12 seconds of starting A.
-- EXEC tempdb.dbo.DLA_PageConvert_24325328 @Id = 2;

-- 4. Look for error 1205 in one session. Check system_health for the actual
-- page ID, IX owners and S conversion requests. A timeout (1222) is not a deadlock.
-- Inspect the definition in DeadlockAnalyser before cleanup.
-- 5. Optional cleanup in window A after both calls finish. Only if setup succeeded.
-- USE tempdb;
-- DROP PROCEDURE dbo.DLA_PageConvert_24325328;
-- DROP TABLE dbo.DLA_PageDemo_24325328;
