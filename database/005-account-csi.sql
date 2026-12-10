-- Them phan phong, so phien ban tai khoan, CSI va nhat ky thao tac.
-- Chay sau 004; giu du lieu cu va khong tu doi vai tro cua nhan vien cu.
-- Them quan ly tai khoan va kho CSI cho SQL Server. Chay sau 002, 003, 004.
-- Sao luu truoc khi chay. Khong tu doi quyen cua tai khoan Edge_Engineer cu.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
USE [QuanLyNguoiDung];
GO
BEGIN TRANSACTION;
-- Them cot ManagedRoom (phong cua dieu duong) va TokenVersion (vo hieu phien cu khi tang).
IF COL_LENGTH('dbo.Users','ManagedRoom') IS NULL
    ALTER TABLE dbo.Users ADD ManagedRoom nvarchar(50) NOT NULL CONSTRAINT DF_Users_ManagedRoom DEFAULT '';
IF COL_LENGTH('dbo.Users','TokenVersion') IS NULL
    ALTER TABLE dbo.Users ADD TokenVersion int NOT NULL CONSTRAINT DF_Users_TokenVersion DEFAULT 1;
-- Mo rong trang thai duyet de ho tro khoa tam thoi tai khoan (SUSPENDED).
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name='CK_Users_ApprovalStatus' AND parent_object_id=OBJECT_ID('dbo.Users'))
    ALTER TABLE dbo.Users DROP CONSTRAINT CK_Users_ApprovalStatus;
ALTER TABLE dbo.Users ADD CONSTRAINT CK_Users_ApprovalStatus CHECK(ApprovalStatus IN ('PENDING','APPROVED','REJECTED','SUSPENDED','DELETED'));
-- Bang ghi nhat ky thao tac quan tri tai khoan, gui CSI va doc CSI.
IF OBJECT_ID('dbo.SecurityAuditLogs','U') IS NULL
CREATE TABLE dbo.SecurityAuditLogs (
    Id bigint IDENTITY PRIMARY KEY,
    Actor nvarchar(60) NOT NULL,
    Target nvarchar(50) NOT NULL,
    Action varchar(40) NOT NULL,
    CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
);
-- Bang luu ban ghi CSI tho; rang buoc UQ_CsiRecord chong trung lap va phan biet hoa/thuong ten.
IF OBJECT_ID('dbo.CsiRecords','U') IS NULL
BEGIN
    CREATE TABLE dbo.CsiRecords (
        Id bigint IDENTITY PRIMARY KEY,
        DeviceId varchar(50) COLLATE Latin1_General_100_BIN2 NOT NULL,
        SessionId varchar(50) COLLATE Latin1_General_100_BIN2 NOT NULL,
        Sequence bigint NOT NULL CHECK(Sequence>=0),
        RoomNumber varchar(50) COLLATE Latin1_General_100_BIN2 NOT NULL,
        CapturedAt datetime2 NOT NULL,
        Data nvarchar(max) NOT NULL,
        ContentHash char(64) NOT NULL,
        ReceivedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_CsiRecord UNIQUE(DeviceId,SessionId,Sequence)
    );
    CREATE INDEX IX_CsiRoomTime ON dbo.CsiRecords(RoomNumber,CapturedAt DESC,Id DESC);
END;
-- Cap quyen han che cho hospital_app: chi sua ManagedRoom/TokenVersion, ghi audit va doc/them CSI.
GRANT UPDATE ON dbo.Users(ManagedRoom,TokenVersion) TO hospital_app;
GRANT INSERT ON dbo.SecurityAuditLogs TO hospital_app;
GRANT SELECT,INSERT ON dbo.CsiRecords TO hospital_app;
COMMIT;
GO

-- Thu tuc chi doi mat khau khi MatKhauBam cu khop @ExpectedHash va tra ve @@ROWCOUNT (1 neu thanh cong).
CREATE OR ALTER PROCEDURE dbo.ResetUserPassword
    @UserId INT,
    @ExpectedHash NVARCHAR(64),
    @Salt NVARCHAR(32),
    @Hash NVARCHAR(64)
AS
BEGIN
    SET NOCOUNT ON;
    SET ANSI_NULLS ON;
    SET QUOTED_IDENTIFIER ON;
    SET ANSI_PADDING ON;
    SET ANSI_WARNINGS ON;
    SET CONCAT_NULL_YIELDS_NULL ON;
    SET ARITHABORT ON;
    SET NUMERIC_ROUNDABORT OFF;
    UPDATE dbo.Users SET Salt=@Salt, MatKhauBam=@Hash, TokenVersion=TokenVersion+1
    WHERE UserId=@UserId AND MatKhauBam=@ExpectedHash AND TokenVersion<2147483647;
    SELECT @@ROWCOUNT;
END;
GO
-- Cap quyen chay thu tuc cho hospital_app ma khong cap quyen UPDATE truc tiep len cot mat khau.
GRANT EXECUTE ON dbo.ResetUserPassword TO hospital_app;
GO
