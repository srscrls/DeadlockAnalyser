-- Run setup once on localhost. Skip if the objects already exist.
-- Then use two fresh sessions on ISL_Develop_DEV within 12 seconds of each other:
-- A: EXEC dbo.DLA_PageConvert_24325328 @Id = 1;
-- B: EXEC dbo.DLA_PageConvert_24325328 @Id = 2;
-- Inspect the system_health event for IX owners and S conversion requests.
USE [ISL_Develop_DEV];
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
