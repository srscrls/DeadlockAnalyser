-- Local SQL Server demo only. Run setup once in a fresh connection with
-- sqlcmd -b -i examples/TriggerDeadlock.sql so a batch error stops setup.
-- Skip setup if the demo objects already exist.
--
-- In two fresh sessions on ISL_Develop_DEV, run these within seven seconds:
-- Session A: EXEC dbo.DLA_TriggerRun_7642 @Id = 1;
-- Session B: EXEC dbo.DLA_TriggerRun_7642 @Id = 2;
--
-- Expect error 1205 in one session. Both transactions roll back.
-- Import system_health in DeadlockAnalyser. The trigger both acquires
-- the exclusive lock and waits for a shared lock on the other key.
-- Keep the objects available for procedure and key resolution.
USE [ISL_Develop_DEV];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
CREATE TABLE dbo.DLA_TriggerInput_7642 (Id int PRIMARY KEY, Revision int NOT NULL);
CREATE TABLE dbo.DLA_TriggerBalance_7642 (Id int CONSTRAINT PK_DLA_TriggerBalance_7642 PRIMARY KEY CLUSTERED, Amount int NOT NULL);
INSERT dbo.DLA_TriggerInput_7642 VALUES (1,0),(2,0);
INSERT dbo.DLA_TriggerBalance_7642 VALUES (1,100),(2,200);
GO
CREATE TRIGGER dbo.DLA_TriggerAfterUpdate_7642
ON dbo.DLA_TriggerInput_7642
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Id int, @Other int, @Balance int;
    SELECT @Id = Id FROM inserted;
    SET @Other = 3 - @Id;

    UPDATE dbo.DLA_TriggerBalance_7642 WITH (ROWLOCK, XLOCK)
    SET Amount = Amount + 1 WHERE Id = @Id;

    WAITFOR DELAY '00:00:07';

    SELECT @Balance = Amount
    FROM dbo.DLA_TriggerBalance_7642 WITH (ROWLOCK, HOLDLOCK)
    WHERE Id = @Other;
END;
GO
CREATE PROCEDURE dbo.DLA_TriggerRun_7642 @Id int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 20000;
    IF @@TRANCOUNT <> 0 OR @Id IS NULL OR @Id NOT IN (1,2)
        THROW 50001, 'Use a fresh connection and Id 1 or 2.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE dbo.DLA_TriggerInput_7642
        SET Revision = Revision + 1 WHERE Id = @Id;
        ROLLBACK TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
COMMIT;
GO
