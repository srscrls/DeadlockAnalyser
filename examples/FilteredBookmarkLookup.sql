-- On localhost run once with sqlcmd -E -b -i FilteredBookmarkLookup.sql.
-- In ISL_Develop_DEV start EXEC DLA_FilteredLab.WriteOrder; then within 8 seconds
-- in a separate connection EXEC DLA_FilteredLab.ReadOrder;
-- One 1205 victim is expected. All transactional changes roll back.
USE ISL_Develop_DEV;
GO
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
GO
CREATE SCHEMA DLA_FilteredLab;
GO
CREATE TABLE DLA_FilteredLab.Orders (
    OrderId int NOT NULL CONSTRAINT PK_FilteredLab_Orders PRIMARY KEY CLUSTERED,
    OrderNo int NOT NULL,
    Amount int NOT NULL,
    IsActive bit NOT NULL
);
CREATE NONCLUSTERED INDEX IX_FilteredLab_OrderNo ON DLA_FilteredLab.Orders(OrderNo) WHERE IsActive = 1;
INSERT DLA_FilteredLab.Orders VALUES (1,101,100,1),(2,101,200,0),(3,102,300,1);
GO
CREATE PROCEDURE DLA_FilteredLab.WriteOrder AS
BEGIN
    SET NOCOUNT ON;
    IF @@TRANCOUNT <> 0 THROW 51000, 'Use a fresh connection.', 1;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 20000;
    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE DLA_FilteredLab.Orders WITH (ROWLOCK, XLOCK)
        SET Amount = Amount + 1 WHERE OrderId = 1;
        WAITFOR DELAY '00:00:08';
        UPDATE DLA_FilteredLab.Orders WITH (ROWLOCK)
        SET OrderNo = 201 WHERE OrderId = 1;
        ROLLBACK TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END;
GO
CREATE PROCEDURE DLA_FilteredLab.ReadOrder AS
BEGIN
    SET NOCOUNT ON;
    IF @@TRANCOUNT <> 0 THROW 51000, 'Use a fresh connection.', 1;
    SET DEADLOCK_PRIORITY LOW;
    SET LOCK_TIMEOUT 20000;
    -- The forced index lacks Amount. REPEATABLEREAD keeps the reader's index key
    -- locked while the lookup waits for the writer's clustered key.
    SELECT OrderId, Amount
    FROM DLA_FilteredLab.Orders WITH (INDEX(IX_FilteredLab_OrderNo), FORCESEEK, ROWLOCK, REPEATABLEREAD)
    WHERE IsActive = 1 AND OrderNo = 101 OPTION (MAXDOP 1);
END;
GO
COMMIT;
GO
