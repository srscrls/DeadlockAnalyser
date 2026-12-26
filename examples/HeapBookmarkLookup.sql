-- On localhost run once with sqlcmd -E -b -i HeapBookmarkLookup.sql.
-- In ISL_Develop_DEV start EXEC DLA_HeapLab.WriteOrder; then within 8 seconds
-- in a separate connection EXEC DLA_HeapLab.ReadOrder;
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
CREATE SCHEMA DLA_HeapLab;
GO
CREATE TABLE DLA_HeapLab.Orders (
    OrderId int NOT NULL,
    OrderNo int NOT NULL,
    Amount int NOT NULL
);
CREATE NONCLUSTERED INDEX IX_HeapLab_OrderNo ON DLA_HeapLab.Orders(OrderNo);
INSERT DLA_HeapLab.Orders VALUES (0,100,50),(1,101,100),(2,102,200);
GO
CREATE PROCEDURE DLA_HeapLab.WriteOrder AS
BEGIN
    SET NOCOUNT ON;
    IF @@TRANCOUNT <> 0 THROW 51000, 'Use a fresh connection.', 1;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 20000;
    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE DLA_HeapLab.Orders WITH (ROWLOCK, XLOCK)
        SET Amount = Amount + 1 WHERE OrderId = 1;
        WAITFOR DELAY '00:00:08';
        UPDATE DLA_HeapLab.Orders WITH (ROWLOCK)
        SET OrderNo = 201 WHERE OrderId = 1;
        ROLLBACK TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END;
GO
CREATE PROCEDURE DLA_HeapLab.ReadOrder AS
BEGIN
    SET NOCOUNT ON;
    IF @@TRANCOUNT <> 0 THROW 51000, 'Use a fresh connection.', 1;
    SET DEADLOCK_PRIORITY LOW;
    SET LOCK_TIMEOUT 20000;
    -- The forced index lacks Amount. REPEATABLEREAD keeps the reader's index key
    -- locked while the lookup waits for the writer's heap RID.
    SELECT OrderId, Amount
    FROM DLA_HeapLab.Orders WITH (INDEX(IX_HeapLab_OrderNo), FORCESEEK, ROWLOCK, REPEATABLEREAD)
    WHERE OrderNo = 101 OPTION (MAXDOP 1);
END;
GO
COMMIT;
GO
