-- Tao thu tuc doi mat khau co kiem tra ban bam cu.
-- Tai khoan ung dung chi can quyen chay thu tuc, khong can sua mat khau truc tiep.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
USE [QuanLyNguoiDung];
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
    UPDATE dbo.Users SET Salt=@Salt, MatKhauBam=@Hash
    WHERE UserId=@UserId AND MatKhauBam=@ExpectedHash;
    SELECT @@ROWCOUNT;
END;
GO
-- Cap quyen chay thu tuc cho hospital_app ma khong cap quyen UPDATE truc tiep len cot mat khau.
GRANT EXECUTE ON dbo.ResetUserPassword TO hospital_app;
GO
