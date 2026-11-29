-- Chạy sau migration 005 để thêm ánh xạ bệnh nhân, phân công và nhật ký hình ảnh.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
USE [QuanLyNguoiDung];
GO

BEGIN TRANSACTION;

-- Mỗi mã bệnh nhân chỉ được ánh xạ đến một mã logic FHIR Patient riêng biệt.
IF OBJECT_ID('dbo.ImagingPatients', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ImagingPatients (
        PatientId varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL
            CONSTRAINT PK_ImagingPatients PRIMARY KEY,
        FhirPatientId varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL
            CONSTRAINT UQ_ImagingPatients_FhirPatientId UNIQUE,
        DisplayName nvarchar(100) NOT NULL,
        CONSTRAINT CK_ImagingPatients_Identifiers CHECK (
            LEN(PatientId) > 0 AND DATALENGTH(PatientId) = LEN(PatientId) AND PatientId NOT LIKE '%[^A-Za-z0-9.-]%'
            AND LEN(FhirPatientId) > 0 AND DATALENGTH(FhirPatientId) = LEN(FhirPatientId) AND FhirPatientId NOT LIKE '%[^A-Za-z0-9.-]%'
        )
    );
END;

-- Khóa chính lưu một phân công cho mỗi cặp bác sĩ và bệnh nhân, với mốc UTC.
IF OBJECT_ID('dbo.ImagingCareAssignments', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ImagingCareAssignments (
        DoctorUserId int NOT NULL CONSTRAINT FK_ImagingCareAssignments_Doctor REFERENCES dbo.Users(UserId),
        PatientId varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL
            CONSTRAINT FK_ImagingCareAssignments_Patient REFERENCES dbo.ImagingPatients(PatientId),
        StartsAtUtc datetime2(7) NOT NULL,
        ExpiresAtUtc datetime2(7) NOT NULL,
        RevokedAtUtc datetime2(7) NULL,
        CONSTRAINT PK_ImagingCareAssignments PRIMARY KEY (DoctorUserId, PatientId),
        CONSTRAINT CK_ImagingCareAssignments_Window CHECK (StartsAtUtc < ExpiresAtUtc)
    );
END;

-- Nhật ký lưu định danh và kết quả mà không lưu ảnh hoặc nội dung bệnh án.
IF OBJECT_ID('dbo.ImagingAudit', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ImagingAudit (
        Id bigint IDENTITY CONSTRAINT PK_ImagingAudit PRIMARY KEY,
        ActorUserId int NOT NULL,
        Operation varchar(24) NOT NULL,
        PatientId varchar(64) NULL,
        StudyId varchar(64) NULL,
        ImageId varchar(64) NULL,
        Outcome varchar(12) NOT NULL,
        Reason varchar(32) NOT NULL,
        RecordedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_ImagingAudit_RecordedAtUtc DEFAULT SYSUTCDATETIME(),
        CONSTRAINT CK_ImagingAudit_Outcome CHECK (Outcome IN ('allowed', 'denied', 'unavailable'))
    );
END;

-- API chỉ đọc ánh xạ và phân công, đồng thời có quyền thêm bản ghi nhật ký.
GRANT SELECT ON dbo.ImagingPatients TO hospital_app;
GRANT SELECT ON dbo.ImagingCareAssignments TO hospital_app;
GRANT INSERT ON dbo.ImagingAudit TO hospital_app;
COMMIT;
GO
