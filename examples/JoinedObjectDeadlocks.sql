-- Run setup once on localhost with sqlcmd -b -i examples/JoinedObjectDeadlocks.sql.
-- Use fresh connections in ISL_Develop_DEV. All objects belong to a new lab schema.
-- In each pair, execute the second procedure within 8 seconds of the first.
-- Wait for both calls to finish before moving to the next scenario.
-- View, window 1: EXEC DLA_JoinLab.ViewLeft;
-- View, window 2: EXEC DLA_JoinLab.ViewRight;
-- Inline TVF, window 1: EXEC DLA_JoinLab.FunctionLeft;
-- Inline TVF, window 2: EXEC DLA_JoinLab.FunctionRight;
-- One 1205 victim per pair. Both transactions roll back. Leave objects for inspection.
USE [ISL_Develop_DEV];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
GO
CREATE SCHEMA DLA_JoinLab;
GO
CREATE TABLE DLA_JoinLab.TableA (Id int PRIMARY KEY, BId int NOT NULL);
CREATE TABLE DLA_JoinLab.TableB (Id int CONSTRAINT PK_JoinLab_B PRIMARY KEY CLUSTERED, CId int NOT NULL, Amount int NOT NULL);
CREATE TABLE DLA_JoinLab.TableC (Id int PRIMARY KEY, Label varchar(16) NOT NULL);
INSERT DLA_JoinLab.TableA VALUES (1,1),(2,2);
INSERT DLA_JoinLab.TableB VALUES (1,1,100),(2,2,200);
INSERT DLA_JoinLab.TableC VALUES (1,'First'),(2,'Second');
GO
CREATE VIEW DLA_JoinLab.View_TableBC
AS
    SELECT b.Id, b.Amount, c.Label
    FROM DLA_JoinLab.TableB AS b WITH (ROWLOCK, HOLDLOCK)
    INNER JOIN DLA_JoinLab.TableC AS c ON c.Id = b.CId;
GO
CREATE FUNCTION DLA_JoinLab.fn_TableBC(@Id int)
RETURNS TABLE
AS RETURN
(
    SELECT b.Id, b.Amount, c.Label
    FROM DLA_JoinLab.TableB AS b WITH (ROWLOCK, HOLDLOCK)
    INNER JOIN DLA_JoinLab.TableC AS c ON c.Id = b.CId
    WHERE b.Id = @Id
);
GO
CREATE PROCEDURE DLA_JoinLab.ViewLeft
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 25000;
    IF @@TRANCOUNT <> 0 THROW 50001, 'Use a fresh connection.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE DLA_JoinLab.TableB WITH (ROWLOCK, XLOCK)
        SET Amount = Amount + 1 WHERE Id = 1;

        WAITFOR DELAY '00:00:08';

        SELECT *
        FROM DLA_JoinLab.TableA AS a
        INNER JOIN DLA_JoinLab.View_TableBC AS bc ON bc.Id = a.BId
        WHERE a.Id = 2 AND a.BId = 2;

        ROLLBACK TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE PROCEDURE DLA_JoinLab.ViewRight
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 25000;
    IF @@TRANCOUNT <> 0 THROW 50001, 'Use a fresh connection.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE DLA_JoinLab.TableB WITH (ROWLOCK, XLOCK)
        SET Amount = Amount + 1 WHERE Id = 2;

        WAITFOR DELAY '00:00:08';

        SELECT *
        FROM DLA_JoinLab.TableA AS a
        INNER JOIN DLA_JoinLab.View_TableBC AS bc ON bc.Id = a.BId
        WHERE a.Id = 1 AND a.BId = 1;

        ROLLBACK TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE PROCEDURE DLA_JoinLab.FunctionLeft
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 25000;
    IF @@TRANCOUNT <> 0 THROW 50001, 'Use a fresh connection.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE DLA_JoinLab.TableB WITH (ROWLOCK, XLOCK)
        SET Amount = Amount + 1 WHERE Id = 1;

        WAITFOR DELAY '00:00:08';

        SELECT *
        FROM DLA_JoinLab.TableA AS a
        INNER JOIN DLA_JoinLab.fn_TableBC(2) AS bc ON bc.Id = a.BId
        WHERE a.Id = 2 AND a.BId = 2;

        ROLLBACK TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE PROCEDURE DLA_JoinLab.FunctionRight
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 25000;
    IF @@TRANCOUNT <> 0 THROW 50001, 'Use a fresh connection.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE DLA_JoinLab.TableB WITH (ROWLOCK, XLOCK)
        SET Amount = Amount + 1 WHERE Id = 2;

        WAITFOR DELAY '00:00:08';

        SELECT *
        FROM DLA_JoinLab.TableA AS a
        INNER JOIN DLA_JoinLab.fn_TableBC(1) AS bc ON bc.Id = a.BId
        WHERE a.Id = 1 AND a.BId = 1;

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
