USE [QuanLyNguoiDung];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.DicomReleaseAudit', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.DicomReleaseAudit (
        AuditId bigint IDENTITY PRIMARY KEY,
        AccountId int NOT NULL,
        PatientScope uniqueidentifier NOT NULL,
        StudyRecordId uniqueidentifier NOT NULL,
        InstanceUid varchar(64) NOT NULL,
        Operation varchar(16) NOT NULL CHECK (Operation = 'DicomRelease'),
        Outcome varchar(8) NOT NULL CHECK (Outcome IN ('Released','Denied')),
        AtUtc datetimeoffset(7) NOT NULL CHECK (DATEPART(TZOFFSET, AtUtc) = 0)
    );
END;
GRANT INSERT ON dbo.DicomReleaseAudit TO hospital_app;
DENY SELECT, UPDATE, DELETE, ALTER ON dbo.DicomReleaseAudit TO hospital_app;
COMMIT;
GO
