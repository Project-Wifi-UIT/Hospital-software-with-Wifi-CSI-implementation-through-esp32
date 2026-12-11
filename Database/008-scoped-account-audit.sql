USE [QuanLyNguoiDung];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
-- Bổ nhiệm duy nhất đã cho phép thay đổi tài khoản. Các sự kiện cũ giữ giá trị NULL.
IF COL_LENGTH('dbo.SecurityAuditLogs', 'AppointmentId') IS NULL
    ALTER TABLE dbo.SecurityAuditLogs ADD AppointmentId uniqueidentifier NULL;
COMMIT;
GO
CREATE OR ALTER PROCEDURE dbo.ReadOwnAccountActivity
    @Actor nvarchar(60),
    @AppointmentId uniqueidentifier,
    @Id bigint = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (100) Id, Target, Action, CreatedAt
    FROM dbo.SecurityAuditLogs
    WHERE Actor = @Actor AND (@Id IS NULL OR Id = @Id)
      AND (AppointmentId = @AppointmentId OR (AppointmentId IS NULL AND @AppointmentId IS NULL))
      AND Action IN ('suspend', 'unsuspend', 'delete', 'revoke-sessions', 'APPROVE_USER', 'REJECT_USER')
    ORDER BY Id DESC;
END;
GO
GRANT EXECUTE ON dbo.ReadOwnAccountActivity TO hospital_app;
GO
