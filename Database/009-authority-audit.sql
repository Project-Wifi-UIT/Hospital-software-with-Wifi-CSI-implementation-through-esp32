USE [QuanLyNguoiDung];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.AuthorityAudit', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.AuthorityAudit (
        AuditId bigint IDENTITY PRIMARY KEY,
        Category varchar(32) NOT NULL,
        Action varchar(64) NOT NULL,
        ActorAccountId int NOT NULL,
        ActorStaffId nvarchar(20) NOT NULL,
        AppointmentId uniqueidentifier NULL,
        TargetRef nvarchar(128) NOT NULL,
        Scope nvarchar(64) NOT NULL,
        Outcome varchar(16) NOT NULL CHECK (Outcome IN ('Allowed','Denied','Recorded')),
        DetailsJson nvarchar(max) NOT NULL CHECK (ISJSON(DetailsJson) = 1),
        AtUtc datetimeoffset(7) NOT NULL CHECK (DATEPART(TZOFFSET, AtUtc) = 0)
    );
END;
GRANT INSERT ON dbo.AuthorityAudit TO hospital_app;
DENY SELECT, UPDATE, DELETE, ALTER ON dbo.AuthorityAudit TO hospital_app;
COMMIT;
GO
