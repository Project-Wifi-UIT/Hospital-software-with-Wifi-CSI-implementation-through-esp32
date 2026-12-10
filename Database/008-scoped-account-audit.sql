USE [QuanLyNguoiDung];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
-- Bổ nhiệm duy nhất đã cho phép thay đổi tài khoản. Các sự kiện cũ giữ giá trị NULL.
IF COL_LENGTH('dbo.SecurityAuditLogs', 'AppointmentId') IS NULL
    ALTER TABLE dbo.SecurityAuditLogs ADD AppointmentId uniqueidentifier NULL;
COMMIT;
GO
