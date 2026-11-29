# Triển khai demo FHIR R4 và DICOM

HospitalApi và SQL Server chạy trên máy Ubuntu hiện tại. Azure FHIR giữ các tài nguyên tổng hợp Patient, Observation và ImagingStudy. Orthanc trên máy ảo Azure giữ tệp DICOM gốc và chỉ mục trên đĩa gắn tại `/srv/orthanc-data`. WinForms gọi HospitalApi bằng phiên đăng nhập của bác sĩ.

## Chuẩn bị dịch vụ

1. Xác nhận FHIR `/metadata` trả phiên bản R4. Gán **FHIR Data Reader** cho ứng dụng Entra của HospitalApi và **FHIR Data Writer** cho ứng dụng Entra của công cụ nhập. Phạm vi của hai quyền là đúng dịch vụ FHIR demo. Mỗi ứng dụng có chứng thư xác thực riêng. Chỉ gửi chứng thư công khai cho Entra và giữ khóa riêng trên máy sử dụng.
2. Đưa máy Orthanc vào tailnet hiện tại. Giới hạn quyền kết nối TCP 443 đến máy này cho Ubuntu HospitalApi và máy vận hành đã chọn. Không mở quy tắc inbound công khai trên Azure. Kiểm tra máy WinForms và các thiết bị tailnet ngoài hai máy đã chỉ định.
3. Dùng CA riêng cho proxy Orthanc. Chứng thư máy chủ cần SAN khớp tên DNS Tailscale và quyền `serverAuth`. Cấp hai chứng thư `clientAuth` có số sê-ri khác nhau. Mỗi máy tạo khóa riêng và gửi CSR cho người quản lý CA. Cấu hình đường dẫn tệp CA công khai cho máy khách Orthanc để xác minh TLS trong phạm vi ứng dụng.
4. Trên máy ảo, chuẩn bị thư mục gốc chỉ quản trị viên được sửa. Đặt CA công khai vào `ca.pem`, chứng thư và khóa máy chủ vào `server.pem` và `server.key`, chứng thư công khai của hai máy khách vào `hospital-api.pem` và `importer.pem`. Đặt quyền 0600 cho khóa máy chủ. Chạy `sudo bash install-orthanc-private-proxy.sh <tên-DNS-Tailscale> <thư-mục-TLS> <IP-HospitalApi> <IP-máy-vận-hành>`. Proxy đối chiếu IPv4 Tailscale của thiết bị với chứng thư mTLS và kiểm tra phương thức/đường dẫn trước khi gọi Orthanc trên loopback.

Khóa và CSR đã chuẩn bị trên máy demo nằm trong `/etc/orthanc/private-tls`. Đối chiếu SAN trong `server.csr` với DNS mà Tailscale gán sau khi kết nối, rồi chuyển **CSR công khai** cho người quản lý CA để ký. Giữ `server.key` trên VM. Dùng `openssl req -in server.csr -noout -verify -text` để kiểm tra chữ ký CSR và SAN.

## Ubuntu HospitalApi

Áp dụng `database/006-imaging-access.sql` sau migration 005 trên đúng cơ sở dữ liệu. Dùng tài khoản quản trị SQL để chạy migration. Tài khoản `hospital_app` chỉ đọc ánh xạ và phân công, đồng thời thêm được nhật ký. Dùng quy trình phát hành hiện có để chuyển sang bản HospitalApi chạy Linux và giữ lại bản trước để khôi phục nếu kiểm tra sức khỏe hoặc hồi quy thất bại.

Thêm các biến sau vào `~/.config/hospital-api/security.env` ở quyền 0600. Đường dẫn PFX trỏ đến tệp chỉ tài khoản chạy dịch vụ đọc được. Mỗi khóa mTLS chỉ dành cho Orthanc và mỗi khóa ứng dụng Entra chỉ dành cho FHIR.

| Biến | Giá trị |
| --- | --- |
| `Imaging__Fhir__BaseUrl` | URL HTTPS gốc của dịch vụ Azure FHIR. |
| `Imaging__Fhir__TenantId`, `Imaging__Fhir__ClientId` | ID tenant Entra và ID ứng dụng Reader. |
| `Imaging__Fhir__CertificatePath`, `Imaging__Fhir__CertificatePassword` | Tệp PFX của Reader và mật khẩu tệp. |
| `Imaging__Orthanc__BaseUrl` | `https://<tên-DNS-Tailscale>/dicom-web/`. |
| `Imaging__Orthanc__CertificatePath`, `Imaging__Orthanc__CertificatePassword` | Tệp PFX mTLS của HospitalApi và mật khẩu tệp. |
| `Imaging__Orthanc__TrustedCaPath` | Tệp PEM công khai của CA dành riêng cho Orthanc. |
| `Imaging__OperatorUserIds__0` | `UserId` số của tài khoản quản trị được phép tra ánh xạ. |

Cấu hình listener quản trị theo [hướng dẫn hiện có](../../docs/ADMIN-ACCESS-IMPLEMENTATION.md). Kiểm tra tuyến quản trị từ máy vận hành qua cổng 18082 và dùng tài khoản quản trị đã đăng ký TOTP.

## Nhập và mở ảnh

Dùng một máy Windows được chỉ định. Chạy công cụ dưới tài khoản Windows của người vận hành để Schannel truy cập được khóa mTLS trong hồ sơ người dùng. Thêm tiền tố `HOSPITAL_IMAGING_` vào các tên cấu hình sau. Giữ mật khẩu PFX trong phạm vi tiến trình chạy lệnh.

| Tên | Giá trị |
| --- | --- |
| `FHIR_URL`, `TENANT_ID`, `FHIR_CLIENT_ID` | URL FHIR HTTPS, tenant Entra và ID ứng dụng Writer. |
| `FHIR_CERTIFICATE`, `FHIR_CERTIFICATE_PASSWORD` | Tệp PFX Writer và mật khẩu tệp. |
| `PATIENT_SYSTEM` | URI định danh ổn định, chẳng hạn `urn:hospital:synthetic-patient`. |
| `ORTHANC_URL` | URL HTTPS riêng kết thúc bằng `/dicom-web/`. |
| `ORTHANC_CERTIFICATE`, `ORTHANC_CERTIFICATE_PASSWORD` | Tệp PFX mTLS riêng của người nhập và mật khẩu tệp. |
| `ORTHANC_CA` | Tệp PEM công khai của CA dành riêng cho Orthanc. |
| `HOSPITAL_ADMIN_URL` | URL riêng `http://<IPv4-Tailscale-của-Ubuntu>:18082/`. |

1. Chạy `HospitalImagingImporter fixture DEMO-P001 demo.dcm` để tạo ảnh. Giữ nguyên tệp cho mọi lần thử lại.
2. Chạy `HospitalImagingImporter seed DEMO-P001` và giữ mã logic Patient trả về. Trên Ubuntu, chạy `sudo python3 database/imaging-operator.py seed-patient --patient-id DEMO-P001 --fhir-patient-id <mã-logic> --display-name "Bệnh nhân tổng hợp 01"`.
3. Chạy `HospitalImagingImporter validate DEMO-P001 demo.dcm`, rồi `HospitalImagingImporter import DEMO-P001 demo.dcm`. Mỗi lệnh xác minh ánh xạ yêu cầu đăng nhập HospitalApi bằng mật khẩu và TOTP. Nếu ghi FHIR lỗi sau khi Orthanc đã lưu ảnh, chạy lại lệnh `import` với chính tệp đó.
4. Cấp phân công bằng `sudo python3 database/imaging-operator.py grant --staff-id <mã-bác-sĩ> --patient-id DEMO-P001 --minutes 60 --actor-staff-id <mã-quản-trị>`. Đăng nhập WinForms bằng bác sĩ đã duyệt, mở **Imaging Studies**, chọn bệnh nhân, lần chụp và **Mở ảnh**.
5. Kiểm tra bác sĩ thứ hai không được phân công. Thu hồi phân công bằng `sudo python3 database/imaging-operator.py revoke --staff-id <mã-bác-sĩ> --patient-id DEMO-P001 --actor-staff-id <mã-quản-trị>`, rồi thử mở lại ảnh bằng phiên bác sĩ trước đó.

Đối chiếu SHA-256 của tệp gốc với WADO-RS, kiểm tra số tài nguyên và ảnh sau lần chạy lại, và ghi kết quả HTTP cho các trường hợp cho phép hoặc từ chối. Khi sao lưu, dừng Orthanc để lấy nhất quán thư mục tệp DICOM, chỉ mục và cấu hình. Dùng bản sao lưu để chạy một Orthanc cách ly trước khi xác nhận có thể khôi phục.
