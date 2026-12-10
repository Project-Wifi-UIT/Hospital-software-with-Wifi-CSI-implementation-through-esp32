-- Tao bang khoa xac thuc, ma khoi phuc va nhat ky TOTP.
-- Chay sau cac buoc 002 va 003; khong tu lien ket ung dung cho tai khoan.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
USE [QuanLyNguoiDung];
GO
-- Bang luu khoa bi mat TOTP da ma hoa, step chong dung lai ma va moc khoa tam.
IF OBJECT_ID(N'dbo.AuthenticatorCredentials',N'U') IS NULL
CREATE TABLE dbo.AuthenticatorCredentials (
    UserId int NOT NULL PRIMARY KEY REFERENCES dbo.Users(UserId),
    ProtectedSecret nvarchar(2048) NOT NULL,
    CredentialId uniqueidentifier NOT NULL,
    LastStep bigint NOT NULL,
    FailedAttempts int NOT NULL DEFAULT 0,
    LockedUntil datetime2 NULL,
    CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
);
-- Bang luu ban bam SHA-256 cua 10 ma khoi phuc; moi ma dung xong se bi xoa.
IF OBJECT_ID(N'dbo.AuthenticatorRecoveryCodes',N'U') IS NULL
CREATE TABLE dbo.AuthenticatorRecoveryCodes (
    UserId int NOT NULL REFERENCES dbo.AuthenticatorCredentials(UserId) ON DELETE CASCADE,
    CodeHash char(64) NOT NULL,
    PRIMARY KEY (UserId,CodeHash)
);
-- Bang luu token kich hoat TOTP mot lan (han 15 phut) do quan tri vien cap qua SSH.
IF OBJECT_ID(N'dbo.AuthenticatorEnrollment',N'U') IS NULL
CREATE TABLE dbo.AuthenticatorEnrollment (
    UserId int NOT NULL PRIMARY KEY REFERENCES dbo.Users(UserId),
    TokenHash char(64) NOT NULL,
    ExpiresAt datetime2 NOT NULL,
    IssuedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
);
-- Nhat ky cac su kien MFA (ENROLLED, RECOVERY_CODE_USED, ADMIN_RESET, SETUP_TOKEN_ISSUED).
IF OBJECT_ID(N'dbo.AuthenticatorAudit',N'U') IS NULL
CREATE TABLE dbo.AuthenticatorAudit (
    AuditId bigint IDENTITY PRIMARY KEY,
    UserId int NOT NULL,
    Action varchar(40) NOT NULL,
    CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
);
GO
-- Phan quyen toi thieu cho tai khoan ung dung hospital_app.
GRANT SELECT,INSERT,UPDATE,DELETE ON dbo.AuthenticatorCredentials TO hospital_app;
GRANT SELECT,INSERT,DELETE ON dbo.AuthenticatorRecoveryCodes TO hospital_app;
GRANT SELECT,DELETE ON dbo.AuthenticatorEnrollment TO hospital_app;
GRANT INSERT ON dbo.AuthenticatorAudit TO hospital_app;
GO
