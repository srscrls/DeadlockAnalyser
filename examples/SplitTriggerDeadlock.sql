-- Isolated lab on localhost. Run once using sqlcmd -b in a fresh session.
-- Then execute these in separate sessions within eight seconds of each other:
-- EXEC dbo.DLA_SplitRun_7642 @Id = 1;
-- EXEC dbo.DLA_SplitRun_7642 @Id = 2;
-- Both transactions roll back. Inspect the system_health deadlock event.
USE [ISL_Develop_DEV];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
CREATE TABLE dbo.DLA_SplitInput_7642 (Id int PRIMARY KEY, Revision int NOT NULL);
CREATE TABLE dbo.DLA_SplitBalance_7642 (Id int CONSTRAINT PK_SplitBalance PRIMARY KEY CLUSTERED, Amount int NOT NULL);
INSERT dbo.DLA_SplitInput_7642 VALUES (1,0),(2,0);
INSERT dbo.DLA_SplitBalance_7642 VALUES (1,100),(2,200);
GO
CREATE TRIGGER dbo.DLA_SplitRead_7642
ON dbo.DLA_SplitInput_7642
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Other int, @Value int;
    SELECT @Other = 3 - Id FROM inserted;

    SELECT @Value = Amount
    FROM dbo.DLA_SplitBalance_7642 WITH (ROWLOCK, HOLDLOCK)
    WHERE Id = @Other;
END;
GO
CREATE PROCEDURE dbo.DLA_SplitRun_7642 @Id int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 20000;
    IF @@TRANCOUNT <> 0 OR @Id IS NULL OR @Id NOT IN (1,2)
        THROW 50001, 'Use a fresh session and Id 1 or 2.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE dbo.DLA_SplitBalance_7642 WITH (ROWLOCK, XLOCK)
        SET Amount = Amount + 1 WHERE Id = @Id;

        WAITFOR DELAY '00:00:08';

        UPDATE dbo.DLA_SplitInput_7642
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
