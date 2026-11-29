# Bảo vệ hồ sơ FHIR và ảnh DICOM

Trong WinForms, bác sĩ chọn **Imaging Studies** để tra cứu lần chụp hoặc mở **Gửi quan sát bệnh nhân (FHIR)** rồi chọn **Hồ sơ bảo mật** để làm việc với hồ sơ. Hai màn hình dùng cùng phiên TOTP và JWE. API kiểm tra tài khoản bác sĩ, đồng ý điều trị và phân công còn hạn cho đúng thao tác. WinForms dùng khóa CP-ABE của bác sĩ để mở DEK và giải mã gói AES-GCM trên máy bác sĩ.

## Cấp khóa và khai báo quyền

1. Dùng Go để chạy `go build -trimpath -o ../artifacts/hospital-abe.exe .` trong `HospitalAbe` trên Windows. Tạo thư mục `artifacts/` trước khi build. Trên Linux, dùng tên `hospital-abe`. Trên máy bác sĩ, đặt chương trình cạnh `HospitalUsers.exe` hoặc đặt đường dẫn đầy đủ qua `HOSPITAL_ABE_TOOL`.
2. Dùng các lệnh sau trên máy của bên cấp khóa. Lưu tệp trong thư mục riêng có quyền truy cập giới hạn. Chép khóa công khai sang API và Orthanc. Cấp khóa bác sĩ riêng cho từng người qua kênh bảo mật. Giữ khóa chủ tại máy cấp khóa.

   ```text
   hospital-abe setup authority-public.abe.key authority-master.abe.key
   hospital-abe issue-doctor authority-master.abe.key doctor.abe.key observation:275d6b97e4994d0ca2fe457009d256aa imaging:275d6b97e4994d0ca2fe457009d256aa
   hospital-abe issue-archive authority-master.abe.key archive.abe.key
   ```

3. Sao chép `HospitalApi/deployment/clinical-access.example.json` thành `clinical-access.local.json` ở nơi riêng. Với mỗi bệnh nhân, khai báo `HospitalPatientId` và `DisplayName` dùng ở màn hình ảnh, `PatientId` là mã logic FHIR Patient, `DicomPatientId` theo tag PatientID của ảnh và `Scope` là GUID dạng 32 ký tự thường. Khi thiếu `HospitalPatientId`, API dùng `PatientId` để tương thích cấu hình cũ. Dùng cùng tệp ánh xạ cho API và Orthanc. Giữ `Scope` đã cấp cho bệnh nhân. `Grants` trong tệp là phân công ban đầu. Phân công do quản trị viên cập nhật qua API có hiệu lực từ SQL Server.

## Quản lý quyền, bản đính chính và bàn giao ca

Áp dụng `database/006-hospital-workflow.sql` sau các migration hiện có. Bảng `dbo.HospitalWorkflowState` lưu quyền, nhật ký thay đổi quyền, danh mục hồ sơ, con trỏ phiên bản, trạng thái đổi khóa và ghi chú bàn giao. Có thể đặt `Workflow__LocalPath` đến một tệp riêng để thử bằng một tiến trình API và kho FHIR cục bộ. Với nhiều tiến trình, dùng SQL Server làm kho dùng chung.

Màn hình ảnh dùng quyền Clinical trong `HospitalWorkflowState`. Khi chuyển từ bản demo PR #14, đối chiếu các phân công cần giữ và cấp qua màn hình quản trị Clinical. Kiểm tra migration workflow trước khi bật tính năng. Các bảng riêng từ `006-imaging-access.sql` của bản demo cũ không cần cho nhánh tích hợp.

Trong màn hình quản trị, chọn **Quyền hồ sơ và phòng** để tải và lưu phân công theo mã nhân viên cùng mã bệnh nhân. Chọn quyền cần thu rồi dùng **Chỉ thu hồi quyền** hoặc **Thu hồi kèm đổi khóa**. Đổi khóa áp dụng cho `Read` và `ReadImaging`. **Bỏ phân phòng điều dưỡng** dùng mã nhân viên, cập nhật `ManagedRoom` và buộc phiên cũ đăng nhập lại. Phân công phòng hiện vẫn hoạt động theo nguyên tắc một phòng cho mỗi điều dưỡng và nhiều điều dưỡng có thể cùng một phòng.

Trong **Hồ sơ bảo mật**, `Write` lưu một quan sát mới. **Sửa hồ sơ** cần cả `Read` và `Update`, đồng thời kiểm tra phiên bản mà bác sĩ đã mở để tránh ghi đè một bản mới hơn. Bản đính chính dùng DEK riêng, có tác giả và thời điểm trong lịch sử. **Xem lịch sử** cần `Read` và `ReadHistory` để đọc phiên bản cũ, cộng với khóa CP-ABE phù hợp. Các quyền `Update` và `ReadHistory` có thể cấp bằng màn hình quản trị.

Điều dưỡng được duyệt chọn **Bàn giao ca** trên màn hình chính để xem và gửi ghi chú cho phòng hiện tại. Mã bệnh nhân là nhãn tùy chọn. **Đánh dấu đã đọc** lưu xác nhận theo từng điều dưỡng. Danh sách ưu tiên ghi chú chưa đọc. Nội dung và mã bệnh nhân trong ghi chú được bảo vệ bằng ASP.NET Data Protection. Bố trí `Workflow__ProtectionKeys` ở thư mục khóa riêng, bền vững, cùng tên ứng dụng `HospitalApi` giữa các máy chủ cùng xử lý ghi chú. Giữ key ring khi sao lưu hoặc chuyển máy để có thể đọc lại ghi chú cũ.

## Lưu FHIR trong Azure Health Data Services

Đặt các biến bên dưới cho tiến trình `HospitalApi`. Dùng danh tính dịch vụ Entra của riêng API, với vai trò **FHIR Data Writer** tại FHIR service. `DefaultAzureCredential` lấy thông tin xác thực từ managed identity hoặc từ biến môi trường Azure của tiến trình. Nếu dùng chứng thư Entra trong systemd, cấu hình các biến Azure trong `EnvironmentFile` được bảo vệ. Launcher nạp các nhóm `Clinical__` và `Workflow__` từ `security.env`.

```text
Clinical__Enabled=true
Clinical__AccessFile=<đường dẫn tới clinical-access.local.json>
Clinical__AbeTool=<đường dẫn tới hospital-abe>
Clinical__AbePublicKey=<đường dẫn tới authority-public.abe.key>
Clinical__AzureFhirUrl=https://<FHIR-service-endpoint>
Clinical__OrthancUrl=http://127.0.0.1:8042
Clinical__OrthancUsername=hospital-api
Clinical__OrthancPassword=<mật khẩu riêng của tài khoản hospital-api>
```

Hoặc dùng `Clinical__LocalStore=<thư mục riêng>` thay cho `Clinical__AzureFhirUrl` để thử bằng dữ liệu giả lập trên máy. Tính năng bảo mật được bật qua `Clinical__Enabled`.

Azure giữ nội dung `Observation` dưới dạng `Binary` chứa gói mã hóa. Truy vấn trực tiếp vào các trường bên trong cần một thiết kế chỉ mục riêng. Với ảnh, Clinical tìm `ImagingStudy` theo Study Instance UID, xác minh `Patient` và dùng lại ID FHIR hiện có. API cập nhật metadata `series` và `instance` đã xác minh ở Orthanc và lưu `Binary` trong cùng transaction. Mã hồ sơ bảo mật và ID `Binary` dùng GUID Clinical. `Binary.securityContext` tham chiếu ID `ImagingStudy` thực tế. Metadata gốc vẫn có thể đọc bằng quyền Azure FHIR. Chỉ cấp quyền đó cho danh tính dịch vụ và quản trị được phép.

## Lưu ảnh gốc đã mã hóa trong Orthanc

Tạo một tệp JSON riêng cho các tài khoản Orthanc, mỗi tài khoản có mật khẩu riêng. `orthanc` dùng cho vận hành kho cục bộ. `hospital-api` được nhập ảnh, kiểm tra SHA-256 trong Orthanc, tìm metadata và lấy gói mã hóa. `hospital-rotation` chỉ được gọi tuyến đổi khóa. Trình nhập và WinForms gọi HospitalApi bằng phiên bác sĩ.

```json
{
  "RegisteredUsers": {
    "orthanc": "<mật khẩu người vận hành>",
    "hospital-api": "<mật khẩu riêng cho API>",
    "hospital-rotation": "<mật khẩu riêng cho worker đổi khóa>"
  }
}
```

Từ thư mục gốc project, đặt đường dẫn đầy đủ cho `HOSPITAL_ABE_PUBLIC_KEY`, `HOSPITAL_ORTHANC_ARCHIVE_KEY`, `HOSPITAL_CLINICAL_ACCESS_FILE` và `HOSPITAL_ORTHANC_USERS_FILE`, rồi chạy lệnh sau.

```text
docker compose -f HospitalApi/deployment/orthanc-clinical.compose.yml up --build -d
```

Compose tạo một kho riêng với hai volume cho chỉ mục Orthanc và các tệp ảnh đã mã hóa. REST chỉ được công bố trên loopback. Tiến trình Orthanc dùng `archive.abe.key` để đọc lại ảnh khi xử lý nội bộ. Khóa này mở được các ảnh thuộc kho và chỉ đặt trong dịch vụ Orthanc riêng tư. Plugin mã hóa từng bản gốc với AES-GCM và bọc khóa theo chính sách CP-ABE `quyền ảnh của bệnh nhân OR dịch vụ Orthanc`. Chỉ mục SQL nội bộ của Orthanc vẫn chứa metadata. Giữ volume chỉ mục và các bản sao lưu trong cùng phạm vi truy cập riêng.

Nếu Orthanc trên máy khác, cấu hình mạng riêng, Nginx và mTLS bằng `HospitalApi/deployment/install-orthanc-private-proxy.sh <DNS-Tailscale> <thư-mục-chứng-thư> <IPv4-Tailscale-của-API> [cổng-Orthanc]`. Thư mục gồm `ca.pem`, `server.pem`, `server.key` và `hospital-api.pem`. Đặt `Clinical__OrthancUrl` thành gốc HTTPS riêng. API và worker cần `Clinical__OrthancCertificatePath`, `Clinical__OrthancCertificatePassword` và `Clinical__OrthancTrustedCaPath` cho kết nối này. Giữ cổng Orthanc gốc trên loopback.

### Nhập dữ liệu thử và mở ảnh

1. Dùng Patient FHIR giả lập đã có hoặc lệnh `seed DEMO-P001` của trình nhập để tạo Patient. Lệnh `seed` dùng `HOSPITAL_IMAGING_FHIR_URL`, `TENANT_ID`, `FHIR_CLIENT_ID`, `FHIR_CERTIFICATE`, `FHIR_CERTIFICATE_PASSWORD` và `PATIENT_SYSTEM` với tiền tố `HOSPITAL_IMAGING_` cho từng biến. Giữ cấu hình và tệp PFX riêng.
2. Thêm ánh xạ bệnh nhân, bật đồng ý điều trị và cấp `LinkImaging` cho bác sĩ vận hành. Để mở ảnh, cấp `ReadImaging` và một khóa CP-ABE đúng phạm vi và phiên bản. Đặt `HOSPITAL_IMAGING_HOSPITAL_API_URL` thành gốc HTTPS của HospitalApi.
3. Tạo tệp bằng `HospitalImagingImporter fixture <DicomPatientId> demo.dcm`. Chạy `HospitalImagingImporter validate <HospitalPatientId> demo.dcm` rồi `HospitalImagingImporter import <HospitalPatientId> demo.dcm`. Đăng nhập bằng mật khẩu và TOTP khi công cụ yêu cầu. Công cụ nhập hỗ trợ tệp giả lập có mã `DEMO-`, một khung, tối đa 8 MiB. API xác minh quyền trước khi gửi ảnh vào Orthanc. Orthanc đối chiếu SHA-256 mà không gửi ảnh gốc về công cụ. Giữ nguyên tệp để chạy lại nếu quá trình công bố FHIR bị gián đoạn.
4. Mở **Imaging Studies** trong WinForms, chọn bệnh nhân, lần chụp và **Mở ảnh**, rồi chọn tệp khóa. Màn hình dựng khung đầu của DICOM không nén trong RAM. Gói DICOM gốc vẫn có thể được mở và lưu bằng chức năng **Lưu ảnh DICOM** trong **Hồ sơ bảo mật**.

Với ảnh có sẵn, sao lưu, kiểm kê UID và nhập lại vào kho có plugin. Dùng **Liên kết ảnh Orthanc** với đúng mã Patient FHIR và Study Instance UID để đăng ký lại ảnh vào danh mục Clinical hoặc bổ sung series còn thiếu. Nếu tìm thấy hai `ImagingStudy` cùng UID, xử lý trùng trên bản thử trước khi công bố dữ liệu. Giữ phiên bản cũ và bản sao lưu cho đến khi xác minh ảnh cùng quyền truy cập.

## Cấu hình dịch vụ đổi khóa

Tạo khóa dịch vụ FHIR từ cùng AA trong thư mục riêng và chuyển tệp cho dịch vụ đổi khóa qua kênh quản trị:

```text
hospital-abe issue-recovery authority-master.abe.key recovery.abe.key
```

Chạy `HospitalApi --clinical-rotation-worker` như một tiến trình riêng có cùng SQL Server và kho FHIR với API. Cấp đường dẫn `Clinical__AbeTool`, `Clinical__AbePublicKey`, `Clinical__RecoveryKey` và `Clinical__OrthancRotationPassword` cho tiến trình đó. Dùng `Clinical__RunRotationWorker=true` trong API cho thử nghiệm cục bộ một tiến trình. Khóa chủ AA tiếp tục được giữ tại máy cấp khóa.

- Lựa chọn **Thu hồi kèm đổi khóa** chặn quyền mới qua ABAC và lưu công việc đổi khóa cùng giao dịch. API chặn phát các gói còn dùng phiên bản cũ trong phạm vi đã đổi. Worker thay từng gói bằng DEK mới và chính sách mới. Các gói đã đổi được bỏ qua khi worker chạy lại.
- **Lấy thuộc tính cấp khóa** cho quản trị viên danh sách tham số hiện hành của bác sĩ. Dùng các tham số đó với `hospital-abe issue-doctor <master-key> <doctor-key> ...` trên máy AA để cấp tệp mới. Dạng mỗi tham số là `observation:<scope>:<phiên bản>` hoặc `imaging:<scope>:<phiên bản>`. Phiên bản `0` tương thích với định dạng khóa cũ. Khi mở khóa tài khoản, chỉ cấp lại các thuộc tính đang được phép nếu bác sĩ cần mở gói ở phiên bản mới.
- **Azure FHIR cũ:** Các bản mã mới được ghi vào danh mục SQL trước khi lưu. Với các `Binary` đã tồn tại trước khi có danh mục, điền các mã cũ vào `Clinical:LegacyRecordIds:<scope>:observation` hoặc `imaging` trong cấu hình worker. Sau khi xác nhận danh mục đầy đủ, hoặc xác nhận kho mới, đặt `Clinical__LegacyRecordCatalogReady=true`. Worker lấy từng `Binary` bằng ID.
- Nếu `Binary` cũ được bọc từ trước khi có khóa dịch vụ, cấu hình worker cần một khóa cũ còn quyền qua `Clinical:LegacyRecoveryKeys:<scope>:<loại>`. Khi thiếu dữ liệu này, công việc giữ trạng thái chờ và hiển thị lý do ở màn hình quản trị. Orthanc dùng khóa lưu trữ của riêng dịch vụ để đọc rồi đổi khóa ảnh gốc theo từng đợt.
- Việc đổi khóa bảo vệ các gói hiện hành trên kho. Bản đã tải, bản sao lưu cũ hoặc lịch sử tài nguyên phía nhà cung cấp có thể còn chứa bản mã của phiên bản cũ. Giới hạn quyền đọc trực tiếp các kho phục vụ và kho sao lưu đối với danh tính dịch vụ được cấp phép.

## Kiểm thử

```text
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release -- --clinical-tool artifacts/hospital-abe.exe
dotnet run --project HospitalUsers.ImagingSmokeTests/HospitalUsers.ImagingSmokeTests.csproj -c Release -- artifacts/hospital-abe.exe
```

Bộ thử dùng dữ liệu giả lập, kho cục bộ và phản hồi Azure FHIR giả lập. Bộ thử kiểm tra nhập lại, dùng lại ID FHIR, ngăn dữ liệu trùng UID, giải mã DICOM trong WinForms, thu hồi khi phiên vẫn đăng nhập và đổi khóa. CI chạy smoke mặc định, còn hai lệnh trên dùng chương trình CP-ABE đã build để kiểm tra cả luồng bảo mật và WinForms. Hoàn tất kiểm thử vận hành với Azure FHIR và Orthanc riêng của nhóm trước khi bật dữ liệu thật.
