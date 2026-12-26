-- On localhost run once with sqlcmd -E -b -i PartitionedBookmarkLookup.sql.
-- In ISL_Develop_DEV start EXEC DLA_PartitionedLab.WriteOrder; then within 8 seconds
-- in a separate connection EXEC DLA_PartitionedLab.ReadOrder;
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
CREATE SCHEMA DLA_PartitionedLab;
GO
CREATE PARTITION FUNCTION PF_DLA_OrderId(int) AS RANGE RIGHT FOR VALUES (1, 2);
CREATE PARTITION SCHEME PS_DLA_OrderId AS PARTITION PF_DLA_OrderId ALL TO ([PRIMARY]);
CREATE TABLE DLA_PartitionedLab.Orders (
    OrderId int NOT NULL CONSTRAINT PK_PartitionedLab_Orders PRIMARY KEY CLUSTERED,
    OrderNo int NOT NULL,
    Amount int NOT NULL
) ON PS_DLA_OrderId(OrderId);
CREATE NONCLUSTERED INDEX IX_PartitionedLab_OrderNo ON DLA_PartitionedLab.Orders(OrderNo) ON PS_DLA_OrderId(OrderId);
INSERT DLA_PartitionedLab.Orders VALUES (0,101,50),(1,101,100),(2,101,200);
GO
CREATE PROCEDURE DLA_PartitionedLab.WriteOrder AS
BEGIN
    SET NOCOUNT ON;
    IF @@TRANCOUNT <> 0 THROW 51000, 'Use a fresh connection.', 1;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 20000;
    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE DLA_PartitionedLab.Orders WITH (ROWLOCK, XLOCK)
        SET Amount = Amount + 1 WHERE OrderId = 1;
        WAITFOR DELAY '00:00:08';
        UPDATE DLA_PartitionedLab.Orders WITH (ROWLOCK)
        SET OrderNo = 201 WHERE OrderId = 1;
        ROLLBACK TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END;
GO
CREATE PROCEDURE DLA_PartitionedLab.ReadOrder AS
BEGIN
    SET NOCOUNT ON;
    IF @@TRANCOUNT <> 0 THROW 51000, 'Use a fresh connection.', 1;
    SET DEADLOCK_PRIORITY LOW;
    SET LOCK_TIMEOUT 20000;
    -- The forced index lacks Amount. REPEATABLEREAD keeps the reader's index key
    -- locked while the lookup waits for the writer's clustered key.
    SELECT OrderId, Amount
    FROM DLA_PartitionedLab.Orders WITH (INDEX(IX_PartitionedLab_OrderNo), FORCESEEK, ROWLOCK, REPEATABLEREAD)
    WHERE OrderId = 1 AND OrderNo = 101 OPTION (MAXDOP 1);
END;
GO
COMMIT;
GO
