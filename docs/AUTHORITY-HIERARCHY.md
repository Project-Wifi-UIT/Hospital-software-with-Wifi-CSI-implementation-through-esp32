# Phân cấp thẩm quyền toàn viện Hospital App (13 Tickets)

Tài liệu này tổng hợp mô hình phân cấp thẩm quyền theo phạm vi đơn vị (`ScopedAuthority`), các tuyến API bổ sung, migration cơ sở dữ liệu và bộ kiểm thử tự động hoàn thiện toàn bộ 13 hạng mục trong `remaining-hierarchy`.

## Tổng quan cờ cấu hình

| Khóa cấu hình | Mặc định | Mục đích |
| --- | --- | --- |
| `ScopedAuthority:Enabled` | `false` | Bật mô hình bổ nhiệm theo phạm vi, kế nhiệm Owner, bàn giao, ca điều dưỡng, khẩn cấp, giám sát, bảo trì, vòng đời ESP32 và chuyển đổi. |
| `Clinical:Phase2:Enabled` | `false` | Bắt buộc bật cùng `ScopedAuthority:Enabled` khi `Clinical:Enabled=true`. |
| `ScopedAuthority:MaxHandoverOverlapMinutes` | `60` | Giới hạn thời gian chồng lấn tối đa (1–240 phút) khi bàn giao bệnh nhân hoặc ca trực phòng. |
| `ScopedAuthority:MinimumClientVersion` | *(tùy chọn)* | Nếu cấu hình (ví dụ `0.9.0`), các tuyến quản trị/grant cũ nhận `426 Upgrade Required` khi header `X-Hospital-Client-Version` thiếu hoặc cũ hơn, trong khi `/api/me`, `/api/auth/*` và `/api/imaging/*` tiếp tục hoạt động. |
| `ScopedAuthority:AllowLegacyKeyOnlyObservation` | `false` | Cho phép `POST /api/FhirObservation/receive-csi` chấp nhận khóa thiết bị hợp lệ còn hoạt động không kèm `X-Device-Id` từ `DeviceRegistry`. |
| `Classroom:DirectSqlEnabled` | `false` | Bị chặn ngay lúc khởi động (`InvalidOperationException`) nếu đặt `true` chung với `ScopedAuthority:Enabled=true`. |
| `ScopedAuthority:Rooms:<room>` | — | Ánh xạ tên phòng CSI chính tắc sang `OrganizationScope` của khoa/đơn vị. |
| `ScopedAuthority:People:<StaffId>` | — | Danh bạ nhân sự đã xác minh (`AccountId`, `Scopes`). |
| `ScopedAuthority:Roots:<guid N>` | — | Bổ nhiệm gốc khởi tạo ban đầu (`Owner`, `ClinicalLeader`, `DirectorOfNursing`, `TransferVerifier`, `RecoveryAuthority`). |

## Danh mục 22 vai trò và 30 quyền (`AuthorityPower`)

Xem danh sách 23 tài khoản thử nghiệm (`StaffId`, mật khẩu, cấu hình và chi tiết quyền/hạn chế của từng vai trò) tại [Danh bạ tài khoản & quyền 22 vai trò](ROLE-ACCOUNTS.md).

- **Quản trị & kế nhiệm**: `Owner` (`AppointAdmin`, `ManageAccounts`, `TransferOwner`, `AppointOversight`, `AppointTechnical`, `AppointLeaders`, `ManageTransition`), `TransferVerifier` (`VerifyOwnerTransfer`), `RecoveryAuthority` (`RecoverOwner`), `Administrator` (`AppointOfficer`, `ManageAccounts`, `ManageTransition`), `Officer` (`Activate`).
- **Lâm sàng bác sĩ**: `ClinicalLeader` (`AppointClinical`, `Sponsor`, `ConfirmRoomRemap`, `ReviewEmergency`, `EmergencyRead`), `ClinicalApprover` (`ApproveImaging`, `ApprovePersonnel`), `AttendingDoctor` & `ResidentDoctor` (`Sponsor`, `WriteObservation`, `EmergencyRead`).
- **Điều dưỡng & CSI**: `DirectorOfNursing` (`AppointNursing`, `SponsorNursing`, `ApproveNursing`, `ConfirmRoomRemap`, `EmergencyRead`), `WardNurseManager` (`SponsorNursing`, `ApproveNursing`, `ConfirmRoomRemap`, `EmergencyRead`), `ChargeNurse` (`SponsorNursing`, `ApproveNursing`, `EmergencyRead` — chỉ duyệt ca thay thường lệ khi có `Delegation` tường minh), `StaffNurse` (`EmergencyRead`).
- **Giám sát & báo cáo**: `PrivacyOfficer` & `PrivacyAlternate` (`AuthorizeInvestigation`, `ReviewEmergency`), `AccessAuditor` (`AuditAccess`), `QualityAnalyst` (`ViewAggregate`), `ExecutiveViewer` (`ViewExecutiveSummary`).
- **Kỹ thuật & thiết bị**: `ItManager` (`AuthorizeMaintenance`), `ServerAdministrator` (`MaintainHost`), `DatabaseAdministrator` (`MaintainDatabase`), `DeviceTechnician` (`ManageDevices`).

Loại bổ nhiệm (`AuthorityKind`) gồm `Appointment`, `Delegation` và `Acting` (bắt buộc `ValidFrom`, `ValidUntil`, `Reason`).

## Các nhóm tuyến mới và kiểm soát

1. **Bổ nhiệm & kế nhiệm Owner (`/api/admin/authority`)**:
   - `GET /appointments`, `GET /appointments/{id}`, `POST /appointments`, `POST /appointments/{id}/{approve|activate|revoke}` ([ScopedAuthorityEndpoints.cs](../HospitalApi/ScopedAuthorityEndpoints.cs), [ScopedAuthority.cs](../HospitalApi/ScopedAuthority.cs)).
   - `GET /owner`, `POST /owner/bootstrap`, `POST /owner/transfers`, `POST /owner/transfers/{id}/verify`, `POST /owner/recoveries`, `POST /owner/recoveries/{id}/approve` ([OwnerContinuityEndpoints.cs](../HospitalApi/OwnerContinuityEndpoints.cs)) — thu hồi nguyên tử phiên đặc quyền Owner cũ (`TokenVersion++` + `SecurityAuditLogs.AppointmentId`) và ghi `dbo.AuthorityAudit`.
2. **Bàn giao bệnh nhân & ghi Observation theo phân công (`/api/clinical/patients/{patientId}` & `/api/fhir`)**:
   - Phân công/bàn giao độc lập từng quyền (`ReadImaging`, `Write`, `Read`, `Update`, `ReadHistory`): `care-assignments/{id}/{sponsor|approve|activate}`, `handovers/{id}/{sponsor|approve|activate}`, `bed-transfer` (không tự mở hồ sơ), `care-teams/{teamId}/assignments/{batchId}/{sponsor|approve|activate}` ([CareAssignmentEndpoints.cs](../HospitalApi/CareAssignmentEndpoints.cs)).
   - `POST /api/fhir/observations` và `POST /api/clinical/observations` bắt buộc phân công `Write` còn hiệu lực ([OperationsEndpoints.cs](../HospitalApi/OperationsEndpoints.cs), [ClinicalEndpoints.cs](../HospitalApi/ClinicalEndpoints.cs)).
3. **Ca trực điều dưỡng, CSI & truy cập khẩn cấp (`/api/clinical`, `/api/csi`, `/api/handoff`, `/api/admin/oversight/emergency-alerts`)**:
   - Ca trực CSI theo phòng: `POST /api/clinical/rooms/{room}/shift-assignments/{id}/{op}`, `POST /api/clinical/rooms/{room}/handovers/{id}/{op}` ([NursingShiftEndpoints.cs](../HospitalApi/NursingShiftEndpoints.cs)); lọc `GET /api/csi/rooms/{room}` và `/api/handoff/rooms/{room}` đúng cửa sổ `[StartsAt, EndsAt)` hoặc `HandoverEndsAt`.
   - Khẩn cấp chỉ đọc tối đa 30 phút (cấm `/extend` -> `403`, `/revoke`, cảnh báo & rà soát 24 giờ, leo thang quá hạn, chặn `503` fail-closed nếu không ghi được audit) ([EmergencyAccessEndpoints.cs](../HospitalApi/EmergencyAccessEndpoints.cs)).
4. **Điều tra & báo cáo tổng hợp (`/api/admin/oversight/cases`, `/api/admin/reports`)**:
   - Mở/đóng vụ việc, kiểm tra xung đột (`ImplicatedStaffIds`), phê duyệt đọc dữ liệu lâm sàng tách riêng, đọc audit định danh theo phạm vi vụ việc và xuất báo cáo ([OversightEndpoints.cs](../HospitalApi/OversightEndpoints.cs)).
   - Báo cáo chất lượng/ban điều hành áp dụng che nhóm nhỏ và che bù trừ (`ApplyDisclosure`) đồng nhất giữa màn hình hiển thị và file xuất.
5. **Bảo trì & vòng đời thiết bị ESP32 (`/api/admin/maintenance`, `/api/admin/devices`)**:
   - Tách riêng tài khoản định danh Host (`ServerAdministrator`) và Database (`DatabaseAdministrator`), chế độ mặc định `MetadataOnly`/`SyntheticOrMasked`, yêu cầu phê duyệt độc lập của `PrivacyOfficer`/`PrivacyAlternate` cho `identifiable-data` ([MaintenanceEndpoints.cs](../HospitalApi/MaintenanceEndpoints.cs)).
   - Đăng ký thiết bị gắn một đơn vị/phòng, xoay khóa SHA-256, ngừng hoạt động (`retire`), chẩn đoán, đề xuất đổi phòng và xác nhận độc lập từ người có quyền `ConfirmRoomRemap` ở phòng đích; đóng binding cũ đúng thời điểm `EffectiveAt` ([DeviceLifecycleEndpoints.cs](../HospitalApi/DeviceLifecycleEndpoints.cs)).
6. **Chuyển đổi, tương thích & diễn tập rollback (`/api/admin/transition`, `/api/me`, `/api/FhirObservation/receive-csi`)**:
   - Đánh giá hàng loạt (`POST /assess`), hàng chờ (`GET /inventory`, `POST /accounts/{staffId}/queue`, `POST /accounts/{staffId}/verify`), giữ nguyên danh tính và MFA (`IAuthenticatorRepository`), báo trạng thái `transitionStatus` trên `GET /api/me` và khóa các quyền nghiệp vụ trong lúc chờ xác minh ([TransitionEndpoints.cs](../HospitalApi/TransitionEndpoints.cs)).
   - Mang sang thiết bị một phòng (`POST /devices/{deviceId}/carry-forward`), chặn thiết bị đa phòng/chưa rõ đơn vị (`409`).
   - Kiểm tra cả hai nguồn grant cũ (`ClinicalPatientState.Grants` và `Clinical:Patients:*:Grants`) qua `GET /rollback-audit` và dọn grant lưu trong workflow qua `POST /rollback-remediate`.

## Migration cơ sở dữ liệu

- [008-scoped-account-audit.sql](../database/008-scoped-account-audit.sql): thêm cột `SecurityAuditLogs.AppointmentId` (và cập nhật khóa thẩm quyền).
- [009-authority-audit.sql](../database/009-authority-audit.sql): tạo bảng append-only `dbo.AuthorityAudit` (`GRANT INSERT`, `DENY SELECT, UPDATE, DELETE, ALTER TO hospital_app`).
- Manifest triển khai được đồng bộ trong [deploy-authenticator.py](../HospitalApi/deployment/deploy-authenticator.py) (`002` đến `009`).

## Lệnh kiểm chứng cục bộ

```powershell
dotnet build HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release --no-build -- --all-hierarchy
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release --no-build -- --clinical-assignment
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release --no-build -- --clinical-tool test-output/scoped-authority/hospital-abe.exe --output test-output/scoped-authority/smoke
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release --no-build -- --dicom-release-sql database
dotnet run --project HospitalUsers.ImagingSmokeTests/HospitalUsers.ImagingSmokeTests.csproj -c Release
```
