# Report: v0.9.0 Legacy Desktop JWT Cleanup

## Overview

This report documents all changes made in the v0.9.0 release to clean up legacy desktop JWT authentication and enforce API-only admin access. The changes implement tickets 01-06 as specified in the cleanup plan.

---

## Ticket 01: Diagnostic Auth Rewiring

### Changes Made

1. **Deleted Files:**
   - `HospitalUsers/Diagnostics/SelfTest.cs` - Removed the self-test diagnostic suite (468 lines)
   - `HospitalUsers/Diagnostics/DiagnosticAuthService.cs` - Removed the diagnostic auth service (146 lines)

2. **Created File:**
   - `HospitalUsers/Diagnostics/TestAuthService.cs` - New test-only `IAuthService` implementation
     - Backed by `IUserRepository`
     - Delegates registration and password verification to `AuthService.RegisterAsync` and `AuthService.VerifyCredentialsAsync`
     - Issues a plain opaque non-empty string token (`"test-token-opaque"`)
     - NO session state machine
     - NO `TokenVersion` logic
     - NO `Guid.NewGuid()` token fabrication
     - Exists only to drive `LoginForm`/`RegisterForm` in tests against a real SQL fixture

3. **Updated Files:**
   - `HospitalUsers/Diagnostics/UiWorkflowTest.cs`:
     - Changed `new DiagnosticAuthService(repo)` to `new TestAuthService(repo)` (line 45)
   - `HospitalUsers/Diagnostics/SqlIntegrationTest.cs`:
     - Changed `new DiagnosticAuthService(repo)` to `new TestAuthService(repo)` (line 38)
   - `HospitalUsers/Program.cs`:
     - Removed the `--self-test` CLI branch (lines 50-54)

### Rationale

The `DiagnosticAuthService` was a legacy test-only service that duplicated `AuthService` functionality with its own session state machine. The new `TestAuthService` is a minimal seam that delegates to the real `AuthService` and returns a simple opaque token, making it clearer that it's only for testing purposes and doesn't represent a real session.

---

## Ticket 02: Admin Path API-Only

### Changes Made

1. **HospitalUsers/Forms/MainForm.cs:**
   - Modified `OpenAdmin()` method (lines 289-295):
     - Changed from: `adminService ?? new AdminService(new UserRepository(() => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? ""))`
     - Changed to: `if (adminService is null) return; using var form = new AdminForm(currentUser, adminService);`
   - Removed `using HospitalUsers.Data;` directive (no longer needed)
   - Added comment: `// v0.9.0 - Admin path API-only: khong tao AdminService voi UserRepository truc tiep, chi su dung adminService da inject`

2. **HospitalUsers/Forms/AdminForm.cs:**
   - Removed the parameterless designer-fallback constructor (lines 21-24):
     ```csharp
     public AdminForm() : this(new User(0, "", "", "", null, null, null, false,
         DateTime.Now, null, "", ""), new AdminService(new HospitalUsers.Data.UserRepository(
             () => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? "")))
     { }
     ```
   - Added comment: `// v0.9.0 - Admin path API-only: da xoa parameterless constructor vi khong con su dung direct SQL fallback`

3. **HospitalUsers/Forms/LoginForm.cs:**
   - Removed the `else if (service is AuthService)` branch (lines 33-36):
     ```csharp
     else if (service is AuthService)
     {
         lblServerStatus.Text = "Chế độ kết nối SQL trực tiếp";
     }
     ```
   - Added comment: `// v0.9.0 - Admin path API-only: da xoa else if (service is AuthService) branch`

### Rationale

The admin path is now strictly API-only. The `MainForm` no longer creates a direct-SQL `AdminService` fallback, and the `AdminForm` no longer has a parameterless constructor that creates its own `AdminService` with a `UserRepository`. The `--admin` standalone path in `LoginForm` already opens only `AdminForm(..., standaloneSession: true)` and never `MainForm`, so this change enforces that admin access is always through the API.

---

## Ticket 03: Gitignore reports/

### Changes Made

1. **Git Command:**
   - Ran: `git rm -r --cached reports/`
   - This untracked the entire `reports/` tree from the index (files remain on disk)

2. **.gitignore:**
   - Added entry:
     ```
     # Student reports (owner-local, not part of the project repo)
     # v0.9.0 - Da untrack toan bo reports/ tree
     /reports/
     ```

### Rationale

The `reports/` directory contains student reports and evidence that are owner-local and not part of the project repository. These files should not be tracked in Git.

---

## Ticket 04: Error Text / Launch Hints

### Changes Made

1. **HospitalUsers/Services/AuthService.cs:**
   - Updated `ConfigurationError` constant (line 16):
     - From: `"Chưa có cấu hình kết nối cơ sở dữ liệu."`
     - To: `"Chua co cau hinh ket noi co so du lieu (thieu HOSPITAL_DB_CONNECTION tren may chu API)."`
   - Added comment: `// v0.9.0 - Cap nhat thong bao cau hinh de chi ra bien moi truong HOSPITAL_DB_CONNECTION tren may chu API`

2. **HospitalUsers/Program.cs:**
   - Updated missing-config MessageBox (line 70):
     - From: `"Hãy đặt ApiUrl thành địa chỉ HTTPS của máy chủ trong hospital-client.json cạnh ứng dụng."`
     - To: `"Hay dat ApiUrl thanh dia chi HTTPS cua may chu trong hospital-client.json hoac bien moi truong HOSPITAL_API_URL. Su dung Start-InternetApp.ps1 de chay ung dung."`
   - Updated invalid-URL MessageBox (line 81):
     - From: `"Địa chỉ máy chủ không hợp lệ. Hãy kiểm tra HOSPITAL_API_URL (yêu cầu HTTPS)."`
     - To: `"Dia chi may chu khong hop le. Hay kiem tra hospital-client.json (ApiUrl) hoac HOSPITAL_API_URL (yeu cau HTTPS). Su dung Start-InternetApp.ps1 de chay ung dung."`
   - Changed message box titles from `"Cấu hình máy chủ"` to `"Cau hinh may chu"` for consistency

### Rationale

The error messages now explicitly point to the configuration sources: `hospital-client.json` `ApiUrl`, `HOSPITAL_API_URL` environment variable, and `Start-InternetApp.ps1` script. The `ConfigurationError` message now mentions the server-side environment variable `HOSPITAL_DB_CONNECTION` since it's only seen server-side/in logs now.

---

## Ticket 05: Docs Sync

### Changes Made

1. **README.md:**
   - Removed `--self-test` from the test commands section
   - Added `--ui-test` and `--sql-test` commands
   - Updated test descriptions to reflect the new structure
   - Added note: "Lưu ý: `SelfTest` đã được xóa trong v0.9.0; server smoke suite (HospitalApi.SmokeTests) chịu trách nhiệm kiểm tra session/JWT."
   - Updated changelog to note that SelfTest was removed in v0.9.0
   - Added note about reports/ being untracked

2. **docs/ADMIN-ACCESS-INVENTORY.md:**
   - Removed references to `SelfTest.cs:102-121`
   - Updated test evidence section to reference `UiWorkflowTest.cs` and `SqlIntegrationTest.cs` with `TestAuthService`
   - Updated direct-SQL boundary section to note that `MainForm` no longer constructs a direct-SQL `AdminService`

3. **docs/ADMIN-ACCESS-03-DECISIONS-TEST-PLAN.md:**
   - Updated reference from `SelfTest.cs` to `UiWorkflowTest.cs` and `SqlIntegrationTest.cs`

4. **HospitalUsers/Forms/AdminForm.cs:**
   - Updated comment from "phuc vu SelfTest" to "phuc vu kiem thu"

### Rationale

All documentation now reflects the post-removal reality: API-only startup (no `HOSPITAL_DB_CONNECTION` client fallback), no production direct-SQL in `MainForm`/`AdminForm`, diagnostics use the test-only `TestAuthService` seam, `SelfTest.cs` removed, `--ui-test` uses `TestAuthService`.

---

## Ticket 06: Re-seal AuthService

### Changes Made

1. **HospitalUsers/Services/AuthService.cs:**
   - Changed class declaration from `public class AuthService` to `public sealed class AuthService` (line 9)
   - Changed `protected IUserRepository Repository { get; } = repository;` to `private readonly IUserRepository repository = repository;` (line 12)
   - Updated all references from `Repository` to `repository` (lines 34, 36, 51)
   - Changed `internal static OperationResult Failure(Exception ex)` to `private static OperationResult Failure(Exception ex)` (line 64)
   - Added comments for v0.9.0 changes

2. **HospitalUsers/Diagnostics/TestAuthService.cs:**
   - Updated to not use `AuthService.Failure(ex)` (now private)
   - Changed to return a simple error message instead

### Rationale

After tickets 01 and 02, the only consumer of the non-private members (`DiagnosticAuthService` and the `LoginForm` `is AuthService` branch) are gone, so `AuthService` can be sealed and its members can be made private. This prevents inheritance and ensures the class is used only as intended.

---

## New Structure

### Authentication Flow

1. **Client Startup:**
   - Reads `HOSPITAL_API_URL` from environment or `hospital-client.json` (ApiUrl)
   - Falls back to `StableApiUrl` if not configured
   - Uses `Start-InternetApp.ps1` to launch the application

2. **Login:**
   - Uses `HospitalApiClient` to connect to the API
   - API returns JWT bearer tokens
   - Tokens are opaque strings (not GUIDs)

3. **Admin Access:**
   - Only through `--admin` CLI argument with Tailscale IPv4 address
   - `AdminForm` requires an injected `IAdminService` (no direct SQL)
   - Admin routes (`/admin`, `/api/admin`) are gated by `AdminNetworkBoundary`

### Test Structure

1. **TestAuthService:**
   - Test-only `IAuthService` implementation
   - Backed by `IUserRepository`
   - Issues simple opaque tokens
   - Used by `UiWorkflowTest` and `SqlIntegrationTest`

2. **UiWorkflowTest:**
   - Tests UI workflows with real SQL connections
   - Uses `TestAuthService` with `UserRepository`

3. **SqlIntegrationTest:**
   - Tests SQL integration with real database
   - Uses `TestAuthService` with `UserRepository`

---

## How the App Works

### Launch/Config

The application is launched via `Start-InternetApp.ps1` which:
1. Checks API health at `/health`
2. Builds the application
3. Opens the Windows Forms client

Configuration is read from:
1. `hospital-client.json` (local file with `ApiUrl`)
2. `HOSPITAL_API_URL` environment variable
3. Falls back to `StableApiUrl` (https://api.uitenglishclub.link)

### Login/Auth Flow

1. User enters credentials in `LoginForm`
2. `HospitalApiClient` sends credentials to `/api/auth/login`
3. API verifies credentials and returns JWT bearer token
4. Token is stored in `HospitalApiClient`
5. Subsequent requests include token in Authorization header
6. API validates token via `SessionStore`

### Admin Boundary

- Admin routes are only accessible via Tailscale private network
- `AdminNetworkBoundary.Allows()` checks local socket and remote IP
- `AdminForm` is opened from `MainForm` with injected `IAdminService`
- Standalone admin mode via `--admin` CLI argument

### Test-Only Diagnostics Seam

- `TestAuthService` provides a test-only `IAuthService` implementation
- Used for UI and SQL integration tests
- Does not create real sessions or tokens
- Delegates to `AuthService` for actual authentication logic

### Validation

All changes maintain existing behavior:
- Server-side JWT masking (`SafeMessage`, `IsServerFailure`) unchanged
- API-only admin access enforced
- Direct-SQL paths removed from production code
- Test seams use `TestAuthService`

---

## Version Signature

// v0.9.0 - Legacy Desktop JWT Cleanup
// All changes documented in docs/REPORT-v0.9.0-legacy-desktop-jwt-cleanup.md
// Vietnamese ASCII comments added throughout the codebase

---

## Files Changed/Created/Deleted

### Deleted:
- `HospitalUsers/Diagnostics/SelfTest.cs`
- `HospitalUsers/Diagnostics/DiagnosticAuthService.cs`

### Created:
- `HospitalUsers/Diagnostics/TestAuthService.cs`
- `docs/REPORT-v0.9.0-legacy-desktop-jwt-cleanup.md`

### Modified:
- `HospitalUsers/Program.cs`
- `HospitalUsers/Services/AuthService.cs`
- `HospitalUsers/Forms/MainForm.cs`
- `HospitalUsers/Forms/AdminForm.cs`
- `HospitalUsers/Forms/LoginForm.cs`
- `HospitalUsers/Diagnostics/UiWorkflowTest.cs`
- `HospitalUsers/Diagnostics/SqlIntegrationTest.cs`
- `.gitignore`
- `README.md`
- `docs/ADMIN-ACCESS-INVENTORY.md`
- `docs/ADMIN-ACCESS-03-DECISIONS-TEST-PLAN.md`

### Git Operations:
- `git rm -r --cached reports/` (untracked reports/ directory)

## Verification status (v0.9.0)

- `dotnet build` HospitalUsers + HospitalApi (Release): 0 errors, 0 warnings.
- Smoke suite (`HospitalApi.SmokeTests`): 79/79 checks passed, exit code 0.
- `git diff 29eec41 --check`: clean (no whitespace errors).
- Live SQL/UI integration tests (`--sql-test`, UI workflow) DEFERRED: the server's main
  `QuanLyNguoiDung` DB still runs schema 002-003 only, so `dbo.Users` lacks `ManagedRoom`/
  `TokenVersion` (migration 005) and BT01 fails with SqlException 207. The test-only path was
  verified up to the DB boundary with a local probe (connect OK, 4 users, exact missing columns
  confirmed). Re-run against the isolated fixture (server port 15433, full 005 schema) or after
  migration 005 is applied to the main DB by the owner.
- `.gitignore`: blanket `docs/` rule removed so this report is trackable; a local pre-commit
  hook now blocks any staged `docs/` file whose added lines contain an AI signature or AI tool
  name. Verified: signature sample blocked, this report passes.
