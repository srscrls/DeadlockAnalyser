-- Local lab. Recreates the two Stamp simulations using an isolated demo table.
-- Run setup once in a fresh connection with sqlcmd -b -i examples/KeyDeadlocks.sql.
-- Use the separate session instructions below after setup. Do not use an open transaction.
USE [ISL_Develop_DEV];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
CREATE TABLE dbo.DLA_Stamp_7642
(
    StampRef int NOT NULL CONSTRAINT PK_DLA_Stamp_7642 PRIMARY KEY CLUSTERED,
    StampDutyCode varchar(12) NOT NULL
);
INSERT dbo.DLA_Stamp_7642 VALUES (4,'A'), (5,'B');
GO
CREATE PROCEDURE dbo.DLA_StampWriteRead_7642 @StampRef1 int, @StampRef2 int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 45000;
    IF @@TRANCOUNT <> 0 THROW 50001, 'Use a fresh session.', 1;
    BEGIN TRANSACTION;
    UPDATE dbo.DLA_Stamp_7642 WITH (ROWLOCK, XLOCK)
    SET StampDutyCode = 'xxx' WHERE StampRef = @StampRef1;
    SELECT * FROM dbo.DLA_Stamp_7642 WITH (ROWLOCK, HOLDLOCK)
    WHERE StampRef = @StampRef2;
    WAITFOR DELAY '00:00:30';
    ROLLBACK TRANSACTION;
END;
GO
CREATE PROCEDURE dbo.DLA_StampWriteWaitRead_7642 @StampRef1 int, @StampRef2 int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET LOCK_TIMEOUT 45000;
    IF @@TRANCOUNT <> 0 THROW 50001, 'Use a fresh session.', 1;
    BEGIN TRANSACTION;
    UPDATE dbo.DLA_Stamp_7642 WITH (ROWLOCK, XLOCK)
    SET StampDutyCode = 'xxx' WHERE StampRef = @StampRef1;
    WAITFOR DELAY '00:00:30';
    SELECT * FROM dbo.DLA_Stamp_7642 WITH (ROWLOCK, HOLDLOCK)
    WHERE StampRef = @StampRef2;
    ROLLBACK TRANSACTION;
END;
GO
COMMIT;
GO

-- Demo 1. Stored procedures. Open two fresh sessions on ISL_Develop_DEV.
-- A: EXEC dbo.DLA_StampWriteWaitRead_7642 5, 4;
-- B: EXEC dbo.DLA_StampWriteRead_7642 4, 5; -- start within 30 seconds of A.
-- When both finish, one should have received error 1205.

-- Demo 2. Ad hoc batches. Copy each block to a separate fresh session
-- on ISL_Develop_DEV. Start B within 10 seconds of starting A.
/* Session A
SET XACT_ABORT ON;
SET LOCK_TIMEOUT 30000;
IF @@TRANCOUNT <> 0 THROW 50001, 'Use a fresh session.', 1;
BEGIN TRANSACTION;
UPDATE dbo.DLA_Stamp_7642 WITH (ROWLOCK, XLOCK) SET StampDutyCode = 'xxx' WHERE StampRef = 5;
WAITFOR DELAY '00:00:10';
SELECT * FROM dbo.DLA_Stamp_7642 WITH (ROWLOCK, HOLDLOCK) WHERE StampRef = 4;
ROLLBACK TRANSACTION;
*/
/* Session B
SET XACT_ABORT ON;
SET LOCK_TIMEOUT 30000;
IF @@TRANCOUNT <> 0 THROW 50001, 'Use a fresh session.', 1;
BEGIN TRANSACTION;
UPDATE dbo.DLA_Stamp_7642 WITH (ROWLOCK, XLOCK) SET StampDutyCode = 'xxx' WHERE StampRef = 4;
SELECT * FROM dbo.DLA_Stamp_7642 WITH (ROWLOCK, HOLDLOCK) WHERE StampRef = 5;
ROLLBACK TRANSACTION;
*/
