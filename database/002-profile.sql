-- Bo sung ho so, vai tro de nghi va lich su duyet vao SQL Server.
-- Chay tren database da co bang Users; sao luu truoc khi cap nhat.
-- Required by SQL Server when creating the filtered unique email index.
-- Cac tuy chon phien bat buoc cua SQL Server de tao chi muc duy nhat co dieu kien (filtered index).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
USE [QuanLyNguoiDung];
-- Them cac cot ho so va trang thai duyet vao bang dbo.Users neu chua co.
BEGIN TRANSACTION;
IF COL_LENGTH('dbo.Users', 'KhoaPhong') IS NULL
    ALTER TABLE dbo.Users ADD KhoaPhong NVARCHAR(30) NULL;
IF COL_LENGTH('dbo.Users', 'VaiTroDeNghi') IS NULL
    ALTER TABLE dbo.Users ADD VaiTroDeNghi VARCHAR(20) NULL;
IF COL_LENGTH('dbo.Users', 'SoDienThoai') IS NULL
    ALTER TABLE dbo.Users ADD SoDienThoai VARCHAR(10) NULL;
IF COL_LENGTH('dbo.Users', 'DongYBaoMat') IS NULL
    ALTER TABLE dbo.Users ADD DongYBaoMat BIT NOT NULL CONSTRAINT DF_Users_DongYBaoMat DEFAULT 0;
IF COL_LENGTH('dbo.Users', 'IsAdmin') IS NULL
    ALTER TABLE dbo.Users ADD IsAdmin BIT NOT NULL CONSTRAINT DF_Users_IsAdmin DEFAULT 0;
IF COL_LENGTH('dbo.Users', 'ApprovalStatus') IS NULL
    ALTER TABLE dbo.Users ADD ApprovalStatus VARCHAR(20) NOT NULL CONSTRAINT DF_Users_ApprovalStatus DEFAULT 'PENDING';
IF COL_LENGTH('dbo.Users', 'ApprovedRole') IS NULL
    ALTER TABLE dbo.Users ADD ApprovedRole VARCHAR(20) NULL;
IF COL_LENGTH('dbo.Users', 'ApprovedAt') IS NULL
    ALTER TABLE dbo.Users ADD ApprovedAt DATETIME2 NULL;
IF COL_LENGTH('dbo.Users', 'ApprovedBy') IS NULL
    ALTER TABLE dbo.Users ADD ApprovedBy INT NULL;
GO
-- Tao chi muc email duy nhat, rang buoc gia tri vai tro/trang thai va bang nhat ky duyet ApprovalAudit.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.Users') AND name='UX_Users_Email')
    CREATE UNIQUE INDEX UX_Users_Email ON dbo.Users(Email) WHERE Email IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name='CK_Users_VaiTroDeNghi' AND parent_object_id=OBJECT_ID('dbo.Users'))
    ALTER TABLE dbo.Users ADD CONSTRAINT CK_Users_VaiTroDeNghi
    CHECK (VaiTroDeNghi IS NULL OR VaiTroDeNghi IN ('Doctor','Nurse','Edge_Engineer'));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name='CK_Users_ApprovedRole' AND parent_object_id=OBJECT_ID('dbo.Users'))
    ALTER TABLE dbo.Users ADD CONSTRAINT CK_Users_ApprovedRole
    CHECK (ApprovedRole IS NULL OR ApprovedRole IN ('Doctor','Nurse','Edge_Engineer'));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name='CK_Users_ApprovalStatus' AND parent_object_id=OBJECT_ID('dbo.Users'))
    ALTER TABLE dbo.Users ADD CONSTRAINT CK_Users_ApprovalStatus
    CHECK (ApprovalStatus IN ('PENDING','APPROVED','REJECTED'));
IF OBJECT_ID(N'dbo.ApprovalAudit', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ApprovalAudit (
        AuditId INT IDENTITY(1,1) PRIMARY KEY,
        AdminUserId INT NOT NULL FOREIGN KEY REFERENCES dbo.Users(UserId),
        StaffUserId INT NOT NULL FOREIGN KEY REFERENCES dbo.Users(UserId),
        Decision VARCHAR(20) NOT NULL CHECK (Decision IN ('APPROVED','REJECTED')),
        ApprovedRole VARCHAR(20) NULL CHECK (ApprovedRole IS NULL OR ApprovedRole IN ('Doctor','Nurse','Edge_Engineer')),
        ActionAt DATETIME2 NOT NULL
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.Users') AND name='IX_Users_PendingApproval')
    CREATE INDEX IX_Users_PendingApproval ON dbo.Users(ApprovalStatus, NgayTao) INCLUDE (TenDangNhap, HoTen, Email, KhoaPhong, VaiTroDeNghi);
COMMIT;
-- Chi cap quyen cap nhat trang thai duyet va ghi nhat ky cho tai khoan ung dung hospital_app.
GRANT UPDATE ON dbo.Users (ApprovalStatus, ApprovedRole, ApprovedAt, ApprovedBy) TO hospital_app;
GRANT SELECT, INSERT ON dbo.ApprovalAudit TO hospital_app;
SELECT name AS ColumnName FROM sys.columns WHERE object_id=OBJECT_ID('dbo.Users');
GO
