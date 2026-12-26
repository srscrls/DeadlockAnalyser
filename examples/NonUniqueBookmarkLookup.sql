-- On localhost run once with sqlcmd -E -b -i NonUniqueBookmarkLookup.sql.
-- In ISL_Develop_DEV start EXEC DLA_NonUniqueLab.WriteOrder; then within 8 seconds
-- in a separate connection EXEC DLA_NonUniqueLab.ReadOrder;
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
CREATE SCHEMA DLA_NonUniqueLab;
GO
CREATE TABLE DLA_NonUniqueLab.Orders (
    OrderId int NOT NULL, CustomerId int NOT NULL,
    OrderNo int NOT NULL,
    Amount int NOT NULL
);
CREATE CLUSTERED INDEX CX_NonUniqueLab_CustomerId ON DLA_NonUniqueLab.Orders(CustomerId);
CREATE NONCLUSTERED INDEX IX_NonUniqueLab_OrderNo ON DLA_NonUniqueLab.Orders(OrderNo);
INSERT DLA_NonUniqueLab.Orders VALUES (0,42,100,50),(1,42,101,100),(2,43,102,200);
GO
CREATE PROCEDURE DLA_NonUniqueLab.WriteOrder AS
BEGIN
    SET NOCOUNT ON;
    IF @@TRANCOUNT <> 0 THROW 51000, 'Use a fresh connection.', 1;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 20000;
    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE DLA_NonUniqueLab.Orders WITH (ROWLOCK, XLOCK)
        SET Amount = Amount + 1 WHERE CustomerId = 42 AND OrderId = 1;
        WAITFOR DELAY '00:00:08';
        UPDATE DLA_NonUniqueLab.Orders WITH (ROWLOCK)
        SET OrderNo = 201 WHERE CustomerId = 42 AND OrderId = 1;
        ROLLBACK TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END;
GO
CREATE PROCEDURE DLA_NonUniqueLab.ReadOrder AS
BEGIN
    SET NOCOUNT ON;
    IF @@TRANCOUNT <> 0 THROW 51000, 'Use a fresh connection.', 1;
    SET DEADLOCK_PRIORITY LOW;
    SET LOCK_TIMEOUT 20000;
    -- The forced index lacks Amount. REPEATABLEREAD keeps the reader's index key
    -- locked while the lookup waits for the writer's clustered key.
    SELECT OrderId, Amount
    FROM DLA_NonUniqueLab.Orders WITH (INDEX(IX_NonUniqueLab_OrderNo), FORCESEEK, ROWLOCK, REPEATABLEREAD)
    WHERE OrderNo = 101 OPTION (MAXDOP 1);
END;
GO
COMMIT;
GO
