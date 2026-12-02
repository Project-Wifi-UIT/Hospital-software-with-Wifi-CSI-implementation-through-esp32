USE [QuanLyNguoiDung];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.HospitalWorkflowState', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.HospitalWorkflowState (
        StateKey nvarchar(160) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
        StateJson nvarchar(max) NOT NULL CHECK (ISJSON(StateJson) = 1)
    );
END;
GRANT SELECT, INSERT, UPDATE ON dbo.HospitalWorkflowState TO hospital_app;
COMMIT;
GO
