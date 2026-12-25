-- Run once with sqlcmd -b on localhost. In separate ISL_Develop_DEV sessions,
-- execute these calls within 8 seconds. Expect one 1205 victim and both updates rolled back.
-- EXEC DLA_NestedLab.NestedLeft;
-- EXEC DLA_NestedLab.NestedRight;
-- Leave the lab schema in place for definition and key lookup.
USE [ISL_Develop_DEV];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
GO
CREATE SCHEMA DLA_NestedLab;
GO
CREATE TABLE DLA_NestedLab.TableA (Id int PRIMARY KEY, BId int NOT NULL);
CREATE TABLE DLA_NestedLab.TableB (Id int CONSTRAINT PK_NestedLab_B PRIMARY KEY CLUSTERED, CId int NOT NULL, Amount int NOT NULL);
CREATE TABLE DLA_NestedLab.TableC (Id int PRIMARY KEY, Label varchar(16) NOT NULL);
INSERT DLA_NestedLab.TableA VALUES (1,1),(2,2);
INSERT DLA_NestedLab.TableB VALUES (1,1,100),(2,2,200);
INSERT DLA_NestedLab.TableC VALUES (1,'First'),(2,'Second');
GO
CREATE VIEW DLA_NestedLab.View_TableBC
AS
    SELECT b.Id, b.Amount, c.Label
    FROM DLA_NestedLab.TableB AS b WITH (ROWLOCK, HOLDLOCK)
    INNER JOIN DLA_NestedLab.TableC AS c ON c.Id = b.CId;
GO
CREATE FUNCTION DLA_NestedLab.fn_ById(@Id int)
RETURNS TABLE AS RETURN
(
    SELECT v.Id, v.Amount, v.Label
    FROM DLA_NestedLab.View_TableBC AS v
    WHERE v.Id = @Id
);
GO
CREATE VIEW DLA_NestedLab.View_Amounts AS
    SELECT b.Id, b.Amount, b.Label
    FROM DLA_NestedLab.TableA AS a
    CROSS APPLY DLA_NestedLab.fn_ById(a.BId) AS b;
GO
CREATE PROCEDURE DLA_NestedLab.NestedLeft
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 25000;
    IF @@TRANCOUNT <> 0 THROW 50001, 'Use a fresh connection.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE DLA_NestedLab.TableB WITH (ROWLOCK, XLOCK)
        SET Amount = Amount + 1 WHERE Id = 1;

        WAITFOR DELAY '00:00:08';

        SELECT *
        FROM DLA_NestedLab.TableA AS a
        INNER JOIN DLA_NestedLab.View_Amounts AS bc ON bc.Id = a.BId
        WHERE a.Id = 2 AND a.BId = 2;

        ROLLBACK TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE PROCEDURE DLA_NestedLab.NestedRight
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 25000;
    IF @@TRANCOUNT <> 0 THROW 50001, 'Use a fresh connection.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE DLA_NestedLab.TableB WITH (ROWLOCK, XLOCK)
        SET Amount = Amount + 1 WHERE Id = 2;

        WAITFOR DELAY '00:00:08';

        SELECT *
        FROM DLA_NestedLab.TableA AS a
        INNER JOIN DLA_NestedLab.View_Amounts AS bc ON bc.Id = a.BId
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
