# HIỂU VÀ TỰ PHÁT TRIỂN DỰ ÁN BỆNH VIỆN

## Tài liệu học tập cho nhóm bốn sinh viên

**Lập trình mạng + Mật mã học | Mức căn bản | 13/10/2026**

Nguyễn Đăng Khiêm · Bùi Mạnh Khôi · Nguyễn Lương Anh Khoa · Lê Đăng Khoa

Tài liệu này giúp nhóm hiểu hệ thống đang có, giải thích được lựa chọn thiết kế và tự làm phần tiếp theo. Đây là hướng dẫn học và kế hoạch phát triển; không phải tuyên bố mọi tính năng bên dưới đã được triển khai.

### Sau khi đọc, mỗi người nên làm được gì?

- Vẽ đường đi từ một nút bấm đến server và database.
- Phân biệt danh tính, tài khoản, đăng nhập và quyền truy cập.
- Tìm được file cần sửa khi thêm một chức năng.
- Viết một chức năng nhỏ có cả giao diện, server, database và kiểm thử.
- Giải thích phần Lập trình mạng khác phần Mật mã học ở đâu.

### Cách đọc để không bị ngợp

**Lượt 1:** đọc mục 1–6 để hiểu ý tưởng và code hiện tại. Chưa cần học CP-ABE.

**Lượt 2:** làm các bước ở mục 9–10. Đích đầu tiên là một chức năng nhỏ chạy được từ đầu đến cuối.

**Lượt 3:** học socket, phân quyền và mật mã ở mục 11–15; chia việc theo mục 16. Dùng mục 17–19 để kiểm tra mức hiểu.

### Quy ước quan trọng

**ĐÃ CÓ:** quan sát trong mã nguồn đã kiểm thử tại commit `c99f2b5`. **ĐỀ XUẤT:** thiết kế để nhóm tự phát triển. **BÀI TẬP:** ví dụ học, chưa tích hợp vào phần mềm.

Kho mã nguồn: [Networking-Lab, nhánh feature/hospital-internet-api](https://github.com/25520840-code/Networking-Lab/tree/feature/hospital-internet-api). Báo cáo kiểm thử đã nộp ở commit `d65428b`. Hướng dẫn này không thay đổi mã nguồn ứng dụng.

<!-- page -->

## 1. Hypothesis: nhóm đang giả định điều gì?

“Hypothesis” là một phát biểu cần kiểm chứng. Trong dự án này, nhóm còn có **giả định nghiệp vụ**: bệnh viện biết ai là nhân viên và ai là bệnh nhân; hệ thống dùng thông tin đó để quyết định cấp quyền.

### Phát biểu lại ý tưởng của nhóm

> Hệ thống cho nhân viên kích hoạt tài khoản dựa trên danh sách do bệnh viện quản lý. Vai trò và quyền truy cập được người có thẩm quyền xác minh, không lấy trực tiếp từ lời khai của người đăng ký. Bệnh nhân chỉ được đọc hồ sơ đã được liên kết đúng với danh tính của họ. Nhóm sẽ kiểm chứng việc ngăn cấp quyền sai bằng các ca truy cập trái phép có chủ đích.

Không nên viết “khác Google nên an toàn hơn”. Đăng nhập Google giải quyết một phần xác thực tài khoản; nó không tự xác nhận một người là bác sĩ của bệnh viện. Đăng ký bằng cách tự gõ cũng không tự làm hệ thống an toàn. Yếu tố cần kiểm chứng là **nguồn xác minh danh tính, quy trình cấp quyền và kiểm tra quyền tại server**.

### Ba giả thuyết có thể kiểm tra

| Giả thuyết | Cách kiểm tra trong đồ án | Kết quả mong đợi |
| --- | --- | --- |
| Người ngoài không tự nhận quyền nhân viên | Dùng mã không nằm trong StaffDirectory; sửa trường role trong request | Không được kích hoạt quyền nhân viên |
| Có tài khoản không đồng nghĩa được xem mọi hồ sơ | Bệnh nhân A yêu cầu hồ sơ B; bác sĩ ngoài nhóm điều trị yêu cầu hồ sơ | Server từ chối dù token hợp lệ |
| Quyền bị thu hồi có tác dụng với yêu cầu mới | Duyệt rồi thu hồi quyền; dùng lại phiên cũ | Yêu cầu mới bị từ chối theo chính sách |

**Đây là tiêu chí đề xuất, chưa phải kết quả đã đạt.** Ghi số ca thử, số lần truy cập trái phép thành công và thời gian từ thu hồi đến khi yêu cầu mới bị chặn. Một bộ ca đều bị chặn không chứng minh hệ thống không còn lỗ hổng khác.

### Lợi ích và đánh đổi

Cấp quyền từ danh sách có kiểm soát giúp giảm việc tự khai vai trò. Đổi lại, bệnh viện phải duy trì dữ liệu đúng, xử lý người trùng tên, người nghỉ việc và thời gian chờ duyệt. Admin cũng có thể cấp nhầm quyền hoặc bị chiếm tài khoản. Cần audit và khả năng thu hồi, không chỉ một nút “Duyệt”.

<!-- page -->

## 2. Dự án hiện tại và đích đến là hai thứ khác nhau

**ĐÃ CÓ:** ứng dụng WinForms quản lý tài khoản, SQL Server và API HTTPS. **ĐỀ XUẤT:** cổng nhân viên/bệnh nhân, dữ liệu y tế, socket và lớp mật mã nâng cao.

| Phần | Hiện tại | Bước tiếp theo |
| --- | --- | --- |
| Login / Register / Main | Có form, Designer, validation và SQL | Hiểu và giữ bộ kiểm thử |
| OTP / quên mật khẩu | Có trong chế độ API | Kiểm tra vận hành SMTP riêng |
| Admin | Có duyệt vai trò, từ chối, audit | Tách nguồn nhân viên đáng tin khỏi đăng ký |
| Người phải có sẵn trong DB | Chưa có StaffDirectory để thực thi ý tưởng này | Thiết kế kích hoạt và liên kết danh tính |
| Bệnh nhân / đặt lịch | Chưa có | Chỉ thêm sau luồng nhân viên tối thiểu |
| Giao thức TCP tự viết | Chưa có trong ứng dụng | Framing, nhiều kết nối, TLS, ngắt kết nối |
| ABAC / CP-ABE / nhiều authority | Chưa có hệ thống hoàn chỉnh | Thực hiện từng lớp, kiểm thử riêng |
| ESP32 CSI / FHIR | Chưa tích hợp | Simulator và dữ liệu tổng hợp trước |

### Hai chế độ đang tồn tại

```text
Bài tập 2.2:
WinForms -> AuthService -> UserRepository -> SQL Server

Chế độ Internet:
WinForms -> HospitalApiClient -> HTTPS -> HospitalApi
                                       -> UserRepository -> SQL Server
                                       -> SMTP -> email OTP
```

SQL Server là yêu cầu của bài 2.2 theo tài liệu môn học. File schema PostgreSQL tham khảo không có nghĩa code đã chuyển sang PostgreSQL. Repository hiện dùng `Microsoft.Data.SqlClient`.

Chế độ trực tiếp phù hợp phạm vi bài tập. Đích của đồ án là client gửi yêu cầu tới server; server giữ credential database và kiểm quyền. Không đưa credential DB vào bản EXE phát cho người dùng.

### Kết quả đã kiểm chứng

Bản ngày 13/10 có 28 kiểm tra WinForms, 51 API/OTP, 10 SQL và 26 UI/SQL cô lập đạt. Đây là các bộ có phạm vi chồng lặp. Bộ API dùng hộp thư giả; kết quả không chứng minh Gmail gửi thật hoặc CP-ABE đã hoạt động. Bằng chứng nằm trong `reports/evidence/2026-10-13`.

<!-- page -->

## 3. Client–server: hiểu bằng một yêu cầu xem hồ sơ

Client là chương trình phía người dùng. Server là chương trình nhận yêu cầu và xử lý. Database là nơi giữ dữ liệu lâu dài. Ubuntu PC có thể chạy cả server và database; laptop Windows chạy client. Một máy cũng có thể chạy nhiều vai trò khi thử nghiệm.

### Ví dụ: bấm “Xem hồ sơ của tôi”

1. WinForms nhận sự kiện Click và gọi dịch vụ client.
2. Client gửi request tới một endpoint, ví dụ `GET /api/me`, kèm token phiên.
3. Server kiểm tra token rồi xác định người dùng từ dữ liệu đáng tin.
4. Server lấy dữ liệu qua repository và tạo response chỉ chứa trường được phép.
5. Client đọc response và cập nhật các Label/TextBox.

```text
[Nút bấm] -> [Request + token] -> [Server kiểm tra]
                                      |
                                      v
                              [Repository -> Database]
                                      |
[Hiển thị] <- [Response JSON] <--------+
```

| Từ cần biết | Nghĩa trong dự án |
| --- | --- |
| IP / port | Địa chỉ máy và cổng của dịch vụ trên máy đó |
| API / endpoint | Cách chương trình gọi chức năng / địa chỉ của một chức năng |
| Request / response | Yêu cầu client gửi / kết quả server trả |
| JSON / DTO | Dạng biểu diễn dữ liệu / đối tượng chứa dữ liệu trao đổi |
| Database / DBMS | Dữ liệu được tổ chức / phần mềm quản lý như SQL Server |
| Session / token | Phiên đã xác thực / chuỗi client dùng để chứng minh đang có phiên |
| Repository | Lớp tập trung việc truy vấn database |

**API không phải database và không phải một màn hình.** Nó có thể trả hồ sơ, kiểm OTP, đặt lịch hoặc từ chối một yêu cầu. `GET` thường dùng đọc; `POST` gửi yêu cầu tạo hoặc thực hiện hành động. `401` nghĩa thiếu phiên hợp lệ, `403` nghĩa không được phép, `503` nghĩa dịch vụ không xử lý được lúc đó.

Token là dữ liệu nhạy cảm: ai lấy được có thể sử dụng phiên trong phạm vi server cho phép. Không ghi token vào screenshot hoặc log công khai.

<!-- page -->

## 4. Đọc code theo thứ tự nào?

Không đọc toàn bộ repository từ trên xuống. Chọn một hành động, rồi đi theo đường gọi của nó. Bắt đầu với login và chỉ sau đó mới đọc OTP.

| Thứ tự | File hoặc thư mục | Câu hỏi cần trả lời |
| --- | --- | --- |
| 1 | HospitalUsers/Program.cs | Chương trình bắt đầu ở đâu? Chọn API hay SQL trực tiếp thế nào? |
| 2 | Forms/LoginForm.Designer.cs | Tên control, TabIndex, AcceptButton nằm ở đâu? |
| 3 | Forms/LoginForm.cs | Click gọi hàm nào? Lúc chờ thì UI thay đổi ra sao? |
| 4 | Services/ServiceContracts.cs | Form đòi dịch vụ cung cấp những thao tác nào? |
| 5 | Services/HospitalApiClient.cs | Dữ liệu được gửi tới endpoint nào? Token lưu ở đâu? |
| 6 | HospitalApi/Program.cs | Endpoint gọi dịch vụ nào? Filter xác thực/admin chạy ở đâu? |
| 7 | HospitalApi/OtpAuthService.cs | Khi nào mới tạo user hoặc session? |
| 8 | Services/AuthService.cs | Validation, verify mật khẩu và lỗi được xử lý thế nào? |
| 9 | Data/UserRepository.cs | SELECT/INSERT/UPDATE ở đâu và dùng tham số gì? |
| 10 | Security/PasswordHasher.cs | Salt/hash được tạo và kiểm tra ra sao? |

### Vì sao một form có nhiều file?

`LoginForm.cs` chứa hành vi. `LoginForm.Designer.cs` chủ yếu chứa `InitializeComponent`: tạo nút, đặt vị trí, màu, tên và thuộc tính. Hai file dùng `partial class` nên khi biên dịch trở thành cùng một lớp. `.resx` chứa tài nguyên của form. Tên thông dụng là `.Designer.cs`, không phải `.design.cs`.

### Interface giúp được gì?

`IAuthService` là một hợp đồng: có những hàm như đăng nhập và đăng ký. Form không cần biết thao tác đó dùng SQL trực tiếp, HTTP hay repository giả. Nhờ vậy có thể thử giao diện mà không gửi email thật. Interface không tự bảo mật dữ liệu; nó giúp tách trách nhiệm và thay thế phần triển khai.

### Cách học chủ động

Đặt breakpoint tại `LoginForm.SubmitAsync`, rồi tại dịch vụ tương ứng. Với API, client và server là hai process nên phải debug cả hai hoặc đối chiếu log. Chỉ quan sát tên bước, mã lỗi và request ID; không chụp password/token. Sau đó mỗi người tự vẽ lại sơ đồ từ trí nhớ.

<!-- page -->

## 5. Giải thích một đoạn code hiện có

Trích phần đầu `LoginForm.SubmitAsync` ở commit `c99f2b5`. Đây là code đang có; phần xử lý thành công/thất bại phía sau được lược bỏ để dễ đọc.

```csharp
if (busy) return;
lblLoiTaiKhoan.Text = lblLoiMatKhau.Text = lblThongBao.Text = "";
SetBusy(true);
var result = await service.LoginAsync(txtTenDangNhap.Text,
                                      txtMatKhau.Text);
txtMatKhau.Clear();
if (service is IOtpAuthService otp &&
    (result.DeliveryTicket is not null ||
     result.ChallengeId is not null))
    result = OtpForm.Complete(this, otp, result);
SetBusy(false);
```

| Đoạn | Giải thích |
| --- | --- |
| if (busy) return | Đang xử lý thì bỏ lần bấm tiếp; hạn chế gửi lặp từ UI |
| Các Label = chuỗi rỗng | Xóa lỗi của lần thử trước |
| SetBusy(true) | Khóa controls và đổi trạng thái nút để báo đang chờ |
| await service.LoginAsync | Chờ kết quả dịch vụ mà không chặn luồng UI trong thời gian chờ I/O |
| Clear | Xóa mật khẩu đang hiển thị trong ô nhập |
| is IOtpAuthService otp | Kiểm tra dịch vụ hiện tại có hỗ trợ luồng OTP không |
| DeliveryTicket / ChallengeId | Server yêu cầu bước nhận OTP hoặc nhập OTP; chưa có phiên cuối cùng |
| OtpForm.Complete | Chạy các form của bước OTP và trả kết quả tiếp theo |
| SetBusy(false) | Cho phép thao tác tiếp sau khi kết thúc |

`var` không có nghĩa “không có kiểu”; trình biên dịch suy ra kiểu từ giá trị. `await` không có nghĩa mọi công việc tự chạy trên một luồng mới. Trong lúc chờ mạng, vòng lặp giao diện có thể tiếp tục xử lý thông điệp.

### Điều nhóm cần suy nghĩ khi tự viết

Nếu một exception bất ngờ thoát ra trước `SetBusy(false)`, UI có thể còn bị khóa. Với chức năng mới, đặt bước khôi phục trạng thái trong `finally` và xử lý lỗi phù hợp. Đây là hướng cải thiện cần kiểm thử, không phải khẳng định đoạn code trên đã dùng `finally`.

**Bài tập:** giải thích vì sao chỉ vô hiệu hóa nút trên client chưa đủ chống gửi request trùng. Đáp án: người dùng có thể gọi API trực tiếp; server vẫn cần ràng buộc, transaction hoặc quy tắc chống lặp tùy hành động.

<!-- page -->

## 6. Đăng ký, đăng nhập và quên mật khẩu

### ĐÃ CÓ: đăng ký trong chế độ API

1. RegisterForm thu thập dữ liệu; validation tại client giúp phản hồi sớm.
2. API kiểm tra lại dữ liệu và kiểm tra trùng bằng repository.
3. Server tạo salt/hash; dữ liệu chờ xác minh không giữ mật khẩu nguyên văn trong payload OTP.
4. Server cấp DeliveryTicket; người dùng nhập email nhận OTP trùng email đăng ký.
5. Server gửi OTP; xác minh mã thành công mới thêm user vào database.
6. User mới chờ admin duyệt vai trò. Tài khoản được xem hồ sơ cá nhân theo phạm vi bài tập; chưa có dữ liệu lâm sàng để cấp quyền.

### ĐÃ CÓ: đăng nhập trong chế độ API

```text
Mã/email + mật khẩu
    -> verify hash
    -> bước nhận và nhập OTP
    -> verify OTP
    -> tạo session/token
    -> mở MainForm
```

`DeliveryTicket` là vé để tiếp tục bước gửi mã; `ChallengeId` xác định lần xác minh; `AccessToken` dùng cho phiên đăng nhập. Chúng có mục đích khác nhau, không dùng thay nhau.

OTP hiện hết hạn sau 5 phút và có giới hạn số lần thử. Session hiện có thời hạn 8 giờ, lưu trong bộ nhớ server; khởi động lại process làm mất các phiên. Đây là hành vi của bản hiện tại, không phải cấu hình phù hợp với mọi bệnh viện.

### ĐÃ CÓ: quên mật khẩu

Định danh → nhập email đã đăng ký → OTP → quyền đổi mật khẩu ngắn hạn → mật khẩu mới → thu hồi phiên cũ → đăng nhập lại. Server kiểm tra credential version để hạn chế sử dụng yêu cầu cũ sau khi mật khẩu đã đổi.

### Ba điều dễ nhầm

- Email OTP xác nhận quyền kiểm soát hộp thư tại thời điểm đó; không xác nhận chuyên môn hoặc tư cách nhân viên.
- Form nhập nơi nhận OTP hiện không cho chuyển mã tới một email tùy ý. Nếu cho đổi tự do trong login, kẻ biết mật khẩu có thể gửi mã về email của mình.
- Đổi email nhận OTP là một chức năng bảo mật riêng: cần xác thực lại, xác minh địa chỉ mới và audit. Không sửa thành một ô tùy chọn trong login.

Các luồng trên thuộc chế độ API. Chế độ SQL trực tiếp của bài 2.2 không có bước email OTP này.

<!-- page -->

## 7. Thiết kế đúng ý tưởng “có sẵn trong database”

**ĐỀ XUẤT.** Người đã có hồ sơ trong bệnh viện chưa chắc đã có tài khoản đăng nhập. Cần tách hai khái niệm để tránh mâu thuẫn “phải có account mới đăng ký account”.

### Nhân viên: kích hoạt từ danh sách đã xác minh

1. Nhân sự/admin nhập StaffDirectory từ nguồn bệnh viện kiểm soát.
2. Bản ghi chứa mã nhân viên, liên hệ đã xác minh, khoa, trạng thái làm việc. Chưa cần password.
3. Nhân viên nhận lời mời kích hoạt ngắn hạn hoặc hoàn thành quy trình xác minh đã chốt.
4. Server liên kết Users với đúng StaffDirectory; không chỉ tin mã BV người dùng gõ.
5. Admin duyệt vai trò từ nguồn có thẩm quyền. Mỗi thay đổi quyền có audit.
6. Khi nghỉ việc: chặn truy cập mới và thu hồi phiên/quyền theo chính sách.

### Bệnh nhân: hai đường vào, cùng nguyên tắc đọc đúng hồ sơ

| Nhóm | Được làm trước khi liên kết hồ sơ | Cách có quyền đọc hồ sơ |
| --- | --- | --- |
| Đã khám offline | Tạo tài khoản hoặc nhận lời mời | Nhân viên xác minh, liên kết đúng PatientId |
| Chỉ muốn đặt lịch | Tạo tài khoản giới hạn và yêu cầu lịch hẹn | Khi có hồ sơ được xác minh, liên kết PatientId |

Không tự nối hồ sơ chỉ vì cùng tên, ngày sinh hoặc một số ID người dùng nhập. Mã mời một lần tới liên hệ bệnh viện đã xác minh hoặc xác minh trực tiếp là các lựa chọn để nhóm mô hình hóa. Phải thử trường hợp hai người trùng tên.

### Giấy tờ định danh lưu ở đâu?

Giữ `PatientId` nội bộ làm khóa chính. Thông tin giấy tờ nằm ở bảng riêng gồm loại, đơn vị cấp, giá trị được bảo vệ và trạng thái xác minh; UI chỉ hiện phần đã che khi đủ quyền. Không dùng số giấy tờ làm password hoặc làm bằng chứng duy nhất để lấy hồ sơ.

Trong demo chỉ dùng dữ liệu tổng hợp, ví dụ nhãn “ID-TEST-A”; không cần thu ảnh giấy tờ của các bạn. Trường hợp chưa có giấy tờ/người giám hộ là ngoại lệ nghiệp vụ phải thiết kế nếu đưa vào phạm vi, không âm thầm bỏ qua.

**Giới hạn khối lượng:** làm nhân viên trước; sau đó bệnh nhân chỉ đọc hồ sơ của mình. Đặt lịch, thanh toán và toàn bộ quản lý khám chữa bệnh là các hạng mục riêng.

<!-- page -->

## 8. Database: vẽ quan hệ trước khi viết SQL

**ĐÃ CÓ:** `Users`, thông tin profile, vai trò đề nghị/đã duyệt và `ApprovalAudit`. **ĐỀ XUẤT** dưới đây dùng tên dễ hiểu, chưa phải migration của repository.

```text
StaffDirectory 1 --- 0..1 Users 0..1 --- 1 Patients
                       |                  |
                       |                  +---< MedicalRecords
                       +---< AuditEvents

StaffDirectory >---< Patients qua CareAssignments
```

Sơ đồ là hai liên kết tùy chọn; không bắt mọi user vừa là nhân viên vừa là bệnh nhân. Một người có thể có cả hai tư cách, nhưng quyền phải xét theo hành động và ngữ cảnh.

| Bảng đề xuất | Mục đích | Ràng buộc cần nghĩ tới |
| --- | --- | --- |
| StaffDirectory | Danh sách nhân viên được xác minh | StaffCode duy nhất, trạng thái làm việc |
| Users | Credential và trạng thái tài khoản | Định danh duy nhất; không có plaintext password |
| Patients | Hồ sơ danh tính bệnh nhân | PatientId nội bộ; liên kết account được xác minh |
| MedicalRecords | Hồ sơ giả lập để đọc và bảo vệ | PatientId là khóa ngoại; owner không do client tự gán |
| CareAssignments | Ai được giao chăm sóc ai | Thời gian hiệu lực, người cấp, trạng thái |
| AuditEvents | Ai làm gì, lúc nào, kết quả | Ghi user/resource/action; không ghi password/OTP |

**Khóa chính** xác định một dòng. **Khóa ngoại** trỏ tới dòng liên quan. **UNIQUE** ngăn dữ liệu trùng theo quy tắc. **Transaction** gom nhiều thay đổi thành một việc: cùng thành công hoặc cùng hoàn tác.

Ví dụ duyệt: cập nhật trạng thái tài khoản và thêm audit nên nằm trong cùng transaction. Nếu chỉ cập nhật xong rồi ghi audit thất bại, nhóm mất bằng chứng ai đã duyệt.

### Quy trình thay đổi schema

Viết file migration mới → chạy trên DB thử → kiểm tra dữ liệu cũ → kiểm tra quyền DB của ứng dụng → chạy bộ test → sao lưu trước khi áp dụng môi trường dùng chung. Không sửa trực tiếp database chung rồi quên lưu script vào Git.

Tiếp tục dùng SQL Server để học luồng đang chạy. Nếu đồ án chọn PostgreSQL sau này, phải đổi provider, truy vấn T-SQL, stored procedure, kiểu dữ liệu, migration và chạy lại kiểm thử. Đổi đuôi file SQL là chưa đủ.

<!-- page -->

## 9. Bước 0–3: bắt đầu từ nền đang chạy

### Bước 0 — Viết một trang phạm vi

Ghi ba cột: bắt buộc môn học, nhóm muốn làm, để sau. Bài tập 2.2 khác đồ án mạng; đề xuất Topic 24 khác thang điểm mật mã đã được giảng viên xác nhận. Chốt phần mật mã bắt buộc trước khi hứa hoàn thành toàn bộ.

**Đầu ra:** nhóm thống nhất một use case đầu tiên: “người đã đăng nhập xem hồ sơ của chính mình”. Chưa thêm CSI hay CP-ABE vào use case này.

### Bước 1 — Mỗi người chạy được cùng một phiên bản

Từ thư mục repository trong PowerShell:

```powershell
git status
git switch feature/hospital-internet-api
git pull --ff-only
dotnet build HospitalUsers/HospitalUsers.csproj -c Release
dotnet run --project HospitalApi.SmokeTests -c Release
```

Nếu có thay đổi riêng, lưu chúng trước khi đổi nhánh. Lệnh build tạo chương trình; smoke test kiểm tra API bằng môi trường giả. Build đạt không có nghĩa đã kết nối Ubuntu hoặc gửi OTP thật. Chưa có cấu hình riêng thì dùng self-test trước.

### Bước 2 — Chạy một vòng và ghi lại đường đi

Mỗi người mở một form, tìm sự kiện Click, ghi tên dịch vụ, endpoint và câu truy vấn liên quan. Đổi một nhãn vô hại trên nhánh cá nhân để hiểu build, chạy và review. Không dùng lần học đầu để sửa đồng thời UI, auth và database.

**Đầu ra:** một sơ đồ sáu ô và một giải thích miệng hai phút. Bạn khác phải chỉ được dữ liệu đang nằm ở client hay server tại mỗi bước.

### Bước 3 — Tạo dữ liệu thử tối thiểu

Chuẩn bị admin thử, nhân viên chờ duyệt, nhân viên được duyệt, bệnh nhân A và B khi có module bệnh nhân. Mọi email/ID trong dữ liệu mẫu đều được ghi rõ là tổng hợp. Cấu hình bí mật nằm ngoài repository.

**Đạt khi:** cùng request thành công có thể lặp lại; biết reset DB thử; không phải sửa database thật mỗi lần test. Không cần mỗi bạn tự triển khai cả Ubuntu ngay ngày đầu.

<!-- page -->

## 10. Bước 4–6: tự thêm một chức năng nhỏ

**BÀI TẬP ĐỀ XUẤT:** thêm “xem hồ sơ bệnh nhân của chính mình” với hai hồ sơ tổng hợp. Endpoint sau chưa có trong phần mềm.

### Bước 4 — Viết hợp đồng trước

```text
GET /api/patient/me/records
Request: token cua phien dang nhap
Response 200: danh sach RecordId, Title, CreatedAt
Response 401: chua co phien hop le
Response 403: chua lien ket benh nhan / khong du quyen
```

Không yêu cầu client tự chọn “tôi là PatientId nào”. Server tìm PatientId từ liên kết tài khoản đã xác minh. Chỉ trả danh sách metadata trước; đọc nội dung là một hành động cần kiểm quyền riêng.

### Bước 5 — Viết phía server theo từng lớp

1. Tạo DTO `RecordSummary` chỉ chứa trường giao diện cần.
2. Viết migration cho Patients và MedicalRecords trên DB thử.
3. Viết repository tìm PatientId theo UserId, rồi truy vấn hồ sơ theo PatientId bằng tham số.
4. Viết service kiểm tra trạng thái tài khoản và liên kết trước khi gọi repository.
5. Viết endpoint lấy UserId từ phiên đã xác thực, gọi service và ánh xạ lỗi.

```text
ReadMyRecords(session):                 # ma gia, khong phai C#
    user = authenticate(session)
    patient = findVerifiedPatient(user.id)
    if patient is missing: deny
    records = repository.listByPatient(patient.id)
    audit(user.id, "list_records", "allowed")
    return safeSummaries(records)
```

### Bước 6 — Nối UI và kiểm tra

Thêm phương thức client gọi endpoint → thêm nút “Hồ sơ của tôi” → khóa nút khi chờ → hiển thị danh sách hoặc thông báo rỗng/lỗi → luôn bật lại nút sau xử lý.

**Bộ thử tối thiểu:** A thấy hồ sơ A; B thấy hồ sơ B; user chưa liên kết bị chặn; token sai bị chặn; DB dừng không làm văng UI. Thêm test gọi endpoint đọc một RecordId của B bằng tài khoản A khi có chức năng đọc chi tiết.

Đây là một lát cắt hoàn chỉnh qua UI, mạng, nghiệp vụ và DB. Nhóm hiểu lát cắt này rồi mới nhân rộng sang lịch hẹn hoặc luồng giám sát.

<!-- page -->

## 11. Bước 7: làm phần Lập trình mạng bằng socket

Tài liệu đồ án yêu cầu GUI, ít nhất hai client, database, đặc tả giao thức và quản lý nhiều kết nối. API HTTP hiện tại hữu ích, nhưng chưa chứng minh nhóm tự viết phần giao thức socket theo yêu cầu này. Không cần tự viết lại TCP/IP của hệ điều hành.

### TCP chưa biết “một tin nhắn JSON” là gì

TCP cung cấp dòng byte có thứ tự. Một lần gửi có thể được nhận qua nhiều lần đọc; nhiều lần gửi có thể được đọc cùng lúc. Vì thế nhóm phải quy định ranh giới thông điệp, gọi là framing. [RFC 9293](https://www.rfc-editor.org/rfc/rfc9293.html)

**ĐỀ XUẤT:** mỗi frame gồm 4 byte độ dài big-endian, sau đó là N byte JSON UTF-8. Giới hạn ví dụ 64 KiB cho lệnh điều khiển; file lớn cần giao thức khác hoặc chia khối.

```text
[4 byte: N] [N byte JSON UTF-8]

{"v":1,"id":"r-001","type":"ping","payload":{}}
{"v":1,"id":"r-001","ok":true,"payload":{"pong":true}}
```

`v` là phiên bản; `id` nối response với request; `type` là lệnh; `payload` là dữ liệu. `ping` chỉ chứng minh đường truyền còn phản hồi, chưa chứng minh DB hay SMTP hoạt động.

### Trình tự thực hiện

1. Console server với `TcpListener`; console client với `TcpClient`; echo trên loopback.
2. Tách `FrameCodec` dùng chung, xử lý thiếu byte, frame quá lớn và UTF-8.
3. Chạy hai client; mỗi kết nối có vòng đọc riêng, timeout và cancellation.
4. Một hàng đợi ghi hoặc khóa bất đồng bộ cho mỗi connection để frame không trộn.
5. Bọc luồng bằng TLS có xác minh chứng thư trước khi gửi credential.
6. Đưa một lệnh nghiệp vụ thật qua socket; dùng lại dịch vụ, không viết lại SQL trong handler.

Microsoft mô tả `TcpClient`/`TcpListener` và `NetworkStream` tại [TCP overview](https://learn.microsoft.com/en-us/dotnet/fundamentals/networking/sockets/tcp-classes). Đây là công cụ; nhóm vẫn phải thiết kế luật request/response, auth, lỗi và vòng đời kết nối.

**Đạt khi:** client chậm không chặn client khác; tiếng Việt không lỗi; rút mạng một client không làm chết server. Một echo server chưa hoàn thành đồ án nghiệp vụ.

<!-- page -->

## 12. Đọc một frame: ví dụ C# để tự thực hành

**BÀI TẬP, chưa tích hợp.** Đặt hàm trong một lớp; cần `System.IO`, `System.Text`, `System.Buffers.Binary`, `System.Threading` và `System.Threading.Tasks`. Ví dụ chỉ đọc một frame, không gồm server hoàn chỉnh.

```csharp
static async Task<string> ReadFrameAsync(
    Stream stream, CancellationToken ct)
{
    byte[] header = new byte[4];
    await stream.ReadExactlyAsync(header, ct);

    int length = BinaryPrimitives.ReadInt32BigEndian(header);
    if (length < 1 || length > 64 * 1024)
        throw new InvalidDataException("Invalid frame size");

    byte[] body = new byte[length];
    await stream.ReadExactlyAsync(body, ct);
    return new UTF8Encoding(false, true).GetString(body);
}
```

| Dòng / nhóm | Tại sao cần? |
| --- | --- |
| Stream stream | Có thể nhận luồng TCP hoặc luồng đã bọc TLS |
| CancellationToken ct | Cho phép hủy khi shutdown hoặc hết thời hạn |
| header 4 byte | Lấy độ dài trước khi cấp phát phần thân |
| ReadExactlyAsync | Đọc đủ số byte hoặc báo lỗi khi luồng kết thúc sớm |
| ReadInt32BigEndian | Hai bên thống nhất thứ tự byte, không phụ thuộc CPU |
| Giới hạn length | Từ chối độ dài vô lý trước khi cấp phát bộ nhớ |
| UTF8Encoding(false, true) | Giải mã UTF-8 và báo lỗi nếu byte không hợp lệ |

Hàm này chưa xác minh JSON, loại lệnh, token hoặc quyền. Handler phía trên vẫn phải làm các việc đó. Khi kết nối đóng giữa frame, bắt lỗi tại phạm vi kết nối và dọn tài nguyên; không tiếp tục đọc một frame đã hỏng.

### Phía gửi phải làm phần đối xứng

JSON → byte UTF-8 → tính số **byte**, không dùng số ký tự → ghi độ dài big-endian → ghi body. Hai lần ghi thuộc cùng một frame phải được bảo vệ khỏi các tác vụ ghi xen vào trên cùng connection.

**Bài thử:** truyền header thành 1 + 3 byte; truyền body thành nhiều đoạn; gửi hai frame liền nhau; gửi length vượt giới hạn; ngắt giữa body. Đáp án mong đợi: dữ liệu hợp lệ đọc đúng, dữ liệu lỗi bị từ chối có kiểm soát. Đây là kế hoạch test, không phải log test đã chạy cho ví dụ này.

<!-- page -->

## 13. Bước 8: đặt đúng cơ chế bảo vệ vào đúng chỗ

| Cơ chế | Trả lời câu hỏi gì? | Không tự giải quyết điều gì? |
| --- | --- | --- |
| Password hash + salt | Mật khẩu nhập có khớp bản dẫn xuất đã lưu? | Quyền đọc hồ sơ |
| OTP | Có hoàn thành thêm bước kiểm soát hộp thư? | Người đó có thật sự là bác sĩ? |
| Session/token | Request gắn với phiên nào? | Được đọc mọi tài nguyên? |
| TLS | Kênh truyền có được bảo vệ và xác thực đầu bên kia? | Dữ liệu lưu trữ hoặc endpoint bị chiếm |
| RBAC | Vai trò này được làm nhóm hành động nào? | Đúng bệnh nhân, đúng ca trực? |
| ABAC | Thuộc tính người/tài nguyên/ngữ cảnh có thỏa luật? | Giữ bí mật plaintext đã tải về |
| Mã hóa dữ liệu | Không có khóa thì không đọc được nội dung | Ai nên được cấp khóa? |

### Từ RBAC tới ABAC bằng một ví dụ

RBAC đơn giản: “bác sĩ được đọc hồ sơ”. Với bệnh viện, điều này quá rộng. Luật đề xuất chặt hơn: bác sĩ đã duyệt, đang được phân công cho bệnh nhân đó, hành động là đọc, tài khoản còn hoạt động và mục đích truy cập hợp lệ.

Các giá trị phải lấy từ phiên và dữ liệu server đã xác minh. Client gửi `role=Doctor` không khiến người đó trở thành bác sĩ. Ẩn nút là hỗ trợ giao diện; kiểm quyền phải có ở server cho từng tài nguyên. OWASP khuyến nghị quyền tối thiểu, từ chối mặc định và xác minh quyền trên mọi request: [Authorization Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html).

### PasswordHasher hiện tại

Code dùng PBKDF2-HMAC-SHA256, 600.000 vòng, salt 16 byte ngẫu nhiên và hash 32 byte. Base64 chỉ là cách biểu diễn byte thành chữ, không phải một lớp mã hóa bổ sung. Salt làm hai tài khoản cùng mật khẩu có đầu ra khác nhau.

Không tự đổi hằng số Iterations rồi mong tài khoản cũ vẫn đăng nhập được. Muốn nâng cấp phải lưu phiên bản/thuật toán/tham số, kiểm tra hash cũ và rehash sau lần xác thực thành công. Đây là một hạng mục riêng, chưa có trong bản hiện tại.

**Bài tập phân quyền:** gọi API bằng tài khoản thường dù nút Admin đã ẩn; kết quả phải bị chặn. Sau đó thử đúng vai trò nhưng sai bệnh nhân. Hai phép thử bảo vệ hai vấn đề khác nhau.

<!-- page -->

## 14. Bước 9: làm phần Mật mã học theo từng tầng

**ĐỀ XUẤT.** Không bắt đầu bằng tự sáng chế thuật toán. Chốt mô hình đe dọa: kẻ tấn công đọc bản sao DB, sửa ciphertext, dùng sai thuộc tính hoặc giữ credential đã bị thu hồi. Nêu rõ thành phần nào vẫn được tin cậy.

### Tầng 1 — AES-GCM với một hồ sơ giả

Sinh khóa dữ liệu DEK; mã hóa payload; lưu nonce, ciphertext và tag. Nonce phải duy nhất cho mỗi lần mã hóa dưới cùng một khóa; không cố định nonce. Ràng buộc metadata cần bảo vệ bằng associated data. Giải mã phải từ chối nếu kiểm tra tag thất bại. GCM là một chế độ mã hóa có xác thực: [NIST SP 800-38D](https://csrc.nist.gov/pubs/sp/800/38/d/final).

**Đạt khi:** đọc lại đúng dữ liệu; sửa một byte bị phát hiện; DB không chứa plaintext hoặc khóa giải mã đặt ngay cạnh ciphertext mà ai đọc DB cũng lấy được.

### Tầng 2 — CP-ABE bảo vệ khả năng lấy DEK

CP-ABE gắn chính sách vào ciphertext; khóa người dùng có thuộc tính. Ví dụ chính sách học tập: `HospitalA AND Doctor AND Epoch7`. Dùng AES cho nội dung, dùng cơ chế ABE đã chọn để bảo vệ DEK hoặc vật liệu dùng dẫn xuất DEK đúng theo thư viện/scheme. [Bethencourt, Sahai và Waters](https://www.cs.utexas.edu/~bwaters/publications/papers/cp-abe.pdf)

ABAC kiểm điều kiện động mỗi request; ABE ràng buộc khả năng giải mã. Không nhét mọi thay đổi ca trực vào ciphertext rồi coi đã giải quyết phân quyền. Trước hết chạy demo ABE một authority bằng thư viện đã chọn; chưa nối thẳng vào giao diện bệnh viện.

### Tầng 3 — Nhiều authority và thu hồi

Chọn scheme thực sự hỗ trợ nhiều authority. Ví dụ HR xác nhận thuộc tổ chức; chuyên môn xác nhận vai trò. Hai tài khoản admin dùng chung một master key chưa phải multi-authority. Phải mô tả liên kết khóa với danh tính người dùng và thử ghép thuộc tính của hai người khác nhau.

Thu hồi gồm hai việc: chặn request mới và xử lý khóa/ciphertext cũ. Logout không tự thu hồi khóa ABE. Đổi lớp bọc nhưng giữ DEK không chặn người đã biết DEK. Không có cơ chế thu hồi nào khiến người dùng quên plaintext đã lưu.

**Mốc nghiệm thu:** sai thuộc tính không giải mã; ciphertext sửa bị chặn; người bị thu hồi bị chặn yêu cầu mới; đo thời gian cập nhật khóa. Kết quả phụ thuộc scheme, vị trí giải mã và giả định tin cậy, phải ghi rõ trong báo cáo.

<!-- page -->

## 15. Bước 10: dữ liệu y tế, FHIR và ESP32 CSI

### FHIR là gì trong dự án này?

FHIR là chuẩn mô tả và trao đổi thông tin y tế theo các resource như Patient hoặc Observation; không phải tên một DBMS. Có thể lưu biểu diễn JSON trong database, nhưng một JSON tự đặt tên Patient chưa đủ chứng minh tuân thủ FHIR. Chọn phiên bản và profile, rồi validate dữ liệu. [HL7 FHIR Overview](https://hl7.org/fhir/overview.html)

Bước học đầu tiên: một bệnh nhân giả, một kết quả quan sát giả, một tệp giả. Lưu metadata và liên kết; chưa cần nhập hàng triệu hồ sơ hoặc triển khai tất cả loại tài nguyên.

### CSI và luồng dữ liệu

Trong ý tưởng nhóm, ESP32 gửi dữ liệu kênh Wi-Fi; phần phân tích cố gắng suy ra một hiện tượng đã định nghĩa. CSI thô không tự biến thành chẩn đoán. Để tuyên bố nhận biết một sự kiện, cần dữ liệu có nhãn, cách đánh giá và phép đo sai số riêng.

```text
Simulator / ESP32
    -> ingestion: xac thuc thiet bi + kiem tra du lieu
    -> luu mau / ket qua da xu ly
    -> kiem quyen nguoi nhan
    -> event toi client
    -> dashboard
```

### Làm simulator trước để học mạng

**Schema đề xuất:** `nodeId`, `sequence`, `timestampUtc`, `source`, `value`, `unit`. Giá trị phải có định nghĩa; `source=simulator` giúp không nhầm với đo thực. Server kiểm tra thiết bị có quyền gửi vào node đó, kích thước hợp lệ và sequence trùng.

1. Simulator gửi đều dữ liệu tổng hợp có sequence tăng.
2. Server lưu hoặc phát cho hai client được phép nhận.
3. Cho một client đọc chậm: hàng đợi phải có giới hạn và chính sách quá tải.
4. Ngắt rồi nối lại: định nghĩa mất mẫu, phát lại hay chỉ xem thời gian thực.
5. Khi đường dữ liệu ổn định mới thay simulator bằng ESP32 và đánh giá cảm biến.

**Đạt khi:** đo số mẫu gửi/nhận/mất, độ trễ và bộ nhớ khi client chậm. Không tự động truyền dữ liệu bệnh nhân cho mọi client chỉ vì đã đăng nhập. Bài mạng và bài phân tích CSI là hai phần cần bằng chứng riêng.

<!-- page -->

## 16. Chia việc cho bốn người theo đầu ra

Đây là phương án để nhóm tự phân công, không suy đoán năng lực từng người từ tên. Mỗi vai trò có một người làm chính và một người đọc lại code; cả bốn đều phải chạy được hệ thống.

| Vai trò | Làm chính | Người phối hợp | Sản phẩm phải demo |
| --- | --- | --- | --- |
| A: Client/UI | Forms, API/socket client, trạng thái chờ/lỗi | B | Hai client thao tác được, không khóa UI |
| B: Server/DB | Endpoint, service, repository, transaction, migration | C | Server kiểm quyền, truy vấn đúng, lỗi an toàn |
| C: Mật mã/quyền | Threat model, policy, AEAD, ABE, revocation | D | Test đúng/sai khóa, sai quyền, thu hồi |
| D: Mạng/kiểm thử/vận hành | FrameCodec, simulator, test tích hợp, triển khai | A + B | Nhiều kết nối, ngắt mạng, log/biểu đồ đo |

D không phải “người chỉ viết báo cáo”. D có phần code mạng và test của mình. C cũng không đợi đến cuối mới thêm bảo mật; cùng B chốt quyền ngay khi thiết kế use case.

### Các mốc thay vì một lịch quá tham vọng

| Mốc | Cả nhóm phải chứng minh được | Điều kiện sang mốc sau |
| --- | --- | --- |
| M0: hiểu nền | Giải thích login và chạy bộ test | Mỗi người tự trình bày đường đi request |
| M1: lát cắt đầu | Một chức năng mới qua UI–server–DB | Có cả ca thành công và bị từ chối |
| M2: mạng | Hai client, framing, TLS, disconnect | Có log fragment/coalesce và client chậm |
| M3: quyền | Danh tính đáng tin, quyền theo tài nguyên | Sai patient/role bị chặn tại server |
| M4: mật mã | AES-GCM rồi ABE theo phạm vi đã chốt | Có negative test và mô hình tin cậy |
| M5: tích hợp | Simulator, demo, tài liệu, triển khai | Bạn khác clone và chạy lại được |

Mỗi buổi kết thúc bằng demo 5–10 phút, không chỉ nói “đã code xong”. Mỗi tuần đổi người trình bày luồng của bạn khác. Chốt DTO/giao thức trước khi A và B viết riêng để tránh ghép code không tương thích.

**Nguyên tắc giảm tải:** giữ một DBMS, một use case hoàn chỉnh và dữ liệu nhỏ trước. Chỉ mở rộng patient booking, nhiều kho và các track mật mã nâng cao khi mốc nền đã ổn định và đúng yêu cầu giảng viên.

<!-- page -->

## 17. Test như thế nào để biết mình làm đúng?

**Unit test:** kiểm một quy tắc nhỏ bằng dữ liệu giả. **Integration test:** kiểm các phần kết nối thật như service + SQL. **UI test:** kiểm hành vi form và điều hướng. **End-to-end:** kiểm cả hành trình qua các thành phần triển khai thật.

| Phần mới | Ca thành công | Ca thất bại cần có |
| --- | --- | --- |
| Kích hoạt nhân viên | Lời mời đúng, dùng một lần | Mã không có; lời mời hết hạn/đã dùng |
| Hồ sơ bệnh nhân | A đọc A | A đọc B; account chưa liên kết |
| Socket | Hai client gửi nhiều frame | Header/body bị chia; frame quá lớn; ngắt giữa frame |
| Quyền | Role + quan hệ chăm sóc hợp lệ | Role giả từ client; quyền vừa bị thu hồi |
| Mã hóa | Khóa đúng đọc được | Sai khóa, ciphertext/tag sửa, sai associated data |
| OTP/reset | OTP đúng hoàn tất thao tác | Hết hạn, dùng lại, sai purpose, gửi quá nhanh |
| Vận hành | DB/API hoạt động | Dừng DB thử; API restart; mạng rớt |

### Mẫu một ca kiểm thử

```text
ID: AUTHZ-02
Chuan bi: user A lien ket Patient A; Record B thuoc Patient B.
Thao tac: A gui yeu cau doc Record B bang token hop le.
Mong doi: bi tu choi; response khong chua noi dung B.
Bang chung: commit, thoi gian, ma HTTP/loi, audit da loc bi mat.
Don dep: xoa du lieu thu hoac reset fixture.
```

Không ghi “PASS” khi mới đọc code và nghĩ rằng đúng. Phải ghi thao tác đã chạy, môi trường, kết quả và giới hạn. Test trong bộ nhớ không thay bằng chứng SQL; hộp thư giả không thay bằng chứng SMTP thật.

### Trước khi ghép một thay đổi

Người viết build và chạy test liên quan; người review thử một tình huống xấu; nhóm giữ log đã lọc bí mật. Nếu test cũ thất bại thì sửa hoặc giải thích thay đổi yêu cầu, không chỉ xóa test để mọi thứ xanh.

Chạy ca dừng DB trên fixture riêng như bộ test đã có. Không dừng dịch vụ dùng chung để tạo screenshot. Với hệ thống mật mã, đo thêm thời gian mã hóa/giải mã, kích thước ciphertext và số thuộc tính; chưa chọn một kết quả đẹp rồi bỏ các trường hợp chậm.

<!-- page -->

## 18. Đưa lên Ubuntu và làm việc với Git

### Triển khai theo thứ tự dễ gỡ lỗi

1. Chạy và kiểm tra từng thành phần trên môi trường phát triển.
2. Chạy DB và API trên Ubuntu; dùng config riêng ngoài Git.
3. Thử từ laptop qua đường mạng riêng đã cấu hình của nhóm.
4. Sau khi kiểm auth/quyền/lỗi mới thử đường Internet phù hợp.
5. Cấu hình khởi động lại dịch vụ, log đã lọc và sao lưu; thử phục hồi bản sao.

`127.0.0.1` luôn chỉ chính máy đang chạy chương trình. Trên laptop, nó không tự chỉ tới Ubuntu. SSH tunnel tạo đường chuyển tiếp có chủ đích. Tailscale là đường mạng riêng giữa thiết bị được cho phép; địa chỉ đó không tương đương một website công khai.

HTTPS tunnel của API cũng không tự vận chuyển giao thức TCP tùy ý của đồ án. Khi thử socket, chọn đường kết nối hỗ trợ nó và thiết lập TLS/xác minh chứng thư. Chỉ mở dịch vụ cần dùng; không mở DB ra Internet để client truy vấn trực tiếp.

### Một nhánh cho một thay đổi dễ review

Ví dụ từ repository sạch, sau khi cập nhật nhánh nền đã thống nhất:

```powershell
git switch feature/hospital-internet-api
git pull --ff-only
git switch -c feature/patient-record-list
# sua code, build, chay test, kiem tra diff
git status
git diff
git add <cac-file-da-kiem-tra>
git commit -m "Add own-patient record listing"
git push -u origin feature/patient-record-list
```

`<cac-file-da-kiem-tra>` là chỗ điền tên file, không phải lệnh copy nguyên văn. Mở pull request vào nhánh tích hợp nhóm đã thống nhất; một bạn khác review. Nhánh nộp bài hiện được nhóm chọn là `feature/hospital-internet-api`; không tự đổi sang main.

Một PR nên nói: vấn đề gì, hành vi mới, test nào đã chạy, migration/config nào cần. Không commit password, token, SMTP app password, file env hoặc dữ liệu bệnh nhân thật. EXE không thay mã nguồn; bản phát hành nên ghi commit để biết đang chạy phiên bản nào.

**Đạt khi:** một bạn khác clone, làm theo hướng dẫn và chạy được bằng cấu hình riêng, không phải xin copy cả thư mục máy của người viết.

<!-- page -->

## 19. Buổi thực hành đầu và câu hỏi tự kiểm tra

### Một buổi 90 phút đề xuất

**0–15 phút:** mỗi người build cùng commit, xác định đang chạy API hay SQL trực tiếp. **15–35 phút:** cùng lần theo LoginForm → service → server → repository. **35–55 phút:** mỗi người vẽ lại luồng và giải thích một file. **55–75 phút:** viết hợp đồng cho chức năng hồ sơ cá nhân ở mục 10. **75–90 phút:** chia issue nhỏ và chọn người review.

Đầu buổi không cần code CP-ABE. Cuối buổi phải có một sơ đồ thống nhất, một hợp đồng request/response, năm ca test và bốn việc nhỏ có người phụ trách.

### Câu hỏi và đáp án ngắn

| Câu hỏi | Đáp án cần hiểu |
| --- | --- |
| Vì sao validation cả client và server? | Client giúp nhập liệu; server không được tin client luôn dùng form gốc |
| Biết mã nhân viên có đủ kích hoạt account? | Không; cần chứng minh quyền sở hữu danh tính qua quy trình đáng tin |
| OTP đúng có cấp quyền Doctor? | Không; OTP và quyền nghề nghiệp là hai việc khác nhau |
| Ẩn nút Admin có chặn gọi API admin? | Không; server phải từ chối user thường |
| Hai lệnh Write có tạo hai lần Read? | Không; phải dùng framing |
| Base64 có bảo mật password? | Không; nó chỉ biểu diễn dữ liệu |
| Đã có TLS thì cần mã hóa hồ sơ không? | TLS bảo vệ khi truyền; yêu cầu bảo vệ khi lưu là vấn đề riêng |
| Logout có thu hồi file đã tải? | Không; không thể làm người dùng quên plaintext đã giữ |
| FHIR có thay SQL Server? | Không; chuẩn dữ liệu và DBMS có vai trò khác nhau |
| API trả /health OK nghĩa DB hoạt động? | Không trong code hiện tại; endpoint đó chỉ trả trạng thái API |

### Tự đánh giá bằng một thay đổi nhỏ

Mỗi người thêm một test có ý nghĩa hoặc một phần của chức năng hồ sơ: DTO, truy vấn, service, UI. Khi review phải trả lời: dữ liệu đầu vào đến từ đâu, ai được phép gọi, lỗi nào có thể xảy ra và cách biết kết quả đúng.

Nếu chưa giải thích được một đoạn code được công cụ sinh ra, hãy thu nhỏ bài toán, chạy với dữ liệu giả, quan sát bằng debugger và tự viết lại một phiên bản tối thiểu. Đồ án đạt mục tiêu học khi cả nhóm có thể giải thích và sửa code, không chỉ chạy một bản demo.

<!-- page -->

## 20. Nguồn tham khảo và phạm vi tài liệu

### Nguồn trong dự án

- [Mã nguồn nền đã kiểm thử c99f2b5](https://github.com/25520840-code/Networking-Lab/commit/c99f2b51434db26f1a47fc616720731ae2daf6a6): Forms, Services, Data, PasswordHasher, HospitalApi và các bộ test.
- [Báo cáo và bằng chứng d65428b](https://github.com/25520840-code/Networking-Lab/commit/d65428bb3e5dd1f37a3c8e2c2e1b282cd217adf6): kết quả kiểm thử ngày 13/10/2026.
- `reports/Combined-Course-Requirements.md`: đối chiếu hai môn. Một số trạng thái kiểm thử trong bản đối chiếu được viết trước lượt test cuối; dùng evidence ngày 13/10 để xác định kết quả thực tế.
- `Đồ án môn học.md`, slide 2–3: GUI C#, tối thiểu hai client, DB, giao thức/đa kết nối do nhóm phát triển, Git và báo cáo.
- `BaiTap2.2_QuanLyNguoiDung.md`: phạm vi SQL Server và quản lý người dùng của bài tập.
- Đề xuất Topic 24 được phản ánh qua bản đối chiếu yêu cầu; không coi đó là xác nhận thang điểm cuối cùng của môn Mật mã học.

### Nguồn kỹ thuật chính thống đã đối chiếu

1. [Microsoft: TCP overview](https://learn.microsoft.com/en-us/dotnet/fundamentals/networking/sockets/tcp-classes) — lớp TCP/stream trong .NET, dùng ở mục 11.
2. [RFC 9293: TCP](https://www.rfc-editor.org/rfc/rfc9293.html) — bản chất dòng byte, dùng ở mục 11.
3. [OWASP: Authorization Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html) — nguyên tắc kiểm quyền, dùng ở mục 13.
4. [NIST SP 800-38D](https://csrc.nist.gov/pubs/sp/800/38/d/final) — GCM, dùng ở mục 14; đây không phải tuyên bố ứng dụng được chứng nhận NIST.
5. [Bethencourt, Sahai, Waters: CP-ABE](https://www.cs.utexas.edu/~bwaters/publications/papers/cp-abe.pdf) — khái niệm ciphertext-policy ABE. Bài này không được dùng để khẳng định đã chọn scheme multi-authority cho dự án.
6. [HL7: FHIR Overview](https://hl7.org/fhir/overview.html) — khái niệm FHIR, dùng ở mục 15; trang được đọc hiển thị FHIR v5.0.0, không có nghĩa dự án đã chọn phiên bản đó.

### Cách dùng tài liệu khi báo cáo với giảng viên

Trình bày phần “đã có” bằng code và log. Trình bày phần “đề xuất” bằng yêu cầu, thiết kế và tiêu chí kiểm thử. Chỉ đổi trạng thái thành hoàn thành sau khi nhóm triển khai và có bằng chứng. Không dùng ví dụ mã giả, sơ đồ mục tiêu hoặc đoạn C# học tập làm bằng chứng tính năng đã tồn tại.

Tài liệu được viết cho học tập với dữ liệu tổng hợp; không tự xác nhận tính phù hợp để vận hành bệnh viện thật. Bản Markdown đi kèm là bản nhóm có thể sửa và ghi chú trong quá trình học.
