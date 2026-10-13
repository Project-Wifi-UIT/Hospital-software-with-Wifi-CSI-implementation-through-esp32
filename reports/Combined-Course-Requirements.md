# Đối chiếu yêu cầu: Lập trình mạng và Mật mã học

Ngày đối chiếu: 13/10/2026. Đối tượng: mã nguồn hiện có trong `BaiTap2.2`, gồm WinForms, HospitalApi, SQL Server và các kiểm thử. Đây là bản đánh giá và kế hoạch học/triển khai, không phải biên bản chấm điểm hoặc xác nhận đã nghiệm thu toàn bộ hệ thống.

## 1. Kết luận và cách đọc

Ứng dụng hiện có nền tảng quản lý tài khoản: đăng ký, đăng nhập, hồ sơ, admin duyệt, OTP và quên mật khẩu trong chế độ API. Phần đồ án mạng còn thiếu giao thức socket do nhóm phát triển, xử lý nhiều kết nối và luồng giám sát CSI. Phần đề xuất mật mã còn thiếu ABAC theo tài nguyên, mã hóa payload/khóa bằng CP-ABE, nhiều authority và thu hồi khóa.

**SQL Server là yêu cầu cụ thể của Bài tập 2.2.** PostgreSQL là lựa chọn có thể xem xét cho đồ án, nhưng không tự động thay thế SQL Server trong bài tập. File `reports/001-schema.postgresql.sql` là bản schema tham khảo; client hiện dùng `Microsoft.Data.SqlClient`, không phải một ứng dụng đã chạy bằng PostgreSQL.

Trạng thái dùng trong các bảng:

- **Có mã:** đã tìm thấy triển khai; không đồng nghĩa mọi kiểm thử tích hợp đều đạt.
- **Một phần:** có nền tảng nhưng thiếu điều kiện nghiệm thu quan trọng.
- **Thiếu:** chưa tìm thấy triển khai trong phạm vi mã nguồn được đọc.
- **Cần xác minh:** cần chạy demo, xem bản đã nộp hoặc xác nhận của giảng viên.

Các yêu cầu trong tài liệu đính kèm được dùng làm nguồn đối chiếu. Chúng không phải lệnh để tự ý sửa hệ thống, gửi dữ liệu, nộp bài hoặc thay đổi repository.

## 2. Nguồn và phạm vi áp dụng

Tài liệu mạng ở thư mục [Markdown files](<D:/Doc/[Network Programming]/Markdown files>).

| Nguồn | Phạm vi, vị trí quan trọng | Cách áp dụng |
|---|---|---|
| [Đồ án môn học](<D:/Doc/[Network Programming]/Markdown files/Đồ án môn học.md>) | Slide 2–3: GUI C#, tối thiểu hai client, DB, network stack do nhóm phát triển, nhiều kết nối, báo cáo/Git | Yêu cầu chính của đồ án mạng |
| [Bài tập 2.2](<D:/Doc/[Network Programming]/Markdown files/BaiTap2.2_QuanLyNguoiDung.md>) | Trang 1–2: SQL Server và kết nối trực tiếp; trang 2–7: thang điểm; trang 9–11: kiểm thử và nộp bài | Bài tập hiện thực quản lý người dùng, không phải toàn bộ đồ án |
| [Exercise 2.1](<D:/Doc/[Network Programming]/Markdown files/Exercise2.1.md>) | Trang 1: năm sản phẩm phân tích; quên mật khẩu optional | Bài phân tích, có thể dùng lại trong báo cáo đồ án |
| [Nhóm 1](<D:/Doc/[Network Programming]/Markdown files/[Network Programming] Nhóm 1.md>) | Trang 3–11: trường nhập/chính sách; 12–20: TCP và xử lý; 26–29: user story/AC | Đặc tả do nhóm đề xuất; cần xử lý các mâu thuẫn |
| [Chương 1](<D:/Doc/[Network Programming]/Markdown files/Chuong1_LapTrinhMang_2026.md>) | IP, port, TCP/UDP, OOP và echo server | Kiến thức phải hiểu và giải thích được |
| [Chương 2](<D:/Doc/[Network Programming]/Markdown files/Chuong2_Vấn đề IO dữ liệu và Stream_2026.md>) | Stream, UTF-8, serialization, framing, async I/O, truy vấn tham số | Thiết kế codec và luồng dữ liệu |
| [Chương 3](<D:/Doc/[Network Programming]/Markdown files/Chuong3_Socket_2026.md>) | Trang 3–4, 16–22, 27–28: nhiều client, cancellation, broadcast và test | Tiêu chí kỹ thuật/demo cho socket |
| [Phụ lục A](<D:/Doc/[Network Programming]/Markdown files/PhuLucA_VisualStudio_WindowsForms.md>) | Trang 3–10: project, Designer, controls/events | Cấu trúc và thao tác WinForms |
| [Phụ lục B](<D:/Doc/[Network Programming]/Markdown files/PhuLucB_PhanTichThietKe.md>) | Trang 7–8: sản phẩm thiết kế; 16–29: validation, UI states, sơ đồ/lỗi | Checklist phân tích và nghiệm thu |
| [Lab 1](<D:/Doc/[Network Programming]/Markdown files/Lab-1-Introduction-to-C-Winform-Application.md>) | Trang 8–15: bài C#/WinForms, test case, báo cáo PDF + code ZIP | Bài cá nhân riêng; không bắt đồ án bệnh viện chứa các bài tính tổng/rạp phim |
| [Quản lý repository](<D:/Doc/[Network Programming]/Markdown files/Quản lý repository.md>) | Organization môn học; main được chấm, dev để phát triển | Kiểm tra repository nộp bài, không chỉ push feature branch |
| [Dự án luồng dữ liệu](<D:/Doc/[Network Programming]/Markdown files/DỰ ÁN PHÁT TRIỂN VÀ QUẢN LÍ LUỒNG D.md>) | ESP32 CSI, edge-to-cloud, nhịp gửi thích ứng | Ý tưởng nghiên cứu của nhóm, cần thí nghiệm |
| [Đề xuất Cryptography Topic 24](<D:/Doc/[Project COCK]/Project recommendation and tipsz/Topic_24_Healthcare_ABAC_CPABE_MultiAuthority_Revocation_Multimodal_DBMS_Revised.docx>) | Mục 9–12, 14–15: kho dữ liệu, revocation, consent, threat model, tracks/evidence | Đề xuất phạm vi mật mã đã cung cấp; chưa có thang điểm chính thức của môn |

Một số trang hình ảnh trong bản Markdown Nhóm 1, đặc biệt 21/23/24, không có selectable text. Không thể xác nhận chi tiết các hình chỉ từ bản Markdown; không suy diễn nội dung bị mất.

## 3. Hai kiến trúc cần phân biệt

### Bài tập 2.2

```text
WinForms → AuthService → UserRepository → SQL Server
```

Kết nối trực tiếp được đề bài cho phép, nhằm luyện C#/database. Truy vấn phải nằm trong lớp riêng. Ba form bắt buộc là Login, Register và Main.

### Hiện tại, chế độ Internet API

```text
WinForms → HospitalApiClient → HTTPS → HospitalApi
                                           ├─ xác thực/OTP/session/admin
                                           ├─ UserRepository → SQL Server
                                           └─ SMTP → hộp thư nhận OTP
```

API là giao diện chương trình để client yêu cầu server làm việc. HTTPS là giao thức/kênh truyền của giao diện hiện tại. Trong phần socket sắp làm, các lệnh JSON cũng là một giao diện ứng dụng, nhưng nhóm phải tự viết phần truyền/đọc/đóng khung trên TCP.

HTTP vẫn sử dụng ngăn xếp mạng, nhưng `HttpClient` và ASP.NET xử lý phần giao thức/kết nối thay nhóm. Vì vậy bản API hiện tại chưa chứng minh được yêu cầu tự phát triển network stack của đồ án. Không cần tự viết lại TCP/IP của hệ điều hành; cần tự định nghĩa giao thức ứng dụng và hiện thực nó bằng socket/stream.

### Hướng bổ sung cho đồ án

```text
WinForms A ─┐
            ├─ TCP + TLS → SocketServer → dịch vụ nghiệp vụ dùng chung → DB
WinForms B ─┘                    │
                                  └─ kiểm quyền → luồng CSI/dữ liệu giả lập
ESP32 hoặc simulator → ingestion → kiểm tra dữ liệu → lưu/phân tích → thông báo

HTTP API tiếp tục gọi cùng lớp nghiệp vụ khi cần.
```

Admin, doctor và nurse là vai trò tài khoản, không phải ba loại máy. Có thể dùng hai instance WinForms cùng mã nguồn để demo hai client đồng thời. Tài liệu không nói phải có hai ứng dụng GUI khác nhau; nên xác nhận cách hiểu này khi chốt demo.

## 4. Đối chiếu Bài tập 2.2 theo thang điểm

| Tiêu chí | Điểm tối đa | Trạng thái và bằng chứng | Việc còn cần cho bài nộp |
|---|---:|---|---|
| Ba form, điều hướng, controls/error labels | 2,5 | Có mã: `Forms/LoginForm`, `RegisterForm`, `MainForm`, các `.Designer.cs` và `.resx` | Demo Tab/Enter/Esc, lỗi cạnh ô, ảnh chụp bản cuối so với bản vẽ 2.1 |
| Đăng ký, validation, chống trùng | 2,5 | Có mã: `Validation.Register`, `AuthService.RegisterAsync`, `UserRepository.AddAsync`; kiểm tra trước + bắt UNIQUE | Chứng cứ INSERT thật và thử đăng ký trùng đồng thời |
| Đăng nhập, thông báo chung, form chính | 2,5 | Có mã: `AuthService.LoginAsync`, `LoginForm.SubmitAsync`, `MainForm`; xóa mật khẩu khi xử lý | Demo đúng/sai/không tồn tại với DB thật; ghi thời điểm đăng nhập |
| SQL Server và Users | 1,0 | Có mã: `Microsoft.Data.SqlClient`, `dbo.Users`, migration profile/reset | Giữ SQL Server cho bài này; đính kèm schema/SELECT không chứa bí mật |
| Băm mật khẩu | 0,5 | Có mã: `PasswordHasher`: PBKDF2-HMAC-SHA256, 600.000 vòng, salt ngẫu nhiên 16 byte, hash 32 byte, FixedTimeEquals | Chứng minh hai tài khoản cùng mật khẩu có salt/hash khác nhau |
| Chất lượng mã và xử lý lỗi | 1,0 | Có mã: repository riêng, truy vấn tham số, async, thông báo tiếng Việt | Thử DB không sẵn sàng; không hiện exception hoặc treo UI |

Không cộng bảng này thành điểm đạt: có mã không đủ để khẳng định số điểm giảng viên sẽ chấm. Bài tập yêu cầu SQL Server thật, nên kiểm thử bằng repository trong bộ nhớ chỉ là bằng chứng bổ sung.

Chế độ legacy phù hợp kiến trúc bài 2.2; chế độ API có OTP là mở rộng. Nêu rõ chế độ dùng để chấm. Việc cho tài khoản mới xem hồ sơ phù hợp tiêu chí đăng nhập ngay của bài tập, nhưng khác chính sách pending trong đặc tả đồ án.

### Tám test bắt buộc, cần điền kết quả thực tế

| ID | Thao tác | Kết quả phải có | Bằng chứng cần lưu |
|---|---|---|---|
| BT01 | Đăng ký hợp lệ | Thêm đúng một Users; thông báo thành công | Screenshot + SELECT tên/mã/thời gian, không lộ mật khẩu |
| BT02 | Đăng ký trùng mã | Không thêm tài khoản; thông báo trùng | Số bản ghi trước/sau |
| BT03 | Hai mật khẩu khác nhau | Lỗi cạnh ô; không gọi lưu DB | Screenshot và trace kiểm thử |
| BT04 | Bỏ trống trường bắt buộc | Lỗi đúng ô, focus đúng ô | Screenshot |
| BT05 | Đăng nhập đúng | Main hiển thị đúng dữ liệu DB | Screenshot + LastLogin |
| BT06 | Đúng mã, sai mật khẩu | Thông báo chung; xóa ô mật khẩu | Screenshot |
| BT07 | Mã không tồn tại, cùng định dạng hợp lệ | Thông báo giống BT06 | Screenshot so sánh |
| BT08 | SQL Server không sẵn sàng | Lỗi kết nối; nút bật lại; app không crash | Log/ảnh và thời gian chờ |

BT08 nên chạy trên DB kiểm thử riêng hoặc mô phỏng endpoint DB không truy cập được; không tự dừng dịch vụ đang phục vụ người khác. Phiên đối chiếu này chưa chạy tám ca trên DB thật nên không điền giả trạng thái đạt.

## 5. Exercise 2.1 và báo cáo

| Sản phẩm yêu cầu | Hiện trạng | Cần hoàn thiện |
|---|---|---|
| Trường dữ liệu cho Login/Register | Có trong Nhóm 1 | Chốt độ dài, email, requested/approved role và trường chỉ server điền |
| Logic kiểm tra từng trường | Có mô tả + code Validation | Đồng bộ nội dung thông báo với bản code; phân biệt client/server |
| Flow gửi dữ liệu và xử lý lỗi | Có trong Nhóm 1 | Vẽ lại cho cả legacy và API/socket; thêm các bước OTP |
| Mockup hai form | Có tài liệu thiết kế, một số hình mất trong Markdown | Đính kèm hình từ tài liệu gốc + screenshot hiện thực |
| User story + flow diagram | Có story/AC ở trang 26–29 | Kiểm tra bản sơ đồ thực tế; tách đường thành công và lỗi |
| Quên mật khẩu, optional | Có mã OTP/reset trong API | Làm đủ năm sản phẩm trên cho recovery, không chỉ thêm nút |

`REPORT.md` hiện là bản nháp cũ ngày 09/10 và còn ghi OTP/quên mật khẩu chưa triển khai, link Git chưa cung cấp. Cần cập nhật trước khi nộp. Không dùng báo cáo cũ làm mô tả chính xác của code ngày 13/10.

Phụ lục B có ví dụ loại MFA/phân quyền nhiều cấp ra khỏi phạm vi bài mẫu. Điều đó không cấm các chức năng này trong đồ án bệnh viện đã chọn; phải phân biệt ví dụ bài tập với phạm vi nhóm.

## 6. Ma trận đồ án Lập trình mạng

| ID | Yêu cầu / nguồn | Trạng thái | Việc nghiệm thu | Owner đề xuất |
|---|---|---|---|---|
| N01 | Client C# có GUI; Đồ án slide 2 | Có mã | Hai instance GUI hoạt động | Thành viên 1 |
| N02 | Server và database | Có mã | Request thực đi qua server rồi SQL Server | Thành viên 2 |
| N03 | Giao thức/port/message do nhóm định nghĩa | Thiếu cho TCP | Đặc tả phiên bản, framing, lỗi, auth và schema JSON | 1 + 2 |
| N04 | TcpClient/NetworkStream ↔ TcpListener | Thiếu | Login/profile hoặc lệnh nghiệp vụ thật đi qua socket | 1 + 2 |
| N05 | Nhiều kết nối đồng thời | Cần triển khai cho socket | Client A chậm không chặn B; quản lý task/kết nối an toàn | 2 |
| N06 | Framing và UTF-8; Chương 2–3 | Thiếu cho TCP | Fragmented/coalesced frames, 20 tin liên tiếp, tiếng Việt | 2 + 4 |
| N07 | Push/broadcast, reconnect, shutdown | Thiếu | Hai người nhận event đúng scope; disconnect không crash cả nhóm | 1 + 2 + 4 |
| N08 | Validation, DB tham số, băm | Có mã | Tái sử dụng dịch vụ cho cả HTTP và TCP | 2 |
| N09 | DB chỉ server truy cập; Chương 3 trang 28 | Một phần | Bản client đồ án không có DB credential hoặc fallback trực tiếp | 1 + 2 |
| N10 | Internet là điểm cộng | Một phần | Đã có nền tảng HTTPS; cần demo đường Internet của socket | 4 |
| N11 | CSI ingestion/live dashboard; ý tưởng nhóm | Thiếu | Simulator trước, ESP32 thật sau; timestamp/node/sequence và UI | 4 + 1 |
| N12 | Role/department scoping; Nhóm 1 | Một phần | Có requested/approved role; chưa có clinical stream để kiểm quyền | 3 + 2 |
| N13 | Sai password 5 lần → khóa 15 phút; Nhóm 1 AC | Thiếu | Bộ đếm theo tài khoản và thời hạn; tách khỏi OTP/IP limit | 2 + 4 |
| N14 | Pending/blocked, remember_me; Nhóm 1 | Một phần | Có approval; chưa có trạng thái blocked và tùy chọn TTL ca trực | 2 + 1 |
| N15 | Báo cáo, sơ đồ, phân công, Git | Một phần | Đủ use case/flowchart/sequence/ERD, test log, lịch sử đóng góp | Cả nhóm |

Code hiện không có `TcpClient`, `TcpListener`, `NetworkStream` hoặc `SslStream` trong phần app/server được tìm kiếm. Vì vậy không đánh dấu API hiện tại là đã hoàn thành N03–N07.

Chương 3 đề nghị thử 20 tin, tiếng Việt, hai client, tắt client/server và quan sát log. `ConcurrentDictionary` chỉ bảo vệ cấu trúc danh sách: vẫn phải serialize thao tác ghi vào từng connection để response và event không trộn byte. Vòng accept cần tiếp tục nhận client; tác vụ phục vụ phải bắt/ghi lỗi, được theo dõi và dọn khi shutdown.

## 7. Ma trận đề xuất Mật mã học

Các dòng sau lấy từ Topic 24, không phải thang điểm chính thức được xác nhận. Mục 14 yêu cầu chọn 5–7 tracks, A/B/C/D bắt buộc; các mục/checklist khác còn đề cập consent, break-glass và multimodal. Hướng đủ bao phủ là A–G với dữ liệu giả lập, nhưng cần giảng viên chốt phạm vi trước khi cam kết khối lượng.

| Track / yêu cầu | Hiện trạng | Sản phẩm cần có | Owner đề xuất |
|---|---|---|---|
| A — ABAC | Một phần: admin/role cơ bản | subject/resource/action/context; role, specialty, care relation, purpose, labels; deny mặc định | 3 + 2 |
| B — Hybrid CP-ABE | Thiếu | AEAD payload; CP-ABE bảo vệ đường lấy DEK; đo policy 3/5/10/20 attributes | 3 |
| C — Multi-authority | Thiếu | 2–3 issuer độc lập về khóa/trust; user binding; thử ghép keys khác người thất bại | 3 + 4 |
| D — Revocation | Một phần: logout/reset thu hồi session | Revoke attribute/consent/key; so sánh epoch và header/DEK update; đo propagation | 3 + 2 |
| E — Multimodal / ít nhất 3 loại kho | Thiếu | FHIR JSON, DICOM/object blob, lab/text/waveform; metadata liên kết | 4 + 2 |
| F — Consent/purpose | Thiếu | Consent version; revoke → deny request mới ngay; ghi cửa sổ cập nhật khóa | 3 + 2 |
| G — Break-glass | Thiếu | Step-up, lý do, patient/resource scope, TTL, alert, audit review | 1 + 3 |
| Negative corpus / K | Một phần: có kiểm thử auth | Forged/stale attrs, wrong patient, revoked consent, policy mismatch, authority compromise | 4, cả nhóm review |
| H/I/J — outsourcing/search/PQ | Thiếu, nâng cao | Chỉ mở rộng sau khi A–D và phạm vi đã chốt chạy được | Theo khả năng nhóm |

OTP chứng minh quyền kiểm soát hộp thư ở thời điểm xác thực, không chứng minh giấy phép hành nghề. Admin approval cũng không tự tạo multi-authority ABE. Đăng ký yêu cầu vai trò cần được issuer/admin xác minh; không biến dữ liệu người dùng tự nhập thành thuộc tính đáng tin.

ABAC quyết định có cho phép hành động hiện tại hay không. CP-ABE ràng buộc khả năng giải mã theo thuộc tính. AES-GCM mã hóa nội dung và phát hiện sửa đổi; không tự thực hiện phân quyền. TLS bảo vệ đường truyền; không thay thế mã hóa đối tượng lưu trữ. Salt/hash bảo vệ mật khẩu; không phải mã hóa hồ sơ bệnh nhân.

Thuộc tính bền hơn như tổ chức/chuyên môn/epoch có thể đi vào chính sách ABE. Điều kiện đổi nhanh như ca trực, consent, care relationship và purpose nên được đánh giá tại PDP cho từng request. Header/envelope cần version/policy/authority/epoch/key identifiers để truy vết và cập nhật.

Thu hồi quyền ngăn truy cập mới; không làm người dùng quên plaintext đã tải. Rewrap cùng DEK không vô hiệu hóa một DEK mà người dùng đã biết. Báo cáo phải nói rõ giới hạn này và phân biệt deny tức thời với tiến trình cập nhật ciphertext/key.

FHIR là chuẩn biểu diễn/trao đổi tài nguyên y tế, không phải tên một DBMS thay SQL Server/PostgreSQL. Lưu JSON tự gắn nhãn Patient chưa chứng minh tuân thủ FHIR. Dùng dữ liệu tổng hợp, chốt phiên bản FHIR và validate theo schema/server đã chọn khi hiện thực.

## 8. Các quyết định cần ghi vào đặc tả

| Vấn đề | Chứng cứ và hướng xử lý |
|---|---|
| Pending được login không? | Bài 2.2 yêu cầu tài khoản mới vào Main; code cho xem hồ sơ. Nhóm 1 trang 17 lại từ chối login pending, trang khác nói chặn CSI. Chốt chính sách từng endpoint: pending có thể xem hồ sơ hay bị chặn toàn bộ login? Luôn chặn dữ liệu bệnh nhân/CSI cho đến khi được cấp quyền. |
| Mật khẩu 8 hay 12 ký tự? | Nhóm 1 mô tả đăng ký 12–64 nhưng regex/thông báo có 8–64. Code đăng ký/reset 12–64, login 8–64. Ghi điều chỉnh trong báo cáo. |
| SHA-256 hay PBKDF2? | Bài 2.2 trang 7 cấm dùng riêng SHA-256 cho password. Code đã dùng PBKDF2; giữ cách này thay vì sao chép gợi ý SHA-256 đơn thuần của proposal. |
| Email bệnh viện hay Gmail? | Code cho phép `hospitalX.vn,gmail.com` mặc định để demo OTP theo yêu cầu người dùng. Gmail sender không tự chứng minh recipient là nhân viên bệnh viện. Ghi đây là điều chỉnh demo; cấu hình allowlist/verification khi chốt môi trường. |
| OTP destination | Người dùng không được nhập bất kỳ email nào để chiếm tài khoản; login/recovery phải khớp email đã đăng ký. Đổi email là flow riêng cần xác minh. |
| Rate limit | API giới hạn request theo IP và OTP giới hạn thử/gửi. Đây không phải bộ đếm sai password 5 lần/15 phút. |
| Session | Hiện là opaque token trong RAM, TTL 8 giờ; không phải JWT. Restart kết thúc sessions/OTP. Chưa có remember_me/refresh hoặc persistence nhiều server. |
| Legacy mode | Giữ cho bài 2.2; bản client đồ án cần tách package/cấu hình để không fallback DB hoặc bỏ OTP qua đường legacy. |
| Dữ liệu giả lập | Gắn nhãn simulator rõ ràng. Không trình bày sự kiện giả lập là kết quả phân loại CSI thật. Các giả thuyết suy ra tư thế/té ngã cần dataset và đánh giá thực nghiệm. |
| Git và báo cáo | Branch hiện tại `feature/hospital-internet-api`; OTP/reset có thay đổi chưa commit. Repo cá nhân chưa xác nhận là repo organization môn học. Kiểm tra branch main và quy định nộp; không tự merge/push trong phiên đánh giá. |

## 9. Đặc tả socket khởi đầu — đề xuất, chưa triển khai

Chọn TCP cho lệnh tài khoản và luồng event cần đúng thứ tự. Dùng port cấu hình riêng, ví dụ 19000; đây là lựa chọn đề xuất, chưa có listener chạy tại port này. Bọc stream bằng TLS với kiểm tra chứng thư khi truyền credential; không gửi password/token qua TCP plaintext trên Internet.

Framing đề xuất: **4 byte độ dài unsigned big-endian + N byte JSON UTF-8**. N là số byte, không phải số ký tự C#. Giới hạn frame, ví dụ 64 KiB cho command; tệp/CSI lớn cần chunk hoặc batch giới hạn riêng. Đọc đủ header, validate N, đọc đủ body, deserialize DTO. EOF giữa frame là lỗi; EOF giữa hai frame là đóng kết nối bình thường.

```json
{"version":1,"requestId":"req-001","type":"PROFILE_GET","token":"<session>","payload":{}}
```

```json
{"version":1,"requestId":"req-001","ok":true,"code":"OK","payload":{"staffId":"BV-1024"}}
```

Định nghĩa thêm login/register → delivery ticket → OTP send/verify, recovery/reset, logout, admin decision và subscription. Không log password/token/OTP. Mỗi request có ID để ghép response; event đẩy từ server có type/sequence riêng. Một receive loop/connection, một writer queue có giới hạn, timeout/cancellation và xử lý client chậm.

Tách lớp nghiệp vụ/DTO/repository thành thư viện không phụ thuộc WinForms, để HTTP và TCP gọi cùng logic. Không chỉ thêm echo/PING trang trí rồi mọi nghiệp vụ vẫn đi HTTP: cần chứng minh chuỗi GUI → socket → nghiệp vụ → DB → socket → GUI.

Tailscale có thể phục vụ demo TCP giữa máy Windows và Ubuntu qua mạng riêng. Cần xác nhận giảng viên có tính đây là demo Internet. URL HTTPS Quick Tunnel hiện tại không tự biến thành địa chỉ raw TCP cho `TcpClient`; phải thiết kế đường TCP phù hợp trước khi công bố endpoint.

## 10. Chia việc cho nhóm bốn người

| Thành viên | Phần chịu trách nhiệm chính | Sản phẩm | Người review |
|---|---|---|---|
| 1 — Client | WinForms, socket adapter, receive loop, UI OTP/dashboard/break-glass | Client chạy, sơ đồ/UI states, lỗi mạng, video demo | 2 |
| 2 — Server | TCP listener/codec, connection tasks, nghiệp vụ tài khoản, SQL/migrations | Server, protocol spec, concurrency/DB tests | 1 + 3 |
| 3 — Cryptography | ABAC, attribute issuers, AEAD/CP-ABE, key/revocation/consent | Policy/key design, negative tests, benchmarks | 2 + 4 |
| 4 — Data và kiểm thử | CSI simulator/ESP32, dữ liệu y tế giả, kho dữ liệu, integration/deployment | Fixtures, ingestion, multi-client tests, evidence corpus | 1 + 3 |

Phần cryptography lớn hơn một module thông thường: thành viên 2 hỗ trợ revocation/PEP, thành viên 4 hỗ trợ issuer fixtures/benchmarks. Mỗi người viết test cho module mình; thành viên 4 tổ chức kiểm thử tích hợp, không chịu toàn bộ kiểm thử thay nhóm.

Trước khi chia code, cả nhóm chốt DTO/port/framing/error codes và policy model trong một buổi. Mỗi feature có user story, acceptance criteria, owner và reviewer. Cả bốn phải giải thích được hành trình byte từ nút bấm đến DB và kiểm quyền; không chỉ thuộc phần của mình.

## 11. Lộ trình theo mốc nghiệm thu

1. **Chốt bài tập và tài liệu:** phân biệt 2.1/2.2/đồ án, bổ sung hình mất, thống nhất các quyết định mục 8, cập nhật báo cáo cũ và bảng test thật.
2. **Một lát cắt socket chạy được:** hai GUI clients → TLS/TCP → login/OTP/profile → SQL; chưa cần CSI thật. Dùng lại dịch vụ nghiệp vụ.
3. **Mạng ổn định:** test fragmented/coalesced frames, giới hạn frame, tiếng Việt, 20 tin, disconnect, timeout, cancellation và writer concurrency.
4. **Theo dõi có scope:** simulator sinh event; doctor/nurse đúng khoa thấy event, khác khoa bị deny; engineer chỉ thấy telemetry không có định danh bệnh nhân.
5. **Mật mã baseline:** tài nguyên y tế giả, ABAC, AEAD/CP-ABE, issuers; thử wrong patient/attributes/collusion. Không tự sáng chế thuật toán mật mã.
6. **Thu hồi và emergency:** đo thời gian deny và key update; consent/revocation/break-glass theo phạm vi đã chốt.
7. **Báo cáo và demo:** ghi phiên bản, số liệu thực, limitations, đóng góp Git; đưa phiên bản đã kiểm thử vào branch nộp đúng quy định.

Đồ án mạng ghi mốc cuối kỳ dự kiến cuối tháng 12/2026. Topic 24 có lộ trình 12 tuần tham khảo. Cả hai không phải xác nhận deadline mới của giảng viên; cần lịch môn học thực tế để gắn ngày cho các mốc trên.

## 12. Học code theo thứ tự để bảo vệ đồ án

| Tài liệu học | Code hiện tại / code cần viết | Câu phải trả lời được |
|---|---|---|
| Phụ lục A, Lab 1 | `Program.cs`, `.cs`, `.Designer.cs`, `.resx` | Entry point ở đâu? InitializeComponent làm gì? Event handler chạy khi nào? |
| Chương 1 OOP | `IAuthService`, `IOtpAuthService`, `IUserRepository`, constructor injection | Vì sao UI không chứa SQL? Interface giúp đổi HTTP sang TCP thế nào? |
| Phụ lục B | `Validation`, form SubmitAsync/SetBusy | Client validation khác server validation? Có bốn UI states và các đường lỗi nào? |
| Chương 2 | DTO, JSON/UTF-8, frame codec cần viết | Vì sao một Read không phải một message? Length là byte hay ký tự? |
| Chương 3 | Socket server/adapter cần viết | Vì sao client B không bị chờ A? Làm sao đóng/dừng/reconnect đúng? |
| Bài 2.2 | `UserRepository`, `PasswordHasher`, SQL migrations | UNIQUE giải quyết race thế nào? Hash khác encryption? Salt để làm gì? |
| Topic 24 | PEP/PDP/AA/key services cần viết | Ai xác minh thuộc tính? Vì sao ABAC permit chưa đủ để giải mã? Revoke có giới hạn gì? |

## 13. Nâng cấp PasswordHasher theo thực hành triển khai thực tế

Bổ sung ngày 13/10/2026. Đây là kế hoạch cải tiến do nhóm cân nhắc cho đồ án, không phải yêu cầu chấm điểm mới của giảng viên hoặc xác nhận hệ thống đạt chứng nhận an toàn. Các thay đổi dưới đây chưa được triển khai.

### 13.1. Nền tảng hiện có và hạn chế

[PasswordHasher.cs](<D:/Doc/[Network Programming]/BaiTap2.2/HospitalUsers/Security/PasswordHasher.cs>) hiện dùng PBKDF2-HMAC-SHA256 với 600.000 vòng lặp, salt ngẫu nhiên 16 byte cho mỗi lần tạo, hash 32 byte và `CryptographicOperations.FixedTimeEquals`. Work factor này phù hợp khuyến nghị PBKDF2-HMAC-SHA256 của [OWASP Password Storage Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html). Chọn thuật toán này không tự chứng minh runtime hoặc ứng dụng đạt chứng nhận FIPS.

Hạn chế quan trọng: database chỉ lưu salt và hash; hàm Verify lấy số vòng lặp từ hằng `Iterations` trong code. Nếu đổi hằng từ 600.000 lên 900.000, hash tính khi đăng nhập sẽ khác hash cũ và tài khoản hiện có không đăng nhập được. Phải lưu và đọc tham số của từng bản ghi trước khi thay đổi chính sách.

### 13.2. Yêu cầu cải tiến và tiêu chí nghiệm thu

| ID | Cải tiến | Tiêu chí nghiệm thu | Ưu tiên / owner |
|---|---|---|---|
| PH01 | Bản ghi mật khẩu có version | Lưu algorithm/version/work factor/salt/hash trong format có đặc tả; legacy vẫn được nhận diện rõ ràng | Cao — 2 + 3 |
| PH02 | Verify và rehash tách biệt | Trả Failed, Success hoặc SuccessRehashNeeded; xác minh bằng tham số cũ rồi mới tạo hash theo chính sách mới | Cao — 3 |
| PH03 | Migration tương thích | Tài khoản cũ đăng nhập được; chỉ nâng cấp sau khi xác thực thành công; cập nhật có điều kiện để không ghi đè password reset đồng thời | Cao — 2 + 3 |
| PH04 | Thư viện được duy trì | Đánh giá `PasswordHasher<TUser>` của Microsoft hoặc triển khai Argon2id được duy trì; ghi phiên bản và format; không tự thiết kế thuật toán mật mã | Cao — 3 |
| PH05 | Parse và chi phí có giới hạn | Chặn format sai, version/algorithm không hỗ trợ, salt/hash sai kích thước và tham số vượt giới hạn trước khi tính toán hoặc cấp phát lớn | Cao — 3 + 4 |
| PH06 | Benchmark và concurrency | Đo latency p50/p95, CPU/RAM và throughput trên Ubuntu với nhiều login đồng thời; giới hạn số tác vụ hash cùng lúc, timeout/hàng đợi có giới hạn | Cao — 2 + 4 |
| PH07 | Tương thích OTP/session | Rehash không vô tình làm hỏng challenge/session đang hợp lệ; reset mật khẩu thật vẫn thu hồi quyền đúng chính sách | Cao — 2 + 3 |
| PH08 | Schema và rollout | Cột hash đủ dài cho format mới; reader hiểu legacy/new trước khi bật writer mới; không truncate hash và không rollback sang bản không đọc được format mới | Cao — 2 |

Microsoft có format chứa tham số và hỗ trợ kết quả `SuccessRehashNeeded`; xem [mã nguồn PasswordHasher của Microsoft](https://source.dot.net/Microsoft.Extensions.Identity.Core/PasswordHasher.cs.html). Dùng trực tiếp hasher không có nghĩa thao tác cập nhật database tự xảy ra: flow xác thực của ứng dụng phải xử lý kết quả và lưu hash mới. Format salt/hash hiện có cần nhánh verify legacy khi chuyển đổi.

Không thể chuyển hash PBKDF2 cũ thành hash Argon2id của cùng mật khẩu khi không biết mật khẩu. Nâng cấp khi người dùng đăng nhập thành công hoặc khi họ đặt lại mật khẩu. Không lưu plaintext để phục vụ migration.

Code OTP/session hiện dùng dữ liệu credential để phát hiện thay đổi mật khẩu. Rehash làm thay đổi salt/hash dù mật khẩu vẫn giữ nguyên. Cần thiết kế rõ version cho thay đổi credential thực sự so với nâng cấp cách lưu hash, hoặc cập nhật thứ tự tạo challenge/session để tránh vô hiệu hóa nhầm. Mọi đường reset/change password phải giữ được cơ chế thu hồi phiên.

### 13.3. Chọn PBKDF2 hay Argon2id

Giữ PBKDF2 hiện tại cho Bài tập 2.2 để bám yêu cầu và làm baseline. Với đồ án, OWASP ưu tiên Argon2id cho hệ thống mới, với cấu hình tối thiểu 19 MiB bộ nhớ, 2 iterations và parallelism 1. Đây là mức tối thiểu để bắt đầu đánh giá, không phải cấu hình tối ưu cho mọi máy. Argon2id tiêu tốn cả bộ nhớ và tính toán, giúp tăng chi phí đoán mật khẩu hàng loạt. Tham khảo [OWASP: Argon2id](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html#argon2id).

Lộ trình đề xuất: versioned storage và migration trước; benchmark PBKDF2/Argon2id sau; chọn tham số dựa trên máy Ubuntu và tải đồng thời dự kiến. Không chỉ tăng work factor thật cao: mỗi login sai cũng tiêu tốn tài nguyên server. Trong bản đồ án, server thực hiện password verification và áp dụng giới hạn tải; client không được giữ DB credential để tự xác thực.

### 13.4. Bộ kiểm thử và bằng chứng cần bổ sung

| Test | Kết quả mong đợi |
|---|---|
| Hai lần tạo hash cho cùng mật khẩu | Salt/hash khác nhau, cả hai verify đúng |
| Mật khẩu sai hoặc bản ghi malformed | Từ chối an toàn, không crash hoặc làm lộ chi tiết bí mật |
| Legacy PBKDF2 600.000 vòng | Verify thành công và báo cần rehash khi chính sách mới yêu cầu |
| Thay chính sách cost | Hash cũ vẫn verify bằng tham số đã lưu; hash mới dùng tham số mới |
| Reset diễn ra đồng thời với rehash | Rehash không ghi đè mật khẩu vừa reset; password cũ không có hiệu lực trở lại |
| OTP/session trong và sau migration | Không vô hiệu hóa nhầm do rehash; reset thực vẫn thu hồi phiên/challenge theo chính sách |
| Hash record chứa cost/length vượt giới hạn | Bị từ chối trước khi thực hiện công việc tốn tài nguyên |
| Nhiều login đồng thời | Đo latency/CPU/RAM; server vẫn phục vụ các chức năng khác trong giới hạn tải đã công bố |
| Unicode và mật khẩu ở biên độ dài | Hành vi tạo/verify nhất quán; không tự trim hoặc cắt ngắn mật khẩu |
| Schema/rollout | Format mới lưu trọn vẹn; legacy/new cùng được đọc; ghi rõ giới hạn rollback |

Đưa benchmark, cấu hình phần cứng, tham số thuật toán và kết quả thực vào báo cáo Cryptography. Password hashing bảo vệ mật khẩu khi database bị lấy cắp; không thay thế OTP, chống brute-force online, khôi phục tài khoản an toàn hoặc authorization. Các hạng mục này là cải tiến dự kiến, chưa có kết quả kiểm thử thực tế trong bản đối chiếu.

## 14. Giới hạn của đánh giá này

Đã đọc các tài liệu Markdown mới, đối chiếu phần đề xuất mật mã liên quan và kiểm tra các file code/schema nêu trên. Không thay đổi code ứng dụng, không dừng dịch vụ, không triển khai server và không push Git trong phiên này.

Các kiểm thử tự động của dự án có nền tảng auth/OTP nhưng không chứng minh custom framing, hai kết nối TCP, CSI classification hoặc CP-ABE. Chưa chạy lại test hoặc kiểm tra tình trạng server Ubuntu trong phiên đối chiếu này. Nghiệm thu và số điểm cần bằng chứng chạy thực tế, không suy ra chỉ từ tên file hoặc số lượng test.
