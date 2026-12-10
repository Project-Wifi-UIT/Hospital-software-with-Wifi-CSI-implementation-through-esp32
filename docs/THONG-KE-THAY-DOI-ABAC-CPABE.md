# Thống kê thay đổi ABAC và CP-ABE

Đối chiếu ngày 29/11/2026 trên nhánh `main`, lấy commit `90f7423` làm mốc. Bảng bên dưới thống kê phần triển khai hồ sơ bảo mật có trong thư mục project trước khi tạo báo cáo này. Các dòng được đếm từ `git diff --numstat` đối với tệp đã có trong Git và từ nội dung trên đĩa đối với tệp mới.

## Tài liệu hiện có đã đáp ứng yêu cầu đến đâu

| Yêu cầu | Kết quả đối chiếu |
| --- | --- |
| Hiểu cách bật tính năng, cấp khóa và cấu hình Azure FHIR, Orthanc | [Hướng dẫn hồ sơ bảo mật](CLINICAL-ABAC-CPABE.md) đã có các bước này, cấu hình mẫu và lệnh chạy smoke test. |
| Có danh sách đầy đủ từng tệp đã sửa hoặc thêm mới | Hướng dẫn chưa liệt kê toàn bộ đường dẫn theo trạng thái Git. Hai bảng trong báo cáo này bổ sung danh sách đó. |
| Giải thích thay đổi cụ thể và mục đích của từng tệp | Hướng dẫn mô tả theo luồng vận hành. Báo cáo này bổ sung phần đối chiếu theo từng tệp. |
| Có kết quả kiểm thử và phân biệt giả lập với dịch vụ thực | Hướng dẫn nêu phạm vi thử, nhưng chưa có bảng kết quả theo môi trường. Báo cáo này bổ sung số lượng bài đạt, phạm vi Azure giả lập và kết quả trên Orthanc cục bộ. |

[Báo cáo v0.9.0](REPORT-v0.9.0-legacy-desktop-jwt-cleanup.md) ghi lại đợt dọn luồng JWT/SQL desktop trước đó. Phần ABAC và CP-ABE cho hồ sơ lâm sàng được thống kê tại đây.

## Tổng số tệp

| Trạng thái trước khi tạo báo cáo | Số tệp | Số dòng |
| --- | ---: | ---: |
| Tệp đã được Git theo dõi và có sửa đổi | 7 | Thêm 80, xóa 10 |
| Tệp triển khai và tài liệu mới chưa được Git theo dõi | 18 | 1.262 dòng |
| Tệp đã xóa | 0 | 0 |
| **Tổng số tệp thuộc đợt triển khai** | **25** | |

Báo cáo `docs/THONG-KE-THAY-DOI-ABAC-CPABE.md` là tệp mới thứ 19 sau khi hoàn thành thống kê. Các thay đổi đang nằm trong bản làm việc cục bộ. `artifacts/hospital-abe.exe` và ảnh kết quả smoke test trong `test-output/` là sản phẩm build và kiểm thử được Git bỏ qua.

## Tệp đã sửa

| Tệp | Dòng thêm / xóa | Thay đổi cụ thể | Mục đích và kết quả kiểm tra |
| --- | ---: | --- | --- |
| `.gitignore` | +3 / −0 | Thêm `*.abe.key`, `clinical-access.local.json` và `orthanc-users.local.json`. | Giữ khóa CP-ABE, bảng quyền và tệp tài khoản Orthanc cục bộ ngoài Git. Đối chiếu quy tắc bằng `git check-ignore`. |
| `HospitalApi.SmokeTests/Program.cs` | +11 / −1 | Thêm tham số `--clinical-tool` để chạy `ClinicalChecks` sau các bộ JWT, CSI và authenticator. Kiểm tra tham số có đường dẫn tệp thực thi. | Cho phép tái hiện kiểm thử CP-ABE bằng công cụ thật. Chạy lại thành công 161 bài sẵn có và 18 bài mới. |
| `HospitalApi/HospitalApi.csproj` | +2 / −0 | Thêm `Azure.Identity` phiên bản `1.17.1`. Liên kết `ClinicalCryptography.cs` để API và WinForms dùng chung kiểu gói mã hóa. | API lấy token Entra và dùng cùng cách mã hóa, giải mã với ứng dụng. Build API đạt, kiểm thử kết nối Azure dùng phản hồi giả lập. |
| `HospitalApi/Program.cs` | +7 / −1 | Đọc `Clinical:Enabled`, nạp tệp quyền nếu được cấu hình, bật đọc lại khi tệp đổi. Đăng ký dịch vụ và tuyến lâm sàng trong nhóm đã xác thực. Đặt giới hạn thân yêu cầu lưu quan sát là 256 KiB. | Dùng lại phiên TOTP/JWE và cơ chế xử lý yêu cầu của API. Smoke test xác nhận tuyến lâm sàng yêu cầu phiên hợp lệ. |
| `HospitalApi/README.md` | +2 / −0 | Thêm liên kết ở đầu tài liệu tới hướng dẫn ABAC, CP-ABE, Azure FHIR và Orthanc. | Giúp người triển khai tìm cấu hình và cách thử. Đã đối chiếu đích liên kết trong thư mục project. |
| `HospitalUsers/Forms/PatientObservationForm.cs` | +19 / −8 | Thêm nút **Hồ sơ bảo mật** khi màn hình kết nối qua API. Tách việc đọc biểu mẫu vào `ReadObservation()` để màn hình hiện có và màn hình bảo mật dùng cùng dữ liệu nhập. | Bác sĩ đi vào luồng bảo mật từ biểu mẫu quan sát đang dùng. Build WinForms đạt. Các bài API hồi quy cho tuyến chuyển đổi FHIR hiện có cũng đạt. |
| `HospitalUsers/Services/HospitalApiClient.cs` | +36 / −0 | Thêm phương thức lưu quan sát, liên kết study, lấy gói hồ sơ và lấy gói DICOM. Dùng lại Bearer token và chuyển lỗi HTTP thành thông báo trong app. | Kết nối bốn thao tác WinForms tới API. Build đạt và bốn tuyến phía máy chủ đã được thử. |

## Tệp thêm mới

| Tệp | Số dòng | Nội dung được thêm | Mục đích và kết quả kiểm tra |
| --- | ---: | --- | --- |
| `HospitalAbe/go.mod` | 10 | Khai báo module Go, Go `1.25.0` và thư viện `cloudflare/circl` phiên bản `1.6.5`. | Xác định phiên bản triển khai CP-ABE TKN20 để build lại. Công cụ đã build trên Windows và trong image Orthanc. |
| `HospitalAbe/go.sum` | 6 | Lưu checksum của CIRCL, `golang.org/x/crypto` và `golang.org/x/sys`. | Cho phép công cụ Go kiểm tra tính toàn vẹn của các phụ thuộc khi tải và build. Đã được dùng trong quá trình build công cụ. |
| `HospitalAbe/main.go` | 201 | Thêm `setup`, `issue-doctor`, `issue-archive`, `wrap`, `wrap-archive` và `unwrap`. Chính sách CP-ABE phân biệt phạm vi bệnh nhân và loại `observation` hoặc `imaging`. | Bên cấp khóa giữ khóa chủ, API bọc khóa bằng khóa công khai, bác sĩ dùng khóa riêng để mở. Đã thử khóa đúng, khóa sai bệnh nhân, khóa chỉ có quyền quan sát và khóa dịch vụ Orthanc. |
| `HospitalApi.SmokeTests/ClinicalChecks.cs` | 164 | Thêm bài thử tạo khóa thật, thiết lập API với bệnh nhân và bác sĩ giả lập, dùng kho cục bộ và Orthanc giả lập để thử ghi, đọc, liên kết và từ chối. | Có thể chạy lại 18 kiểm tra của luồng mới độc lập với SQL Server và Azure thật. Cả 18 đều đạt. |
| `HospitalApi/ClinicalAccess.cs` | 45 | Đọc và kiểm tra ánh xạ `PatientId`, `DicomPatientId`, `Scope`. Yêu cầu bác sĩ được duyệt, có `TreatmentConsent` và phân công còn hạn. Kiểm tra riêng `Write`, `Read`, `LinkImaging` và `ReadImaging`. | Áp dụng ABAC theo tài khoản, bệnh nhân, thao tác và thời hạn. Đã xác nhận bác sĩ thiếu phân công bị từ chối và phân công hết hạn chặn lượt tải mới. |
| `HospitalApi/ClinicalEndpoints.cs` | 153 | Thêm bốn tuyến `/api/clinical`. Tạo và mã hóa `Observation`, xác minh và tạo `ImagingStudy`, trả hồ sơ hoặc ảnh dưới dạng gói mã hóa. Tạo mã `ImagingStudy` ổn định từ phạm vi bệnh nhân và Study Instance UID. | Nối phiên đăng nhập, ABAC, mã hóa và kho dữ liệu. Smoke test xác nhận lưu, đọc, liên kết đúng study và từ chối study sai. |
| `HospitalApi/ClinicalOrthanc.cs` | 52 | Thêm kiểm tra định dạng UID, tìm study và instance, đối chiếu `PatientID`, `StudyInstanceUID` và `SOPInstanceUID`. Lấy gói từ tuyến chỉ dành cho bản mã và đối chiếu phạm vi bệnh nhân. | Giảm nguy cơ liên kết hoặc tải nhầm ảnh. Đã thử hành vi qua smoke test và xác nhận các truy vấn tương ứng trên Orthanc cục bộ. |
| `HospitalApi/ClinicalStore.cs` | 110 | Thêm kho tệp cục bộ và kho Azure FHIR. Azure ghi `Observation` đã mã hóa dưới dạng `Binary`. Cặp `ImagingStudy` và `Binary` được ghi trong một giao dịch, với `Binary.securityContext` tham chiếu `ImagingStudy`. | Hỗ trợ chạy thử cục bộ và kết nối Azure Health Data Services FHIR. Kho cục bộ đã qua smoke test. Cấu trúc yêu cầu Azure và phản hồi đã thử bằng dịch vụ giả lập. |
| `HospitalApi/deployment/clinical-access.example.json` | 22 | Thêm ví dụ ánh xạ bệnh nhân FHIR và DICOM, `Scope`, consent điều trị, mã bác sĩ, ngày hết hạn và bốn loại quyền. | Làm mẫu cho cấu hình quản trị dùng chung giữa API và Orthanc. Mẫu đã được dùng để đối chiếu bệnh nhân trong fixture Orthanc cục bộ. |
| `HospitalApi/deployment/orthanc-clinical-gateway.lua` | 16 | Giới hạn tài khoản `hospital-api` ở các tuyến tìm study, instance, đọc metadata cần thiết và lấy gói mã hóa. | Tách quyền của API khỏi tài khoản vận hành. Trên Orthanc cục bộ, tài khoản API tải được bản mã và bị chặn khi gọi tuyến tải DICOM bản rõ. |
| `HospitalApi/deployment/orthanc-clinical.compose.yml` | 30 | Khai báo dịch vụ Orthanc, REST trên loopback, xác thực tài khoản, cấu hình plugin, volume chỉ mục và volume bản mã. Mount các tệp khóa và cấu hình ở chế độ chỉ đọc. | Cung cấp cấu hình chạy kho ảnh riêng. Đã build và chạy container thử với ảnh giả lập. |
| `HospitalApi/deployment/orthanc-encrypted-storage.py` | 124 | Thêm callback tạo, đọc và xóa tệp đính kèm. Đọc ánh xạ bệnh nhân, mã hóa ảnh gốc bằng AES-GCM rồi bọc khóa bằng CP-ABE. Thêm tuyến xuất đúng gói bản mã đã lưu. | Bảo vệ ảnh gốc ngay tại bước ghi. Đã kiểm tra bản mã trên ổ, ảnh giải mã đọc lại trùng từng byte và khóa bác sĩ mở được gói ảnh phù hợp. |
| `HospitalApi/deployment/orthanc.Dockerfile` | 15 | Thêm bước build công cụ Go cho Linux và cài thư viện Python phục vụ đọc DICOM, mã hóa. Đóng gói plugin lưu trữ và bộ lọc Lua. | Đóng gói các thành phần cần chạy trong một image. Build Docker và khởi động Orthanc cục bộ thành công. |
| `HospitalApi/deployment/orthanc.Dockerfile.dockerignore` | 9 | Chỉ đưa mã Go, phụ thuộc Go và hai tệp plugin cần thiết vào ngữ cảnh build Docker. | Giảm phạm vi dữ liệu đưa vào Docker build. Build image thành công với danh sách tệp này. |
| `HospitalUsers/Forms/ClinicalRecordsForm.cs` | 132 | Thêm giao diện **Hồ sơ bảo mật** để lưu quan sát, liên kết Orthanc, mở JSON FHIR và lưu DICOM. Bác sĩ chọn khóa cục bộ, WinForms giải mã trên máy. | Tích hợp luồng vào app Windows. Build thành công. Phần mở gói dùng cùng lớp mã hóa đã qua smoke test, còn thao tác GUI trực tiếp nằm ngoài đợt kiểm thử này. |
| `HospitalUsers/Models/ClinicalContracts.cs` | 7 | Thêm `ClinicalEnvelope`, `ClinicalSaved` và `ClinicalImagingRequest` dùng chung. | Thống nhất cấu trúc gói mã hóa, mã hồ sơ và yêu cầu liên kết giữa API và ứng dụng. Build và thử trao đổi gói qua HTTP đều đạt. |
| `HospitalUsers/Security/ClinicalCryptography.cs` | 98 | Thêm mã hóa AES-GCM bằng khóa dữ liệu riêng, kiểm tra gói, gọi công cụ Go để bọc hoặc mở khóa và giải mã tại nơi sử dụng. Gắn mã hồ sơ, loại dữ liệu và phạm vi bệnh nhân vào dữ liệu được xác thực. | Bảo vệ nội dung FHIR và mở bản mã trên máy bác sĩ. Đã xác nhận khóa đúng mở được dữ liệu, khóa sai bị từ chối và dữ liệu xác thực bị sửa làm giải mã thất bại. |
| `docs/CLINICAL-ABAC-CPABE.md` | 68 | Thêm hướng dẫn build công cụ, cấp khóa, khai báo quyền, bật tính năng, chạy Azure FHIR hoặc kho cục bộ, cấu hình Orthanc và chạy thử. | Cung cấp tài liệu vận hành. Đã đối chiếu đường dẫn, tên biến cấu hình và lệnh chạy smoke test với mã nguồn. |

## Kết quả kiểm thử

| Phạm vi | Kết quả | Cách xác minh |
| --- | --- | --- |
| HospitalApi và bộ smoke test | Build Release thành công, 0 lỗi và 0 cảnh báo. | Biên dịch lại khi lập báo cáo. |
| HospitalUsers WinForms | Build Release thành công, 0 lỗi và 0 cảnh báo. | Biên dịch lại khi lập báo cáo. |
| Kiểm thử hồi quy | **161/161 đạt**, gồm 63 JWT/tài khoản/CSI, 17 ranh giới mạng quản trị, 2 chống giả mạo header và 79 authenticator/API. | Chạy lại bộ smoke test với tài khoản và dữ liệu giả lập. |
| Kiểm thử ABAC và CP-ABE | **18/18 đạt**. Tổng cộng **179 kiểm tra đạt** khi chạy hai nhóm cùng nhau. | Chạy lại với `artifacts/hospital-abe.exe`. Dùng khóa CP-ABE thật, kho cục bộ và phản hồi Orthanc giả lập cho nhóm smoke test. |
| Orthanc | Đã kiểm tra ảnh gốc trên đĩa là bản mã, đọc lại được từng byte, tài khoản API lấy được bản mã và bị chặn khi lấy bản rõ. | Lần kiểm thử triển khai trước chạy Orthanc thật trong Docker cục bộ bằng ảnh DICOM giả lập. |
| Azure Health Data Services FHIR | Đã xác nhận cấu trúc đọc/ghi `Binary`, token scope và yêu cầu giao dịch `ImagingStudy` + `Binary`. | Lần kiểm thử triển khai trước dùng dịch vụ HTTP giả lập. Kết nối Azure FHIR thật còn chờ URL dịch vụ và danh tính Entra được cấp quyền. |
| Kiểm tra Git | `git diff --check` không báo lỗi khoảng trắng. | Đối chiếu lại khi lập báo cáo. |

Nhóm 18 bài mới gồm 4 kiểm tra thiết lập hoặc cấp khóa, 6 kiểm tra phiên/quyền/lưu trữ hoặc nhận gói, 3 kiểm tra giải mã hoặc gói bị sửa và 5 kiểm tra liên kết Orthanc, đọc DICOM hoặc hết hạn quyền.

Lệnh chạy lại từ thư mục gốc project:

```powershell
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release -- --clinical-tool artifacts/hospital-abe.exe
```

## Phạm vi vận hành của bản hiện tại

- API đăng ký các tuyến bảo mật khi bật `Clinical__Enabled`. Trong WinForms, thao tác **Lưu quan sát đang nhập** thuộc luồng lưu bảo mật. Nút chuyển đổi FHIR hiện có phục vụ luồng trả JSON.
- Bản hiện tại dùng **một bên cấp khóa** và cấp khóa thủ công. Consent điều trị và phân công được quản lý bằng cấu hình. Hết hạn phân công hoặc rút consent chặn yêu cầu mới qua API. Bản mã đã tải trước đó vẫn có thể mở bằng khóa cũ nếu chưa đổi chính sách hoặc khóa dữ liệu.
- `ImagingStudy` giữ metadata tối thiểu gồm tham chiếu bệnh nhân và Study Instance UID. Azure FHIR và chỉ mục nội bộ Orthanc vẫn lưu metadata để nhận diện và liên kết. Nội dung quan sát và tệp DICOM gốc được lưu dưới dạng bản mã trong các kho tương ứng.
- Kho Orthanc đã có ảnh cần được đưa sang kho dùng plugin qua quy trình sao lưu và nhập lại để mã hóa các tệp cũ. Các phép thử đã thực hiện trên dữ liệu giả lập. Trạng thái cơ sở dữ liệu và dịch vụ thật của bạn cần được kiểm tra riêng khi kết nối.

Xem [hướng dẫn bật và cấu hình tính năng](CLINICAL-ABAC-CPABE.md) để dùng bảng quyền mẫu, cấp khóa bác sĩ và khởi động Orthanc.

## Đợt 2 · Thu hồi quyền, đổi khóa, lịch sử hồ sơ và bàn giao ca

Đối chiếu ngày 29/11/2026, với `HEAD` vẫn là `90f7423`. Đợt này có **21 tệp được sửa và 8 tệp thêm mới**, gồm **29 tệp triển khai và tài liệu**. Trạng thái trong hai bảng tính so với **bản làm việc sau đợt đầu**, dựa trên việc đối chiếu lịch sử chỉnh sửa với Git và nội dung hiện tại. Vì cả hai đợt đều đang nằm trong bản làm việc, một số tệp đợt đầu vẫn hiện `??` trong Git dù đợt này chỉ sửa nội dung của chúng. Việc bổ sung báo cáo này nằm ngoài con số 29.

### Tệp đã sửa trong đợt 2

| Tệp | Thay đổi cụ thể | Mục đích | Kiểm tra liên quan |
| --- | --- | --- | --- |
| `.gitignore` | Bổ sung `workflow.local.json` vào danh sách Git bỏ qua. | Giữ dữ liệu workflow của chế độ chạy thử cục bộ ngoài Git. | Đối chiếu bằng `git check-ignore`. |
| `HospitalAbe/main.go` | Thêm `issue-recovery` và tham số phiên bản cho `issue-doctor`. Khi bọc DEK, dùng phiên bản quyền theo phạm vi bệnh nhân và loại dữ liệu. Giữ tương thích với khóa phiên bản `0`. | Cấp khóa phục hồi FHIR và cấp lại thuộc tính đúng phiên bản cho bác sĩ còn quyền. | Build Go đạt. Sau đổi khóa, khóa cũ bị từ chối và khóa mới mở được bản FHIR lẫn ảnh DICOM thử nghiệm. |
| `HospitalApi.SmokeTests/ClinicalChecks.cs` | Mở rộng bài thử cấp và thu hồi quyền, đính chính, đọc lịch sử, bỏ phân phòng, bàn giao ca và đổi khóa. Thêm tình huống thiếu khóa phục hồi rồi cấp lại để worker tiếp tục. | Kiểm tra các luồng qua API với người dùng giả lập, khóa CP-ABE thật và kho cục bộ. | 48/48 kiểm tra lâm sàng và workflow đạt, gồm các bài từ đợt đầu. |
| `HospitalApi.SmokeTests/OperationsChecks.cs` | Bổ sung `unassign-room` vào kho tài khoản giả lập. Giới hạn thao tác cho điều dưỡng đã duyệt còn phân công phòng, rồi xóa `ManagedRoom` và tăng `TokenVersion`. | Mô phỏng điều kiện bỏ phân phòng của kho SQL trong bộ kiểm thử. | API bỏ phân phòng trả thành công. Điều dưỡng mất quyền đọc ghi chú phòng đó sau khi phiên được cấp lại. |
| `HospitalApi/ClinicalAccess.cs` | Lưu phân công đã cập nhật theo bệnh nhân, nhật ký, phiên bản chính sách và danh mục bản mã. Phân công đã lưu được ưu tiên hơn cấu hình ban đầu. Đăng ký mã bản lưu trước khi ghi và kiểm tra lại quyền, phiên bản chính sách trong bước lưu. | Thu quyền đúng người và đúng phạm vi. Giảm nguy cơ một yêu cầu đang ghi phát hành gói dùng phiên bản quyền đã cũ. | Thu hồi quyền với bệnh nhân A vẫn cho phép truy cập bệnh nhân B. Phiên bản quyền của B vẫn giữ nguyên. |
| `HospitalApi/ClinicalEndpoints.cs` | Thêm tuyến lấy bản hiện tại, danh sách phiên bản, bản cũ và tạo bản đính chính. Sửa cần `Read` + `Update`. Lịch sử cần `Read` + `ReadHistory`. Bản mới có DEK riêng, tác giả và thời điểm lưu. Kiểm tra lại quyền và phiên bản mã hóa khi trả dữ liệu. | Giữ bản gốc, ngăn cập nhật từ phiên bản cũ và bảo vệ đường dẫn đọc lịch sử. | Từ chối `Update` thiếu `Read`, từ chối sửa trên bản lỗi thời, trả bản đính chính khi đọc thường và chặn truy cập trực tiếp bằng ID lưu trữ của bản sửa. |
| `HospitalApi/ClinicalOrthanc.cs` | Thêm lệnh gửi yêu cầu đổi khóa theo phạm vi bệnh nhân và phiên bản. Dùng tài khoản `hospital-rotation` và tiếp tục gọi theo đợt cho đến khi Orthanc báo hoàn tất. | Cho worker kích hoạt đổi khóa ảnh tại kho lưu trữ riêng. | API và smoke test build đạt. Tuyến đổi khóa Orthanc được thử trực tiếp với ảnh DICOM giả lập. |
| `HospitalApi/ClinicalStore.cs` | Bổ sung mã hồ sơ gốc, tác giả và thời điểm lưu trên bản ghi. Thêm thao tác thay gói mã hóa. Kho cục bộ ghi thay thế qua tệp tạm. Kho Azure đọc `Binary` theo ID trong danh mục và cập nhật có `If-Match`. | Lưu các phiên bản nội dung riêng, thay đúng gói khi xoay khóa và tránh cập nhật đè phiên bản mới hơn. | Smoke test qua kho cục bộ xác nhận còn bản gốc và đọc được bản mới. Cập nhật `Binary` trên Azure thật chưa được thử trong đợt này. |
| `HospitalApi/OperationsEndpoints.cs` | Thêm `DELETE /api/admin/users/{staffId}/room` trong nhóm quản trị và dùng mã nhân viên để bỏ phân công. | Cho phép thu quyền theo phòng khi điều dưỡng chưa có phòng thay thế. | Smoke test xác nhận quản trị viên bỏ phân phòng thành công và điều dưỡng mất quyền xem ghi chú phòng cũ. |
| `HospitalApi/Program.cs` | Đăng ký kho workflow, Data Protection cho ghi chú và các tuyến mới. Thêm chế độ `--clinical-rotation-worker` và tùy chọn chạy worker cùng API để thử cục bộ. Áp dụng giới hạn 256 KiB cho cả tạo quan sát và đính chính. | Nối các tính năng vào phiên đăng nhập hiện có và hỗ trợ vận hành worker tách riêng. | Build API và bộ smoke test thành công. Bài thử xác nhận worker thực hiện đổi khóa và tiếp tục sau khi có lại khóa phục hồi. |
| `HospitalApi/SqlOperationsRepository.cs` | Thêm thao tác `unassign-room` để xóa `ManagedRoom`, tăng `TokenVersion` và ghi nhật ký trong cùng giao dịch. Ràng buộc người nhận là điều dưỡng được duyệt còn có phân công. | Thu quyền theo phòng và làm phiên cũ hết hiệu lực khi bỏ phân công. | Đường API đã được thử với kho tài khoản giả lập. Giao dịch này trên SQL Server thật chưa được thử trong đợt này. |
| `HospitalApi/deployment/deploy-authenticator.py` | Đưa migration `006` vào danh sách bắt buộc của gói triển khai. Thêm bước áp dụng `006` vào cơ sở dữ liệu thử và quy trình triển khai sau sao lưu. | Tạo bảng workflow trước khi dùng các tuyến mới trên môi trường triển khai. | Kiểm tra cú pháp Python đạt. Quy trình triển khai thật chưa được chạy trong đợt này. |
| `HospitalApi/deployment/orthanc-clinical-gateway.lua` | Chỉ cho tài khoản `hospital-rotation` gọi `POST /hospital-envelopes/rotation`. Giữ giới hạn truy cập của `hospital-api`. | Tách quyền đổi khóa khỏi quyền đọc metadata và tải bản mã. | Thử trên Orthanc cục bộ xác nhận tài khoản API bị chặn khi gọi tuyến đổi khóa. Tài khoản đổi khóa bị chặn khi tải tệp DICOM bản rõ. |
| `HospitalApi/deployment/orthanc-encrypted-storage.py` | Lưu phiên bản chính sách theo phạm vi bệnh nhân. Đổi khóa ảnh theo đợt bằng khóa lưu trữ, tạo DEK và bản mã mới, thay gói lưu trên ổ. Bỏ qua gói đã cập nhật. Ảnh nhập sau đó dùng phiên bản mới. | Đổi khóa cho ảnh DICOM gốc mà vẫn giữ nguyên nội dung và định danh của ảnh. | Orthanc cục bộ trả lại đúng từng byte DICOM gốc. Chạy lại không đổi gói đã xử lý và ảnh nhập tiếp dùng phiên bản mới. |
| `HospitalUsers/Forms/AdminForm.cs` | Thêm nút **Quyền hồ sơ và phòng** để mở màn hình quản lý mới từ màn hình quản trị. | Đưa các thao tác cấp quyền, thu hồi và bỏ phân phòng vào luồng quản trị WinForms. | WinForms build đạt. Các tuyến được màn hình gọi đã có kiểm thử API. |
| `HospitalUsers/Forms/ClinicalRecordsForm.cs` | Thêm **Sửa hồ sơ** và **Xem lịch sử**. Mở gói bằng khóa bác sĩ, gửi bản đính chính kèm phiên bản dự kiến và cho chọn bản cũ trong danh sách lịch sử. | Bác sĩ có đủ quyền có thể sửa và đối chiếu bản gốc ngay trong app. | WinForms build đạt. Smoke test xác nhận chọn đúng bản, lưu bản mới và từ chối khi thiếu quyền. Các thao tác GUI trực tiếp chưa được kiểm thử riêng. |
| `HospitalUsers/Forms/MainForm.cs` | Thêm nút **Bàn giao ca** cho điều dưỡng đã được duyệt và có phòng phụ trách. Mở màn hình bàn giao theo phòng đang được phân công. | Điều dưỡng vào đúng bảng ghi chú của phòng từ màn hình chính. | WinForms build đạt. API từ chối điều dưỡng của phòng khác trong smoke test. |
| `HospitalUsers/Models/ClinicalContracts.cs` | Bổ sung kiểu dữ liệu phân công, yêu cầu thu hồi, trạng thái đổi khóa, thuộc tính cấp khóa, bản hiện tại, bản đính chính và lịch sử. Thêm `PolicyVersion` vào gói mã hóa. | Dùng cùng định dạng dữ liệu giữa HospitalApi và WinForms. | Hai project build đạt. Các hợp đồng trao đổi được sử dụng qua HTTP trong smoke test. |
| `HospitalUsers/Security/ClinicalCryptography.cs` | Thêm phiên bản chính sách vào dữ liệu AES-GCM xác thực đối với bản mới, truyền phiên bản và tùy chọn khóa phục hồi cho công cụ Go, vẫn đọc gói phiên bản `0`. | Giữ tương thích dữ liệu cũ, cấp DEK mới cho từng lần mã hóa và gắn gói với đúng phiên bản quyền. | Bài thử mở được bản cũ hợp lệ, từ chối khóa cũ sau đổi khóa và mở được gói với khóa mới. |
| `HospitalUsers/Services/HospitalApiClient.cs` | Thêm lệnh gọi API quản trị phân công, hai chế độ thu hồi, danh sách thuộc tính cho AA, lịch sử và đính chính, bỏ phân phòng, đọc/gửi/xác nhận ghi chú. | Kết nối các màn hình mới với API và hiển thị phản hồi khi quyền hoặc phiên bản thay đổi. | WinForms build đạt. Các tuyến phía server được kiểm tra qua HTTP. |
| `docs/CLINICAL-ABAC-CPABE.md` | Bổ sung hướng dẫn migration `006`, màn hình quản trị, đính chính, bàn giao ca, key ring, worker đổi khóa, cấp lại khóa và danh mục `Binary` cũ. | Giúp cấu hình đủ dữ liệu và khóa trước khi bật đổi khóa trên môi trường thật. | Đối chiếu biến cấu hình, lệnh và đường dẫn với mã nguồn. |

### Tệp thêm mới trong đợt 2

| Tệp | Thay đổi cụ thể | Mục đích | Kiểm tra liên quan |
| --- | --- | --- | --- |
| `HospitalApi/ClinicalGrantEndpoints.cs` | Thêm API đọc, lưu và thu hồi phân công theo bác sĩ/bệnh nhân, hai chế độ thu hồi và API lấy thuộc tính cho AA. Kiểm tra phiên bản phân công trước khi ghi. | Quản trị viên có thể thay đổi quyền từ app. Một màn hình cũ không ghi đè quyền vừa bị thu hồi. | Smoke test xác nhận lưu quyền, phân biệt thu hồi thường với đổi khóa và từ chối ghi phân công đã lỗi thời. |
| `HospitalApi/ClinicalRotationWorker.cs` | Thêm dịch vụ nền đọc các việc đang chờ theo bệnh nhân và loại dữ liệu. Tạo lại gói FHIR bằng DEK mới, gọi Orthanc đổi khóa ảnh, ghi trạng thái và thử lại khi thiếu điều kiện. | Tự xử lý đổi khóa sau lựa chọn của quản trị viên và tiếp tục sau lỗi có thể khắc phục. | Đã thử tạm thiếu khóa phục hồi, giữ công việc ở trạng thái chờ, rồi hoàn tất sau khi khôi phục khóa. |
| `HospitalApi/HandoffEndpoints.cs` | Thêm API liệt kê, ghi và đánh dấu đã đọc theo phòng. Xác minh điều dưỡng phụ trách đúng phòng. Bảo vệ nội dung và mã bệnh nhân tùy chọn bằng Data Protection. Lưu dấu đã đọc theo mỗi tài khoản. | Hai điều dưỡng cùng phòng chia sẻ ghi chú mà vẫn thấy trạng thái của riêng mình. | Các bài thử xác nhận gửi, đọc, lưu xác nhận riêng, tài khoản khác vẫn thấy chưa đọc và người ở ngoài phòng bị chặn. |
| `HospitalApi/WorkflowStore.cs` | Thêm kho SQL Server và bộ lưu tệp cục bộ. Hỗ trợ đọc trạng thái, ghi theo giao dịch và giữ khóa khi kiểm tra trước thao tác lưu bên ngoài. | Duy trì quyền, hàng đợi đổi khóa, danh mục hồ sơ, lịch sử và ghi chú sau khi tiến trình khởi động lại. | Các luồng chạy thử qua bộ lưu tệp. Biên dịch kho SQL thành công, chưa chạy với SQL Server thật trong đợt này. |
| `HospitalUsers/Forms/ClinicalPermissionsForm.cs` | Thêm màn hình nhập mã nhân viên và bệnh nhân, chọn quyền và thời hạn, bỏ phân phòng, theo dõi phiên bản đổi khóa và lấy thông tin cấp khóa. | Cho quản trị viên hai thao tác riêng là **Chỉ thu hồi quyền** và **Thu hồi kèm đổi khóa**. | WinForms build đạt. Hai lựa chọn đã được thử ở API. |
| `HospitalUsers/Forms/HandoffForm.cs` | Thêm màn hình ghi chú từng phòng, nhập mã bệnh nhân tùy chọn, gửi và đánh dấu đã đọc. Danh sách hiển thị người ghi và ưu tiên ghi chú chưa đọc. | Hỗ trợ bàn giao ca giữa điều dưỡng phụ trách cùng một phòng. | WinForms build đạt. Ca thử API cho kết quả mỗi điều dưỡng giữ trạng thái riêng. |
| `HospitalUsers/Models/HandoffContracts.cs` | Thêm `HandoffInput` và `HandoffNote` cho nội dung, mã bệnh nhân tùy chọn, người ghi, thời điểm và `ReadAt` của người đang xem. | Giữ cùng định dạng ghi chú giữa API và WinForms. | Hai project build đạt. Dữ liệu ghi chú và `ReadAt` đã được kiểm qua HTTP. |
| `database/006-hospital-workflow.sql` | Thêm bảng `dbo.HospitalWorkflowState` có khóa duy nhất, cột JSON hợp lệ và quyền `SELECT`, `INSERT`, `UPDATE` cho `hospital_app`. | Lưu trạng thái workflow bền vững trên SQL Server dùng chung. | Đã đưa vào thứ tự triển khai sau `005`. Migration chưa được áp dụng lên cơ sở dữ liệu thật trong đợt này. |

### Kết quả kiểm thử đợt 2

| Phạm vi | Kết quả | Môi trường và giới hạn |
| --- | --- | --- |
| Biên dịch | HospitalApi, HospitalApi.SmokeTests và WinForms build Release thành công, **0 lỗi, 0 cảnh báo**. Công cụ `hospital-abe` v2 cũng đã được build. | Build trên máy phát triển. |
| Kiểm thử hồi quy | **161/161 đạt** gồm 63 JWT/tài khoản/CSI, 17 ranh giới mạng quản trị, 2 chống giả mạo header và 79 authenticator/API. | Tài khoản và dữ liệu giả lập. |
| Kiểm thử hồ sơ và workflow | **48/48 đạt**, nâng tổng số kiểm tra tự động lên **209/209**. Đã xác nhận khóa CP-ABE cũ bị từ chối sau đổi khóa, khóa mới mở được, bệnh nhân khác giữ quyền cũ và tác vụ hoàn tất sau khi có lại khóa phục hồi. | Khóa CP-ABE thật, kho tệp cục bộ, API chạy cục bộ và phản hồi Orthanc giả lập trong bộ smoke test. |
| Lịch sử và bàn giao | Đã xác nhận `Update` thiếu `Read` bị từ chối. `ReadHistory` mở được bản gốc. Điều dưỡng B đánh dấu đã đọc mà điều dưỡng khác vẫn thấy chưa đọc. Bỏ phân phòng chặn truy cập ghi chú của phòng cũ. | Là một phần của 48 kiểm tra trên. |
| Đổi khóa ảnh gốc | Trên Orthanc cục bộ, đã đổi bản mã trong kho, đọc lại đúng từng byte của DICOM gốc, chạy lại an toàn và nhập ảnh mới theo phiên bản quyền mới. Khóa bác sĩ cũ bị từ chối, khóa mới mở được DEK. | Thử riêng bằng Docker và ảnh DICOM giả lập. Kết quả này nằm ngoài tổng số 209. |
| Triển khai | Cú pháp Python và `git diff --check` đều đạt. | SQL Server và Azure FHIR thật vẫn cần được xác minh. |

### Điều kiện để đưa vào sử dụng

- Áp dụng migration `006` sau `005` và cấu hình nơi lưu key ring cho ghi chú bàn giao.
- Để dùng **Thu hồi kèm đổi khóa**, cấu hình worker, khóa phục hồi FHIR và tài khoản đổi khóa Orthanc. Với gói FHIR cũ, kiểm tra danh mục và cung cấp khóa hợp lệ để worker mở được gói trước khi đổi.
- Việc đổi khóa bảo vệ gói hiện hành trên kho. Bản sao cũ đã tải cùng khóa phù hợp vẫn có thể mở. AA cấp lại tệp khóa cho bác sĩ còn quyền theo thuộc tính phiên bản mới.

Xem [hướng dẫn cấu hình và vận hành](CLINICAL-ABAC-CPABE.md) để biết lệnh bật worker, đăng ký tài khoản Orthanc và cấp lại khóa.

## Đợt 3 · Tích hợp Imaging Studies của PR #14

| Tệp | Thay đổi |
| --- | --- |
| `HospitalUsers/Forms/MainForm.cs`, `MainForm.Designer.cs`, `ImagingStudiesForm.cs` | Giữ nút và bố cục xem ảnh của PR. Danh sách và nút mở ảnh gọi Clinical. Nút bàn giao ca vẫn dùng luồng điều dưỡng. |
| `HospitalUsers/Forms/ClinicalKeyFile.cs`, `ClinicalRecordsForm.cs`, `DicomPreview.cs` | Dùng chung cách chọn khóa CP-ABE. WinForms giải mã gói DICOM và dựng khung đầu trong bộ nhớ. |
| `HospitalUsers/Services/HospitalApiClient*.cs` | Dùng phiên JWE có sẵn và nhận gói DICOM mã hóa. Yêu cầu cũ có thể hủy khi đổi lựa chọn. |
| `HospitalApi/ClinicalAccess.cs`, `ClinicalEndpoints.cs`, `ClinicalStore.cs`, `ClinicalOrthanc.cs`, `Program.cs` | Dùng chung ánh xạ bệnh nhân và quyền Clinical. Dùng lại `ImagingStudy` theo UID và liên kết `Binary` bằng `securityContext`. Công cụ nhập dùng quyền `LinkImaging` qua API và kiểm tra bản gốc trong Orthanc. |
| `Hospital.Imaging/`, `HospitalImagingImporter/` | Giữ công cụ tạo tệp giả lập và lệnh chuẩn bị Patient. Lệnh kiểm tra và nhập DICOM dùng phiên HospitalApi. |
| `HospitalApi/deployment/`, `docs/CLINICAL-ABAC-CPABE.md` | Mở các tuyến riêng cho API nhập và xác minh DICOM, cấu hình proxy mTLS và cập nhật quy trình triển khai. Phân công dùng migration workflow hiện có. |
| `HospitalApi.SmokeTests/`, `HospitalUsers.ImagingSmokeTests/` | Kiểm tra nhập lại, UID trùng, bảo toàn ID và metadata FHIR, xem ảnh bằng CP-ABE, thu hồi và đổi khóa. |

Các kiểm thử API với FHIR giả lập và kiểm thử WinForms dùng DICOM cùng khóa CP-ABE thật đã đạt. Kiểm thử Docker xác minh plugin giữ ảnh mã hóa, đối chiếu SHA-256 và chỉ đổi khóa ảnh của bệnh nhân được chọn. Xem hướng dẫn vận hành và lệnh chạy lại trong [CLINICAL-ABAC-CPABE.md](CLINICAL-ABAC-CPABE.md). Azure FHIR và SQL Server của môi trường triển khai chưa được chạy thử trong đợt này.
