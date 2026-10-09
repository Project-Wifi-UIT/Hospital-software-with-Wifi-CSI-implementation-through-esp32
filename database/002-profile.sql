SET XACT_ABORT ON;
USE [QuanLyNguoiDung];
BEGIN TRANSACTION;
IF COL_LENGTH('dbo.Users', 'KhoaPhong') IS NULL
    ALTER TABLE dbo.Users ADD KhoaPhong NVARCHAR(30) NULL;
IF COL_LENGTH('dbo.Users', 'VaiTroDeNghi') IS NULL
    ALTER TABLE dbo.Users ADD VaiTroDeNghi VARCHAR(20) NULL;
IF COL_LENGTH('dbo.Users', 'SoDienThoai') IS NULL
    ALTER TABLE dbo.Users ADD SoDienThoai VARCHAR(10) NULL;
IF COL_LENGTH('dbo.Users', 'DongYBaoMat') IS NULL
    ALTER TABLE dbo.Users ADD DongYBaoMat BIT NOT NULL CONSTRAINT DF_Users_DongYBaoMat DEFAULT 0;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.Users') AND name='UX_Users_Email')
    CREATE UNIQUE INDEX UX_Users_Email ON dbo.Users(Email) WHERE Email IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name='CK_Users_VaiTroDeNghi' AND parent_object_id=OBJECT_ID('dbo.Users'))
    ALTER TABLE dbo.Users ADD CONSTRAINT CK_Users_VaiTroDeNghi
    CHECK (VaiTroDeNghi IS NULL OR VaiTroDeNghi IN ('Doctor','Nurse','Edge_Engineer'));
COMMIT;
SELECT name AS ColumnName FROM sys.columns WHERE object_id=OBJECT_ID('dbo.Users');
GO
