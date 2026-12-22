# Hospital software with WiFi CSI, FHIR R4, DICOM & ABAC/CP-ABE integration

## Release 0.9.5

This release completes the post-0.9.4 repository reorganization, adds the Wi-Fi CSI console/fleet module and Patient Assistant with Vietnamese department routing, ships the redesigned `HospitalUsers` desktop UI and hardened Patient Portal auth suite ([PR #22](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/pull/22)), updates packaging/run scripts and `.gitignore`, aligns component READMEs, and bumps all solution packages to `0.9.5`.

- **Repository reorganization (`src/`, `tests/`, `infra/`, `scripts/`):** Consolidates application projects under `src/` (`src/API/`, `src/UI/`, `src/Shared/`, `src/Audit_Evidence/`, `src/DICOM/`, `src/FHIR_R4/`, `src/ABAC_CP_ABE/`, `src/Launcher/`), extracts shared contracts/security/data code into `src/Shared/Shared.csproj` (replacing cross-project `<Compile Include>` links), groups `src/API/` into functional areas (`Admin`, `Auditing`, `Authentication`, `Authorization`, `Clinical`, `CSI`, `Devices`, `Infrastructure`, `PatientAssistant`), groups `src/UI/` into role-based pillars (`Admin`, `CSI`, `Patient`, `Shared`, `Worker`, `UI`, `Diagnostics`, `Policies`), and moves tests/infra/scripts to `tests/SmokeTest/`, `infra/`, and `scripts/`.
- **CSI console & fleet module ([docs/CSI.md](docs/CSI.md)):** Adds `src/API/CSI/`, `src/Shared/CSI/`, `src/UI/CSI/` (`CsiForm`, `CsiClient`, `Navigation`), and `tests/SmokeTest/CSI/CsiConsoleChecks.cs`.
- **Patient Assistant & Vietnamese department routing:** Adds `src/API/PatientAssistant/`, `src/Shared/Contracts/DepartmentCatalog.cs`, `src/Shared/Contracts/PatientAssistantContracts.cs`, `src/UI/Patient/Forms/PatientPortalForm.Guidance.cs`, `src/UI/Shared/Services/HospitalApiClient.Departments.cs`, `src/UI/Diagnostics/DepartmentWorkflowChecks.cs`, and smoke checks in `tests/SmokeTest/PatientAssistant/`.
- **`HospitalUsers` UI redesign & Patient Portal auth hardening ([PR #22](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/pull/22)):** Adds the centralized `HospitalUsers.UI` design system (`UiTheme`, `HospitalButton`, `HospitalTextBox`, `HospitalCardPanel`, `HospitalIcons`, `StatusBadge`), split-screen Patient Portal authentication (`PatientAuthSplitForm`, `PatientLoginForm`, `PatientRegisterForm`, `PatientResetPasswordForm`, `PatientPortalAuthService`), API-first patient login with `IsSessionModified` / `HasSessionModifiedAccount` session tracking so seeded IDs never bypass a reachable `HospitalApi` or drop `IPatientAssistantService`, `UiTheme.SuccessText` polish in `LoginForm`, the `$(ClientDistribution)` MSBuild condition fix in `src/UI/HospitalUsers.csproj`, and `CLIENT_DISTRIBUTION` gating of mock Register / Forgot Password / `DemoOtpCode` / demo hints.
- **High-DPI tests, file management & documentation:** Caps UI test window widths/heights to the screen working area for CI, fixes post-reorg paths in `scripts/Publish-Client.ps1`, `scripts/Publish-Launcher.ps1`, and `scripts/Start-InternetApp.ps1`, ignores `.scratch/` in `.gitignore`, aligns root and component `README.md` guides to the `src/`/`tests/`/`infra/`/`scripts/` layout, and bumps `API`, `UI`, `Shared`, `Launcher`, and `Audit_Evidence/HospitalEvidence` to `0.9.5`.

## Release 0.9.4

This release adds Observation access auditing, the independent `HospitalEvidence` service, durable rate-limit rejection summaries, operational alerts, and opaque public support details on top of 0.9.3, while removing the deprecated `UI-Preview` project and cleaning repository documentation and ignore rules.

- **Versioned Observation receipts ([ADR 0003](docs/adr/0003-require-a-receipt-for-every-observation-version.md)):** Enforces independent evidence receipts across current (`/records/{id}`), head (`/records/{id}/head`), and numbered version (`/records/{id}/versions/{number}`) encrypted Observation reads when `Clinical:Enabled` and `Audit:Enabled` are turned on, cooperating safely with 22-role `ScopedAuthority` (`ScopedAuthority.LockAtRelease`) and emergency reads. Metadata-only version history (`/records/{id}/versions`) requires both `Read` and `ReadHistory` without a receipt. Decision and outcome events distinguish requested version, resolved clinical version, and encryption policy version; expired vs revoked scoped assignments classify accurately (`grant_expired` vs `permission_missing`); and missing or inaccessible `ImagingStudy` reads return consistent `404 ACCESS_UNVERIFIED` denials excluded from Observation audit events.
- **Durable rate-limit rejection summaries ([ADR 0004](docs/adr/0004-summarize-overflow-rate-limit-rejections.md)):** Captures audited rate-limit rejections into a bounded individual queue (`Audit:RateLimit:MaxQueueDepth`, default `128`) and aggregates overflow counts by UTC interval without individual support IDs, returning `429 RATE_LIMITED` after durable local capture or `503 TEMPORARY_SERVICE_ERROR` on capture failure. Background evidence delivery runs with foreground-priority admission alongside authenticated `OpenProof` sealing, delivery checkpoints, renewable SQL owner leases (`dbo.RateLimitAuditOwners`), and fixed-size commit-slot reconciliation (`dbo.RateLimitCommitSlots`). Operational incident alerting (`Audit:Alerts:ObserveTimeoutMs`, default `250 ms`) remains separate from rate-limit summary accounting.
- **Independent evidence authority & verifier (`Audit_Evidence/HospitalEvidence/`):** Runs as a standalone mTLS service pinning separate `Submitter` and `Auditor` client certificates, signing rotatable HMAC-SHA256 receipts into `Audit_Evidence/HospitalEvidence/database/001-evidence.sql`. The read-only `AuditVerifier` CLI (`verify <from:O> <until:O>`) validates explicit `decision`, `outcome`, and `rate_limit_summary` event types, compares exact UTC timestamps and path-prefixed evidence URLs, and verifies closed summary counts and intervals without expecting individual outcomes.
- **SQL migrations & WinForms public support details:** Adds additive migrations `Database/010-clinical-record-access-events.sql` and `Database/011-rate-limit-rejection-audit.sql` with column-scoped `UPDATE` grants for `hospital_app`, local Docker SQL fixture scripts (`Initialize-AuditDevSql.ps1`, `Copy-AuditDevBaseline.ps1`, `Restore-AuditDevBaseline.ps1`), and opaque **Sao chép thông tin hỗ trợ** (`Code | RequestId | UTC`) dialogs across current and numbered Observation reads in `UI/`.
- **Codebase cleanup & packaging:** Deletes `UI-Preview/` and its CI steps, expands `.gitignore` to exclude AI/agent documentation and untracks legacy AI task notes and root student report files, updates component documentation links, and bumps solution packages (`API`, `UI`, `Launcher`, `Audit_Evidence/HospitalEvidence`) to `0.9.4`.

## Release 0.9.3

This release adds the Windows HL7 FHIR R4 Patient Portal dashboard and High-DPI responsive layout improvements from [PR #19](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/pull/19) on top of the 0.9.2 authority hierarchy and server-backed account management.

- Adds shared FHIR R4 `Patient` contracts and JSON serializer in `FHIR_R4/FhirPatientContracts.cs` (compiled into both `UI/HospitalUsers.csproj` and `API/HospitalApi.csproj`).
- Adds `PatientPortalForm` and updates `PatientLoginForm` to display personal FHIR R4 patient demographics, treatment and room-sensor summaries, consent controls, access history, and FHIR R4 JSON export using synthetic demo data (`PatientPortalService`), kept separate from staff SQL/JWT login and admin screens.
- Adds configurable `AppForm.SidebarCollapseWidth96` with `LogicalToDeviceUnits` scaling so forms collapse the sidebar cleanly on narrow windows and high-DPI displays.
- No database schema changes or breaking API changes from 0.9.2.

## Release 0.9.2

This release combines the 0.9.1 authority hierarchy with the Windows account-management dashboard. [PR #17](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/pull/17) introduced the hierarchy. [PR #18](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/pull/18) integrates the dashboard and its server-backed account actions.

- Open the private admin client with `HospitalUsers.exe --admin http://<server-tailscale-ip>:18082`. With scoped authority enabled, select a current account-management appointment. Its scope must cover every verified unit of the affected account.
- When upgrading scoped authority from 0.9.1, review existing hospital-wide appointments and confirm which holders should have a verified `*` scope in `ScopedAuthority:People`. A trusted root or verified Owner continuity record also establishes an existing Owner's authority. New bootstrap requests require `*`.
- Suspending an approved staff account withdraws access temporarily. Deletion requires scoped authority, ends access permanently, and preserves identity and audit history. Apply the updated `Database/005-account-csi.sql` constraint before using deletion on an existing 0.9.1 database. See the [account deletion](docs/adr/0001-preserve-staff-account-history-on-deletion.md) and [appointment protection](docs/adr/0002-revoke-protected-appointments-before-account-deletion.md) decisions.
- The live dashboard shows the signed-in administrator's recent account actions. In scoped mode it shows only actions recorded under the selected appointment. Apply the updated `Database/008-scoped-account-audit.sql` migration to enable this feed. The local `--admin-ui-preview` mode provides sample accounts and events. The Cloudflare branch preview serves a small HTTP Worker.
- The role seed requires an explicitly marked development or staging database. See the [role seed instructions](docs/ROLE-ACCOUNTS.md).

## 0.9.1: 22-role authority hierarchy, FHIR R4 / DICOM / ABAC_CP_ABE layout & dev role seed

Release **0.9.1** completes all 13 hospital authority hierarchy tickets (`ScopedAuthority:Enabled`, default `false`), reorganizes the repository into clean top-level component folders (`API/`, `UI/`, `FHIR_R4/`, `DICOM/`, `ABAC_CP_ABE/`, `Database/`, `Server/`, `Tunnel/`, `Launcher/`, `SmokeTest/`, `docs/`), adds append-only authority auditing (`Database/009-authority-audit.sql`), and provides a verified 23-account dev/staging seed covering all 22 roles ([docs/ROLE-ACCOUNTS.md](docs/ROLE-ACCOUNTS.md)).

The Windows x64 `HospitalLauncher.exe` continues to bundle `HospitalUsers.exe`, install per user under `%LOCALAPPDATA%\HospitalApp`, create a Desktop shortcut, and verify SHA-256 digests (`.\scripts\Publish-Launcher.ps1`; see [src/Launcher/HospitalLauncher/README.md](src/Launcher/HospitalLauncher/README.md)). The login screen checks API `/health` every 15 seconds.

> **Source-only release:** Because the repository is private, anonymous GitHub update checks cannot retrieve releases; build with an explicitly configured public release repository for live updates and never embed credentials in the launcher.

Nhánh hiện tại chứa ứng dụng desktop Windows Forms (`src/UI/`), máy chủ ASP.NET Core API (`src/API/`), thư viện dùng chung (`src/Shared/`), dịch vụ chứng thực độc lập (`src/Audit_Evidence/`), các module chuyên biệt `src/FHIR_R4/`, `src/DICOM/`, `src/ABAC_CP_ABE/`, trình khởi chạy (`src/Launcher/`), bộ kiểm thử cô lập & LocalDB (`tests/SmokeTest/`), migration & seed SQL (`Database/`), cấu hình server/tunnel/orthanc (`infra/`), script đóng gói/chạy (`scripts/`), bảng thuật ngữ (`GLOSSARY.md`) và tài liệu kỹ thuật (`docs/`).

> Giữ bí mật chuỗi kết nối database, mật khẩu SMTP, JWT signing key, device API key, tunnel token và tệp cấu hình cục bộ bên ngoài Git.

## Quản lý người dùng bệnh viện

NT106.R14 — ThS Lê Minh Khánh Hội.<br>
Nhóm: Nguyễn Đăng Khiêm (25520840),<br>
      Bùi Mạnh Khôi (25520887),<br>
      Nguyễn Lương Anh Khoa (25520871),<br>
      Lê Đăng Khoa (25520858).

#### Cấu trúc repository

| Thư mục | Nội dung |
| --- | --- |
| `src/API/` | ASP.NET Core API (`HospitalApi.csproj`), tổ chức theo các nhóm chức năng: `Authentication`, `Authorization`, `Clinical`, `Admin`, `Auditing`, `Devices`, `Infrastructure`, `CSI` và `PatientAssistant` (xác thực TOTP, JWT `SessionStore`, `AdminNetworkBoundary`, CSI theo phòng, FHIR R4 `Observation`, phân cấp 22 vai trò, kiểm toán Observation & `RateLimitRejectionAudit`, trợ lý bệnh nhân & định tuyến khoa) |
| `src/Shared/` | Dự án thư viện dùng chung (`Shared.csproj`): hợp đồng API/lâm sàng/bệnh nhân/CSI/danh mục khoa (`Contracts/`, `CSI/`), `UserRepository` (`Data/`), `PasswordHasher`/`CompactJwe` (`Security/`), `Cryptography/`, `FHIR/`, `Services/` và dữ liệu tham chiếu `patient-assistant-reference.json` |
| `src/Audit_Evidence/` | Dịch vụ chứng thực độc lập (`HospitalEvidence.csproj`): xác thực mTLS tách biệt chứng chỉ `Submitter` và `Auditor`, ký/kiểm tra biên nhận HMAC-SHA256 xoay vòng được, lưu trữ độc lập `001-evidence.sql` và CLI đối chiếu `AuditVerifier` |
| `src/UI/` | Ứng dụng Windows Forms (`HospitalUsers.csproj`) hỗ trợ High-DPI `PerMonitorV2`, tổ chức theo vai trò: `Shared/`, `Worker/`, `Admin/`, `Patient/` (`PatientAuthSplitForm`, `PatientLoginForm`, `PatientRegisterForm`, `PatientResetPasswordForm`, `PatientPortalForm`), `CSI/`, `UI/` (`UiTheme`, `HospitalButton`, `HospitalTextBox`, `HospitalCardPanel`, `HospitalIcons`, `StatusBadge`), `Policies/` và `Diagnostics/` |
| `src/FHIR_R4/` | Hợp đồng, bộ chuyển đổi và client FHIR R4 dùng chung (`FhirObservationContracts.cs`, `FhirPatientContracts.cs`, `FhirObservationService.cs`, `FhirClient.cs`) cho `Observation`, `Patient` và `ImagingStudy` |
| `src/DICOM/` | Thư viện DICOM (`Hospital.Imaging/`), công cụ nhập ảnh (`HospitalImagingImporter/`) và cấu hình plugin Orthanc |
| `src/ABAC_CP_ABE/` | Công cụ Go CP-ABE (`HospitalAbe/`) và lớp mã hóa phong bì AES-GCM/CP-ABE dùng chung (`ClinicalCryptography.cs`) |
| `src/Launcher/` | Trình khởi chạy & tự cập nhật Windows x64 (`HospitalLauncher/`) |
| `Database/` | Script cập nhật schema SQL Server (`002`–`011`, gồm `008-scoped-account-audit.sql`, `009-authority-audit.sql`, `010-clinical-record-access-events.sql` và `011-rate-limit-rejection-audit.sql`), công cụ Docker audit cục bộ (`Initialize-AuditDevSql.ps1`, `Copy-AuditDevBaseline.ps1`, `Restore-AuditDevBaseline.ps1`), seed tài khoản thử nghiệm 22 vai trò (`seed-role-accounts.sql`) và công cụ quản trị |
| `infra/` | Cấu hình và script triển khai: `infra/server/` (Ubuntu API, systemd, SMTP, role seed), `infra/tunnel/` (Cloudflare bootstrap tunnel) và `infra/orthanc/` (Orthanc lưu trữ mã hóa & gateway mTLS) |
| `scripts/` | Script đóng gói và chạy ứng dụng Windows (`Publish-Client.ps1`, `Publish-Launcher.ps1`, `Start-InternetApp.ps1`) |
| `tests/SmokeTest/` | Bộ kiểm thử cô lập & LocalDB (`HospitalApi.SmokeTests.csproj` — mặc định, `--all-hierarchy`, `--clinical-assignment`, `--audit-only`, `--rate-limit-sql Database`, `--verify-role-seed`, plus `CSI/` và `PatientAssistant/`), kiểm thử chứng thực độc lập (`EvidenceSmokeTests/`), kiểm thử WinForms (`ImagingSmokeTests/`) và script tích hợp SQL/UI (`Run-AuditMilestone.ps1`) |
| `docs/` | Tài liệu kiến trúc, CSI ([CSI.md](docs/CSI.md)), phân cấp thẩm quyền ([AUTHORITY-HIERARCHY.md](docs/AUTHORITY-HIERARCHY.md)), kiểm toán Observation & `HospitalEvidence` ([OBSERVATION-AUDIT-LOCAL.md](docs/OBSERVATION-AUDIT-LOCAL.md)), quyết định kiến trúc ([adr/](docs/adr)), danh bạ 23 tài khoản thử nghiệm 22 vai trò ([ROLE-ACCOUNTS.md](docs/ROLE-ACCOUNTS.md)) và hướng dẫn bổ nhiệm ([SCOPED-APPOINTMENTS.md](docs/SCOPED-APPOINTMENTS.md)) |

Ứng dụng sử dụng **SQL Server** chạy trên Ubuntu làm kho lưu trữ tài khoản, xác thực và bản ghi CSI. Chức năng chuyển đổi **FHIR R4 `Observation`** xử lý chuẩn hóa JSON trực tiếp trên tầng dịch vụ/API nên **không cần thêm database FHIR riêng**. Tệp PostgreSQL trong `reports/` chỉ là tài liệu tham khảo chuyển đổi, không phải database đang vận hành.

#### Chạy ứng dụng

Cài .NET 10 SDK trên Windows. Nếu dùng Visual Studio, cài thêm workload **.NET desktop development**. Mở PowerShell tại thư mục gốc của nhánh hiện tại và chạy:

```powershell
curl.exe --fail --show-error https://api.uitenglishclub.link/health
.\scripts\Start-InternetApp.ps1 -ApiUrl 'https://api.uitenglishclub.link'
```

Kết quả health cần có `"status":"ok"`. Script tự build và mở ứng dụng Windows Forms. Nếu không chỉ định URL, launcher dùng biến môi trường hoặc tệp `api-url.local.txt` nếu có, rồi mới dùng tên miền Cloudflare của nhóm. Đăng nhập bằng mã từ ứng dụng xác thực (Google/Microsoft Authenticator); xem [hợp đồng authenticator hiện tại](docs/AUTHENTICATOR.md). Các endpoint gửi/gửi lại email OTP cũ hiện trả về `410` và đã được thay bằng TOTP/recovery code.

- **Bản ZIP Windows x64** — Giải nén toàn bộ và chạy `HospitalUsers.exe`. Xem [hướng dẫn cho người dùng bản ZIP](docs/CLIENT-QUICKSTART.txt).
- **Chế độ quản trị qua mạng riêng Tailscale** — `HospitalUsers.exe --admin http://<SERVER_TAILSCALE_IP>:18082`.
- **Triển khai hoặc cập nhật server Ubuntu** — Xem [hướng dẫn SQL Server, SMTP, API và Cloudflare Tunnel](src/API/README.md#deploy-or-update-the-api-on-ubuntu).

Trong Visual Studio, mở `HospitalApp.slnx` (hoặc `src/UI/HospitalUsers.csproj`); chọn form và **View Designer** để chỉnh giao diện.

#### Kiểm thử

```powershell
dotnet build HospitalApp.slnx -c Release
dotnet build src/UI/HospitalUsers.csproj -c Release -p:ClientDistribution=true
dotnet run --project src/UI/HospitalUsers.csproj -c Release --no-build -- --admin-dashboard-test
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release --no-build
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release --no-build -- --all-hierarchy
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release --no-build -- --clinical-assignment
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release --no-build -- --audit-only
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release --no-build -- --rate-limit-sql Database
dotnet run --project tests/SmokeTest/EvidenceSmokeTests/HospitalEvidence.SmokeTests.csproj -c Release --no-build
dotnet run --project tests/SmokeTest/ImagingSmokeTests/HospitalUsers.ImagingSmokeTests.csproj -c Release --no-build -- --audit-support
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release --no-build -- --verify-role-seed .
git diff --check
```

Bộ kiểm thử hiện tại xác minh:
- **Build toàn solution (`HospitalApp.slnx`):** 10 project biên dịch Release với 0 lỗi, 0 cảnh báo.
- **Bản phát hành client (`-p:ClientDistribution=true`):** `src/UI/HospitalUsers.csproj` biên dịch 0 lỗi, 0 cảnh báo và loại bỏ các luồng mock Register / Forgot Password / `DemoOtpCode` / gợi ý tài khoản mẫu khỏi `PatientLoginForm`, `PatientResetPasswordForm` và `PatientPortalApiService`.
- **`tests/SmokeTest/HospitalApi.SmokeTests.csproj` (mặc định) & `--all-hierarchy` (8 suite):** JWT/TOTP, CSI, ranh giới mạng quản trị Tailscale, phân cấp 22 vai trò (`Acting`, kế nhiệm/khôi phục Owner, bàn giao, ca trực CSI, đọc khẩn cấp fail-closed, điều tra vụ việc & báo cáo che nhóm nhỏ, bảo trì Host/DB & ESP32, diễn tập rollback 2 nguồn grant).
- **`--clinical-assignment` & `--audit-only`:** vòng đời phân công đọc ảnh, biên nhận phiên bản Observation (`/records/{id}`, `/head`, `/versions/{number}`, danh sách metadata không cần biên nhận, phân loại `grant_expired`/`permission_missing`, từ chối đồng nhất `ImagingStudy`), hàng đợi giới hạn tốc độ & tổng hợp tràn (`429`/`503`, khôi phục sau khởi động lại) và cảnh báo vận hành giới hạn thời gian (`250 ms`).
- **`--rate-limit-sql Database` & `EvidenceSmokeTests`:** quyền `UPDATE` theo cột cho `hospital_app`, chạy thực thi với quyền `hospital_app`, khóa/lease chủ sở hữu, đối chiếu commit-slot kích thước cố định, biên nhận HMAC-SHA256 và đối chiếu chéo hai kho `rate_limit_summary`.
- **`ImagingSmokeTests -- --audit-support`, `--admin-dashboard-test` & `--verify-role-seed .`:** sao chép mã hỗ trợ công khai không lộ lý do nội bộ trong WinForms, nhật ký màn hình quản trị và 23 tài khoản thử nghiệm 22 vai trò.

Các kiểm thử bộ nhớ/LocalDB này không thay thế kiểm thử Docker/SQL Server staging thật với chứng chỉ mTLS trực tiếp (`SmokeTest/Run-AuditMilestone.ps1`), SMTP/Tailscale/Cloudflare hoặc phần cứng ESP32 thật.

## Phân cấp thẩm quyền toàn viện (22 vai trò & tài khoản thử nghiệm)

Khi bật `ScopedAuthority:Enabled=true` (mặc định `false`, yêu cầu bật kèm `Clinical:Phase2:Enabled=true` nếu dùng API lâm sàng), `HospitalApi` thực thi mô hình phân cấp **22 vai trò (`AuthorityRole`)** và **30 quyền (`AuthorityPower`)** với kiểm tra tách biệt nhiệm vụ (SoD), giới hạn phạm vi đơn vị và nhật ký append-only (`dbo.AuthorityAudit`). Xem kiến trúc đầy đủ tại [docs/AUTHORITY-HIERARCHY.md](docs/AUTHORITY-HIERARCHY.md).

### 5 nhóm vai trò và năng lực hệ thống

| Nhóm | Vai trò (`AuthorityRole`) | Năng lực chính |
| --- | --- | --- |
| **Quản trị & kế nhiệm** | `Owner`, `TransferVerifier`, `RecoveryAuthority`, `Administrator`, `Officer` | Bổ nhiệm/thu hồi theo phạm vi, bootstrap/chuyển giao có xác minh độc lập & khôi phục Owner 2 người kèm thu hồi phiên đặc quyền, kích hoạt độc lập (`Officer`), quản lý hàng chờ chuyển đổi & diễn tập rollback 2 nguồn grant (`/api/admin/authority/*`, `/api/admin/transition/*`). |
| **Lâm sàng bác sĩ** | `ClinicalLeader`, `ClinicalApprover`, `AttendingDoctor`, `ResidentDoctor` | Phê duyệt nhân sự lâm sàng, phân công độc lập từng quyền (`ReadImaging`, `Write`, `Read`, `Update`, `ReadHistory`), bàn giao chính xác/chồng lấn có giới hạn, chuyển giường không tự mở hồ sơ, ghi Observation theo phân công (`/api/clinical/*`, `/api/fhir/observations`). |
| **Điều dưỡng & CSI** | `DirectorOfNursing`, `WardNurseManager`, `ChargeNurse`, `StaffNurse` | Phân công ca trực theo phòng/khoa, bàn giao ca, ủy quyền `ChargeNurse` duyệt ca thay thường lệ, lọc CSI & ghi chú bàn giao phòng đúng cửa sổ ca (`/api/csi/rooms/{room}`, `/api/handoff/rooms/{room}`), đọc khẩn cấp <=30 phút fail-closed (`/api/clinical/emergency-access`). |
| **Giám sát & báo cáo** | `PrivacyOfficer`, `PrivacyAlternate`, `AccessAuditor`, `QualityAnalyst`, `ExecutiveViewer` | Điều tra theo vụ việc có thay thế xung đột lợi ích (`PrivacyAlternate`), phê duyệt đọc hồ sơ lâm sàng tách riêng, đọc audit định danh trong phạm vi vụ việc, báo cáo chất lượng & ban điều hành áp dụng che nhóm nhỏ + che bù trừ đồng nhất giữa hiển thị và xuất file (`/api/admin/oversight/*`, `/api/admin/reports/*`). |
| **Kỹ thuật & ESP32** | `ItManager`, `ServerAdministrator`, `DatabaseAdministrator`, `DeviceTechnician` | Cửa sổ bảo trì tách biệt tài khoản định danh Host vs Database, chẩn đoán che dữ liệu, phê duyệt độc lập từ `PrivacyOfficer` khi cần tiếp cận dữ liệu định danh, đăng ký/xoay khóa SHA-256/ngừng hoạt động và đổi phòng ESP32 có xác nhận độc lập từ phòng đích (`/api/admin/maintenance/*`, `/api/admin/devices/*`). |

### Tài khoản thử nghiệm Dev / Staging (23 tài khoản cho đủ 22 vai trò)

> **Cảnh báo:** Chỉ dùng cho môi trường dev/staging cục bộ — **tuyệt đối không dùng các mật khẩu hoặc root GUID này trên production**. Chi tiết từng quyền/hạn chế SoD và hướng dẫn ghép TOTP (`issue-authenticator.py`) xem tại [docs/ROLE-ACCOUNTS.md](docs/ROLE-ACCOUNTS.md).

- **SQL Seed (idempotent, PBKDF2-SHA256 600.000 vòng):** [Database/seed-role-accounts.sql](Database/seed-role-accounts.sql)
- **Script sinh SQL & JSON cấu hình:** [infra/server/seed-role-accounts.py](infra/server/seed-role-accounts.py)
- **Mẫu cấu hình `ScopedAuthority` (People + 6 Roots + Rooms):** [infra/server/scoped-authority.roles.example.json](infra/server/scoped-authority.roles.example.json)

| Mã tài khoản (`StaffId`) | Mật khẩu Dev/Staging | `AuthorityRole` | Phạm vi |
| --- | --- | --- | --- |
| `BV-OWN01` | `Hsp!2026#K01mQ` | `Owner` *(Root)* | `*` |
| `BV-TVR01` | `Hsp!2026#K02mQ` | `TransferVerifier` *(Root)* | `*` |
| `BV-REC01`, `BV-REC02` | `Hsp!2026#K03mQ`, `Hsp!2026#K04mQ` | `RecoveryAuthority` *(2 Roots)* | `*` |
| `BV-ADM01`, `BV-OFC01` | `Hsp!2026#K05mQ`, `Hsp!2026#K06mQ` | `Administrator`, `Officer` | `Imaging`, `WardA` |
| `BV-CLD01`, `BV-CAP01`, `BV-DOC01`, `BV-RES01` | `Hsp!2026#K07mQ` – `Hsp!2026#K10mQ` | `ClinicalLeader` *(Root)*, `ClinicalApprover`, `AttendingDoctor`, `ResidentDoctor` | `Imaging` |
| `BV-DON01`, `BV-WNM01`, `BV-CNU01`, `BV-SNU01` | `Hsp!2026#K11mQ` – `Hsp!2026#K14mQ` | `DirectorOfNursing` *(Root)*, `WardNurseManager`, `ChargeNurse`, `StaffNurse` | `WardA` |
| `BV-PRV01`, `BV-PAL01`, `BV-AUD01`, `BV-QAN01`, `BV-EXV01` | `Hsp!2026#K15mQ` – `Hsp!2026#K19mQ` | `PrivacyOfficer`, `PrivacyAlternate`, `AccessAuditor`, `QualityAnalyst`, `ExecutiveViewer` | `*` |
| `BV-ITM01`, `BV-SRV01`, `BV-DBA01`, `BV-DEV01` | `Hsp!2026#K20mQ` – `Hsp!2026#K23mQ` | `ItManager`, `ServerAdministrator`, `DatabaseAdministrator`, `DeviceTechnician` (`WardA`) | `*` / `WardA` |

## Trạng thái hiện tại (`main`)

- **Xác thực & phiên:** TOTP RFC 6238 và recovery code là luồng xác thực hiện tại; hồ sơ trên `MainForm` hỗ trợ **Tải lại trạng thái** giúp người dùng `PENDING` thấy ngay khi được duyệt thành `APPROVED` mà không cần đăng xuất lại.
- **Quản trị & ranh giới mạng:** Tuyến `/admin` và `/api/admin` chỉ truy cập qua mạng riêng Tailscale (`AdminNetworkBoundary`); màn hình `AdminForm` có nút **Quay lại** (khi mở từ `MainForm`) hoặc **Đăng xuất** (khi chạy `--admin`).
<!-- v0.9.0 - Loai bo duong dan JWT/SQL truc tiep tren desktop; client chi giao tiep voi HospitalApi -->
- **Client chỉ kết nối API (v0.9.0):** `HospitalUsers` không còn đường dẫn đăng nhập/quản trị SQL trực tiếp hay JWT cục bộ; mọi phiên đều qua `HospitalApi` (JWT + TOTP). `AdminForm` mở bằng API và tài khoản admin chỉ có quyền quản trị (phê duyệt / tạm khóa tài khoản), không truy cập toàn bộ dữ liệu. Lệnh `--self-test` đã bị xóa; `HospitalApi.SmokeTests` đảm nhận kiểm tra session/JWT.
- **Tương thích độ phân giải & High-DPI:** Toàn bộ `HospitalUsers` bật `PerMonitorV2`, cửa sổ cho phép phóng to/co giãn trong vùng làm việc của từng màn hình (`AppForm`), khắc phục tình trạng giao diện bị thu nhỏ/dồn chữ trên các độ phân giải và tỷ lệ scale Windows khác nhau.
- **CSI & FHIR R4:** Đã có endpoint tiếp nhận CSI thiết bị (`/api/csi/records`, `/api/FhirObservation/receive-csi`), đọc CSI theo phòng (`/api/csi/rooms/{room}`) và luồng Bác sĩ gửi quan sát bệnh nhân chuẩn FHIR R4 (`/api/fhir/observations`, `PatientObservationForm`). Kết nối phần cứng ESP32 thực tế vẫn được tách thành lớp thiết bị độc lập qua API key.

## Lịch sử phiên bản (Changelog)

Lịch sử các thay đổi từ khi khởi tạo dự án đến hiện tại, đánh số phiên bản bắt đầu từ **`v0.0.0`** dựa trên lịch sử commit của repository:

| Phiên bản | Ngày | Commit tham chiếu | Nội dung thay đổi |
| --- | --- | --- | --- |
| **v0.0.0** | 2026-10-09 | `42947cf`, `3436778` | Khởi tạo repository và ứng dụng Windows Forms `HospitalUsers`: mô hình `User`, kết nối SQL `UserRepository`, kiểm thử nội bộ `SelfTest`, cùng bộ form nền tảng (`AppForm`, `LoginForm`, `RegisterForm`, `MainForm`, `AdminForm`). |
| **v0.1.0** | 2026-10-10 – 2026-10-11 | `b6e2044`, `a679658` | Bổ sung project giao diện thử nghiệm `UI-Preview` (`HospitalManagement`, `ThemeControls`) và tài liệu giải thích kiến trúc WinForms ban đầu. |
| **v0.2.0** | 2026-10-12 | `3249a39` | Khởi tạo dự án backend `HospitalApi` (ASP.NET Core HTTPS API, `SessionStore`), bộ kiểm thử `HospitalApi.SmokeTests`, script chạy dịch vụ/tunnel trên Ubuntu và chế độ kết nối Internet trên `HospitalUsers`. |
| **v0.3.0** | 2026-10-13 | `c99f2b5`, `d65428b` | Thêm luồng khôi phục mật khẩu bằng OTP (`OtpStore`, `OtpAuthService`), workflow CI (`.github/workflows/ci.yml`), quy trình đóng gói bản client, kiểm thử UI-SQL và báo cáo/bằng chứng kiểm thử tiếng Việt. |
| **v0.4.0** | 2026-10-23 – 2026-10-31 | `7cc1dd2`, `c05508d`, `783abbf`, `4239886`, `88b5c46` | Hoàn thiện bố cục `UI-Preview`, bổ sung tài liệu rà soát (`docs/PROJECT-REVIEW.md`) và hướng dẫn phát triển dự án (`reports/`), chỉnh định dạng thông tin nhóm và hợp nhất vào repository tổ chức. |
| **v0.5.0** | 2026-11-07 | `ba7727c` (#1) | Bổ sung trang HTML hiển thị trạng thái API công khai tại route `/`. |
| **v0.5.1** | 2026-11-10 | `7bb184d` (#2) | Cập nhật cấu hình mặc định ứng dụng client trỏ về tên miền Cloudflare API ổn định (`https://api.uitenglishclub.link`). |
| **v0.5.2** | 2026-11-10 | `a071704` (#3) | Cập nhật đồng bộ tài liệu hướng dẫn triển khai máy chủ với Cloudflare Tunnel. |
| **v0.6.0** | 2026-11-14 | `e61b2c2`, `959f6f9` | Bổ sung đóng gói client độc lập (`Publish-Client.ps1`), nâng cấp 2FA sang ứng dụng Authenticator TOTP RFC 6238 và recovery code (`AuthenticatorForm`, `AuthenticatorService`; thay email OTP cũ trả về `410`), khóa bề mặt quản trị `/admin` & `/api/admin` trong mạng riêng Tailscale (`AdminNetworkBoundary`), bổ sung smoke tests và tài liệu `docs/ADMIN-ACCESS-*`. |
| **v0.6.1** | 2026-11-14 – 2026-11-15 | `dcfc7b9`, `6f3be1d`, `721a6fa`, `796c763`, `12ed5da`, `2ecc2e3` (#4) | Tích hợp hoàn chỉnh vòng đời phiên JWT (`TokenVersion`, tạm khóa/mở khóa/thu hồi phiên), phân phòng quản lý cho Điều dưỡng (`ManagedRoom`), hợp đồng & API thu nhận/đọc CSI (`POST /api/csi/records`, `GET /api/csi/rooms/{room}`), migration SQL (`004-authenticator.sql`, `005-account-csi.sql`), `AuthenticatorUiTest` và mở rộng smoke/SQL tests. |
| **v0.7.0** | 2026-11-15 | `0118649` | Triển khai chuyển đổi dữ liệu Wi-Fi CSI sang chuẩn **FHIR R4 `Observation`** (`FhirObservationService`, `FhirObservationContracts`, route `POST /api/FhirObservation/receive-csi` xác thực bằng khóa thiết bị, không dùng DB riêng cho FHIR) và bổ sung `SmokeTestImageWriter` tạo ảnh PNG báo cáo kết quả smoke test. |
| **v0.8.0** | 2026-11-15 | `aee6444`, `6fa4c7d`, `ef28f95` (#5) | - Bật DPI `PerMonitorV2` và thiết kế lại khả năng co giãn theo độ phân giải/vùng làm việc (`AppForm`, `AuthenticatorForm`, `AdminForm`, `MainForm`, `LoginForm`, `RegisterForm`, `ConfidentialityForm`) khắc phục lỗi giao diện bị thu nhỏ/cắt chữ.<br>- Thêm nút **Tải lại trạng thái** trên `MainForm` và nâng cấp phiên một lần (`PENDING -> APPROVED`) khi admin phê duyệt mà không cần đăng xuất lại.<br>- Thêm chức năng **Gửi quan sát bệnh nhân (FHIR)** (`PatientObservationForm`, `POST /api/fhir/observations`) dành riêng cho **Bác sĩ (`Doctor`)** đã được duyệt (kèm tải CSI phòng, xem trước và sao chép JSON FHIR R4).<br>- Thêm nút **Quay lại** / **Đăng xuất** trên màn hình quản trị `AdminForm`.<br>- Bổ sung chú thích tiếng Việt không dấu, mở rộng smoke/self-test lên 141 + 97 checks và hợp nhất vào `main` qua PR #5. |
| **v0.8.1** | 2026-11-15 | `eb63712` | Xóa thư mục `postman/globals` dư thừa trên `main` và cập nhật bảng lịch sử phiên bản (`v0.0.0`–`v0.8.1`) trong `README.md`. |
| **v0.8.2** | 2026-11-15 | PR phát hành | Khóa đăng nhập 5 phút sau 5 lần sai mật khẩu hoặc TOTP, mã hóa JWT bằng JWE AES-256-GCM và cập nhật giao diện quản trị, giám sát CSI và cổng bệnh nhân minh họa. |
| **v0.8.3** | 2026-11-16 | `release/0.8.3-launcher-and-auto-update` | Launcher Windows x64 chua san client, ho tro cap nhat tu GitHub Releases va kiem tra SHA-256, tao shortcut Desktop, hien thi trang thai ket noi API. |
| **v0.9.0** | 2026-11-21 | `release/0.9.0-legacy-desktop-jwt-cleanup` (#13) | Loại bỏ đường dẫn xác thực desktop cũ (JWT cục bộ + SQL trực tiếp): xóa `SelfTest.cs`, `DiagnosticAuthService.cs` và lệnh `--self-test`; thêm `Diagnostics/TestAuthService.cs` (test-only `IAuthService`, token mờ) và rewire `SqlIntegrationTest`/`UiWorkflowTest`; `MainForm.OpenAdmin` chỉ gọi API, xóa constructor SQL trực tiếp của `AdminForm`, admin chỉ quyền quản trị tài khoản; `LoginForm` bỏ nhánh `AuthService` cục bộ; untrack `reports/`; re-seal `AuthService`, `Repository`/`Failure` thành private; đồng bộ README và `docs/ADMIN-ACCESS-*`; `.gitignore` track lại `docs/` để commit báo cáo phiên bản. Kiểm thử: build 0 lỗi, smoke 161 checks pass, `git diff --check` clean. Chi tiết: `docs/REPORT-v0.9.0-legacy-desktop-jwt-cleanup.md`. |
| **v0.9.1** | 2026-12-02 | `release/0.9.1-authority-hierarchy-and-layout` | Hoàn thiện toàn bộ 13 ticket phân cấp thẩm quyền 22 vai trò / 30 quyền (`ScopedAuthority:Enabled`, mặc định `false`): bổ nhiệm/ủy quyền/`Acting`, kế nhiệm & khôi phục Owner 2 người, bàn giao bệnh nhân & ghi Observation theo phân công, ca trực CSI điều dưỡng, đọc khẩn cấp fail-closed <=30 phút, điều tra vụ việc & báo cáo che nhóm nhỏ, bảo trì Host/DB & vòng đời/đổi phòng ESP32, chuyển đổi & diễn tập rollback 2 nguồn grant; thêm migration `008`/`009` (`dbo.AuthorityAudit`), bộ seed 23 tài khoản dev/staging cho đủ 22 vai trò (`Database/seed-role-accounts.sql`, `Server/seed-role-accounts.py`, `docs/ROLE-ACCOUNTS.md`); chuẩn hóa cấu trúc thư mục (`API/`, `UI/`, `FHIR_R4/`, `DICOM/`, `ABAC_CP_ABE/`, `Database/`, `Server/`, `Tunnel/`, `Launcher/`, `SmokeTest/`, `docs/`) kèm `README.md` cho mọi thư mục và `HospitalApp.slnx`. Kiểm thử: 7/7 project build Release 0 cảnh báo/0 lỗi, `--all-hierarchy` (482 checks), `--clinical-assignment` (105), `--clinical-tool` (259), `--dicom-release-sql` (31 LocalDB), `--verify-role-seed` (23 tài khoản / 22 vai trò) và `ImagingSmokeTests` (16 WinForms) đều đạt. |
| **v0.9.2** | 2026-12-11 | [PR #18](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/pull/18) | Tích hợp bảng quản trị tài khoản theo phạm vi. Thu hồi quyền đọc khẩn cấp theo đơn vị và ghi nhật ký cùng giao dịch. Yêu cầu phạm vi toàn viện tường minh khi bổ nhiệm và đánh dấu môi trường trước khi nạp tài khoản thử. |
| **v0.9.3** | 2026-12-11 | `343ef0d` ([#19](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/pull/19)) | Bổ sung cổng bệnh nhân HL7 FHIR R4 (`PatientPortalForm`, cập nhật `PatientLoginForm`, hợp đồng dùng chung `FHIR_R4/FhirPatientContracts.cs`) và cải thiện co giãn High-DPI với `SidebarCollapseWidth96`. |
| **v0.9.4** | 2026-12-12 | `release/0.9.4-observation-audit-evidence` | Triển khai kiểm toán truy cập Observation trên bản hiện tại, bản mới nhất và từng phiên bản đánh số ([ADR 0003](docs/adr/0003-require-a-receipt-for-every-observation-version.md)), hàng đợi từ chối rate-limit bền vững & tóm tắt tràn theo khoảng UTC ([ADR 0004](docs/adr/0004-summarize-overflow-rate-limit-rejections.md)), dịch vụ chứng thực độc lập `HospitalEvidence` (mTLS, HMAC-SHA256, CLI `verify`), cảnh báo vận hành giới hạn thời gian, migration `010`–`011`, nút sao chép mã hỗ trợ công khai WinForms, xóa `UI-Preview/` và dọn `.gitignore`/tài liệu cũ. |
| **v0.9.5** | 2026-12-22 | `release/0.9.5` ([#22](https://github.com/Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32/pull/22)) | Tái cấu trúc repository (`src/`, `tests/`, `infra/`, `scripts/`, trích xuất `src/Shared/Shared.csproj`), bổ sung module CSI (`docs/CSI.md`) và Patient Assistant kèm định tuyến khoa tiếng Việt; thiết kế lại giao diện `HospitalUsers` (`UiTheme`, `Hospital*` controls) và bộ xác thực cổng bệnh nhân (`PatientAuthSplitForm`, đăng nhập API-first + `IsSessionModified`, sửa điều kiện `$(ClientDistribution)` trong `src/UI/HospitalUsers.csproj`, chặn luồng mock/OTP trong bản `CLIENT_DISTRIBUTION`, thay màu xanh cứng trong `LoginForm` bằng `UiTheme.SuccessText`); cập nhật script đóng gói/chạy, `.gitignore` (`.scratch/`), đồng bộ README các thư mục và nâng version 5 package lên `0.9.5`. |

#### Báo cáo và học tập

- [Rà soát dự án](docs/PROJECT-REVIEW.md).
- [Thuật ngữ miền hệ thống](GLOSSARY.md).

> Lưu ý: Thư mục `reports/`, tài liệu sinh bởi công cụ AI và các tệp báo cáo cục bộ được liệt kê trong `.gitignore` và không nằm trong Git.
<!-- v0.9.0 - Untrack reports/ khoi repository, file van con tren disk -->
- [Quy tắc mỗi commit push trên một nhánh mới](CONTRIBUTING.md).

Trên nhánh này, `src/UI/` (`HospitalUsers.csproj`) là ứng dụng desktop nghiệp vụ chính.

## Organization collaboration and policy

Use `docs/` and `reports/` for reviewed project documentation, requirements,
policy decisions, and test evidence. Keep implementation changes in the
appropriate application or API project and document cross-cutting changes
there. The ESP32 CSI work should be added as a separate, clearly documented
integration surface so that existing hospital workflows remain reproducible.

See [CONTRIBUTING.md](CONTRIBUTING.md) for repository contribution and branch
guidance.
