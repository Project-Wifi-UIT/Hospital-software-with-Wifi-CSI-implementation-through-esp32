from pathlib import Path
from xml.sax.saxutils import escape
from reportlab.pdfgen import canvas
from reportlab.platypus import SimpleDocTemplate, Paragraph, Spacer, Table, TableStyle, Image, PageBreak
from reportlab.lib.styles import getSampleStyleSheet, ParagraphStyle
from reportlab.lib import colors
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.lib.utils import ImageReader
import pypdfium2 as pdfium

root=Path(__file__).resolve().parents[1]
evidence=root/'reports/evidence/2026-10-13'
out=root/'output/pdf'; out.mkdir(parents=True,exist_ok=True)
pdfmetrics.registerFont(TTFont('ArialVN',r'C:\Windows\Fonts\arial.ttf'))
pdfmetrics.registerFont(TTFont('ArialVNB',r'C:\Windows\Fonts\arialbd.ttf'))
pdfmetrics.registerFontFamily('ArialVN',normal='ArialVN',bold='ArialVNB')
styles=getSampleStyleSheet()
styles.add(ParagraphStyle(name='BodyVN',fontName='ArialVN',fontSize=10.5,leading=16,spaceAfter=9))
styles.add(ParagraphStyle(name='HeadVN',fontName='ArialVNB',fontSize=17,leading=23,spaceAfter=15))
styles.add(ParagraphStyle(name='SubVN',fontName='ArialVNB',fontSize=12,leading=17,spaceBefore=8,spaceAfter=8))
styles.add(ParagraphStyle(name='SmallVN',fontName='ArialVN',fontSize=8.5,leading=12,spaceAfter=6))
styles.add(ParagraphStyle(name='TitleVN',fontName='ArialVNB',fontSize=25,leading=34,spaceAfter=20))
story=[]
def p(t,style='BodyVN'): story.append(Paragraph(t,styles[style]))
def h(t): p(t,'HeadVN')
def sub(t): p(t,'SubVN')
def page(): story.append(PageBreak())
def table(headers,rows,widths):
    data=[[Paragraph(escape(str(x)),styles['SmallVN']) for x in row] for row in [headers]+rows]
    t=Table(data,colWidths=widths,repeatRows=1,hAlign='LEFT')
    t.setStyle(TableStyle([('BACKGROUND',(0,0),(-1,0),colors.HexColor('#e7eef5')),('VALIGN',(0,0),(-1,-1),'TOP'),('LEFTPADDING',(0,0),(-1,-1),8),('RIGHTPADDING',(0,0),(-1,-1),8),('TOPPADDING',(0,0),(-1,-1),7),('BOTTOMPADDING',(0,0),(-1,-1),7),('LINEBELOW',(0,0),(-1,0),0.7,colors.HexColor('#8ba0b5')),('LINEBELOW',(0,1),(-1,-1),0.3,colors.HexColor('#d2dbe4'))]))
    story.append(t);story.append(Spacer(1,12))
def shot(name,caption):
    path=evidence/'report-self'/name
    if name.startswith('sql-'): path=evidence/'sql-report'/name
    if name.startswith('ui-') or name == 'sql-stopped.png': path=evidence/'ui-report'/name
    w,hh=ImageReader(str(path)).getSize(); target=min(490/w,365/hh)
    story.append(Image(str(path),width=w*target,height=hh*target));story.append(Spacer(1,7));p(caption,'SmallVN')

p('BÁO CÁO BÀI TẬP 2.2','TitleVN')
h('Ứng dụng quản lý người dùng')
p('Môn học: Lập trình mạng căn bản<br/>Khoa Mạng máy tính và Truyền thông<br/>Ngày lập báo cáo: 13/10/2026')
p('Đăng ký và đăng nhập bằng C# Windows Forms với SQL Server. Báo cáo trình bày cấu trúc chương trình, ảnh giao diện thực thi, cách bảo vệ mật khẩu, kết quả kiểm thử và các điều chỉnh so với thiết kế bài 2.1.')
sub('Thông tin bài nộp')
table(['MSSV','Họ và tên'],[['25520840','Nguyễn Đăng Khiêm'],['25520887','Bùi Mạnh Khôi'],['25520871','Nguyễn Lương Anh Khoa'],['25520858','Lê Đăng Khoa']],[120,370])
p('Mã lớp: NT106.R14<br/>Giảng viên: Lê Minh Khánh Hội')
p('Kho mã nguồn dành cho giảng viên:<br/><link href="https://github.com/25520840-code/Networking-Lab" color="#155b9b">https://github.com/25520840-code/Networking-Lab</link><br/>Nhánh nộp do nhóm xác nhận:<br/><link href="https://github.com/25520840-code/Networking-Lab/tree/feature/hospital-internet-api" color="#155b9b">Mở mã nguồn nhánh feature/hospital-internet-api</link><br/>Có thể bấm trực tiếp các liên kết trên trong trình đọc PDF.','SmallVN')
p('Mã nguồn đã kiểm thử: <link href="https://github.com/25520840-code/Networking-Lab/commit/c99f2b51434db26f1a47fc616720731ae2daf6a6" color="#155b9b">commit c99f2b5</link>. Báo cáo và bằng chứng được lưu cùng nhánh nộp.','SmallVN')
sub('Tóm tắt kết quả')
p('Ngày 13/10/2026: đạt 28 kiểm tra WinForms, 51 kiểm tra API/OTP, 10 kiểm tra SQL thật và 26 kiểm tra UI/SQL cô lập. Đã xác nhận Tab/Enter, chuyển ba form và dừng–khởi động lại SQL Server thử. Mỗi bộ có phạm vi riêng, không coi tổng số kiểm tra là số yêu cầu độc lập.')
page()
h('1  Phạm vi và cấu trúc chương trình')
p('Theo trang 1–2 của đề bài, bài tập 2.2 dùng SQL Server và cho phép WinForms kết nối trực tiếp tới database. Phần truy vấn được tách khỏi xử lý nút bấm để có thể chuyển sang server khi phát triển đồ án mạng.')
table(['Chế độ','Luồng xử lý'],[['Bài tập 2.2','WinForms → AuthService → UserRepository → SQL Server'],['Mở rộng Internet','WinForms → HospitalApiClient → HTTPS API → dịch vụ nghiệp vụ → SQL Server']],[112,378])
table(['Thành phần','Trách nhiệm'],[['Program.cs','Khởi tạo ứng dụng, chọn API hoặc chế độ database theo cấu hình.'],['Forms/*.cs','Xử lý sự kiện, chuyển form, khóa nút khi chờ và trình bày kết quả.'],['Forms/*.Designer.cs và .resx','Khai báo controls, bố cục và tài nguyên phục vụ Windows Forms Designer.'],['Validation.cs','Kiểm tra mã nhân viên, email, tên, số điện thoại, mật khẩu và xác nhận.'],['AuthService.cs','Điều phối đăng ký/đăng nhập, băm/verify và chuyển lỗi kỹ thuật thành thông báo.'],['UserRepository.cs','Thực hiện SELECT, INSERT, UPDATE bằng tham số và thao tác bất đồng bộ.'],['PasswordHasher.cs','Tạo salt/hash và kiểm tra mật khẩu bằng PBKDF2.']],[166,324])
sub('Cơ sở dữ liệu')
p('Bảng dbo.Users lưu UserId, TenDangNhap, MatKhauBam, Salt, HoTen, Email, NgayTao và LanDangNhapCuoi. TenDangNhap được dùng làm mã nhân viên BV-xxxx. Các trường mở rộng gồm khoa/phòng, vai trò đề nghị, số điện thoại, đồng ý bảo mật và trạng thái duyệt. ApprovalAudit lưu quyết định của quản trị viên.')
p('Kiểm tra trùng trước INSERT giúp báo lỗi sớm; ràng buộc UNIQUE bảo vệ khi hai yêu cầu tới gần đồng thời. Repository xử lý lỗi SQL 2601/2627 thành thông báo trùng. Các tham số như @staff, @email và @hash tách dữ liệu khỏi câu lệnh SQL. NVARCHAR được dùng cho các trường chữ tiếng Việt.')
page()
h('2  Giao diện đăng nhập')
shot('login.png','Hình 1. LoginForm được chụp từ ứng dụng đang chạy trong chế độ tự kiểm thử.')
p('Form có ô mã nhân viên/email, ô mật khẩu được che, nút Đăng nhập, Thoát, liên kết đăng ký và vùng lỗi. Nút Quên mật khẩu là chức năng mở rộng của chế độ API. Các controls dùng tên có ý nghĩa như txtTenDangNhap và txtMatKhau.')
sub('Luồng xử lý')
p('Khi nhấn Đăng nhập, ứng dụng xóa lỗi cũ, khóa nút và gọi dịch vụ bất đồng bộ. Dịch vụ kiểm tra dữ liệu, tìm tài khoản rồi verify mật khẩu với salt đã lưu. Trường hợp tên hợp lệ nhưng không tồn tại và trường hợp mật khẩu sai trả cùng thông báo. Ô mật khẩu được xóa sau xử lý.')
p('Ở chế độ trực tiếp, xác thực thành công cập nhật lần đăng nhập cuối và mở MainForm. Ở chế độ API, người dùng phải hoàn thành OTP trước khi nhận phiên. Đăng xuất đóng MainForm, thu hồi phiên API nếu có và quay về LoginForm.')
p('Lưu ý hiện trạng: Validation.Login vẫn kiểm tra định dạng định danh và độ dài mật khẩu 8–64. Đề xuất đơn giản hóa kiểm tra login mới được thảo luận, chưa được coi là thay đổi đã triển khai.','SmallVN')
page()
h('3  Giao diện đăng ký')
shot('register.png','Hình 2. RegisterForm thực thi với các ô nhập và liên kết đọc thỏa thuận bảo mật.')
p('Form thu thập họ tên, mã nhân viên, email nhận OTP, số điện thoại, khoa/phòng, vai trò đề nghị, mật khẩu và xác nhận. Các nhãn lỗi có vị trí cố định cạnh trường tương ứng. Checkbox bảo mật mặc định chưa được chọn; mở tài liệu không tự động đồng ý.')
sub('Kiểm tra và lưu tài khoản')
p('Validation.Register kiểm tra mã BV- kèm 4–7 ký tự in hoa/số, họ tên Unicode 2–50 ký tự, email thuộc miền cấu hình, điện thoại 10 chữ số và mật khẩu 12–64 ký tự. Hai mật khẩu phải trùng và người dùng phải đồng ý bảo mật. Mật khẩu được băm trước khi gọi repository lưu tài khoản.')
p('Vai trò hiện là yêu cầu để quản trị viên duyệt, không tự cấp quyền. Email Gmail được cho phép trong cấu hình mặc định nhằm thử OTP bằng hộp thư có thật. Luồng chỉ kích hoạt tài khoản từ danh sách nhân viên có sẵn và việc bỏ dropdown vai trò là định hướng tiếp theo, chưa triển khai trong phiên bản này.','SmallVN')
page()
h('4  Giao diện chính và xử lý lỗi')
shot('sql-main.png','Hình 3. MainForm hiển thị tài khoản thử BV-QD05C9E được đăng ký và đọc lại từ SQL Server thật trên Ubuntu.')
p('MainForm hiển thị tên, mã nhân viên, email, điện thoại, khoa/phòng, vai trò đề nghị, trạng thái phê duyệt, ngày tạo và lần đăng nhập cuối. Nút Đăng xuất đưa người dùng về form đăng nhập. Người mới có thể xem hồ sơ nhưng chưa được cấp quyền xem dữ liệu bệnh nhân hoặc CSI.')
sub('Các đường lỗi')
p('Dữ liệu không hợp lệ được trả về theo từng trường. Lỗi truy cập database hoặc timeout được chuyển thành thông báo tiếng Việt, không đưa stack trace lên giao diện. Khi kết thúc yêu cầu thất bại, nút được bật lại để thử tiếp. Truy vấn dùng OpenAsync và ExecuteReaderAsync/ExecuteNonQueryAsync nhằm tránh chặn giao diện khi chờ I/O.')
p('Giao diện quản trị và OTP là phần mở rộng. Bản hiện tại chưa triển khai hồ sơ bệnh nhân, đặt lịch, đối chiếu giấy tờ tùy thân hoặc luồng CSI; các chức năng đó không được dùng để chứng minh hoàn thành bài 2.2.','SmallVN')
page()
h('5  Băm mật khẩu và bảo vệ dữ liệu')
table(['Tham số','Giá trị trong code'],[['Thuật toán','PBKDF2-HMAC-SHA256'],['Hàm .NET','Rfc2898DeriveBytes.Pbkdf2'],['Số vòng lặp','600.000'],['Salt','16 byte từ RandomNumberGenerator.GetBytes'],['Hash đầu ra','32 byte'],['Dạng lưu','Base64 của salt và hash'],['So sánh','CryptographicOperations.FixedTimeEquals']],[155,335])
sub('Khi đăng ký')
p('PasswordHasher.Create sinh salt mới, dẫn xuất hash từ mật khẩu và salt, sau đó trả hai chuỗi Base64. Chương trình lưu hai chuỗi này, không lưu mật khẩu nguyên văn. Với cùng một mật khẩu, salt mới làm kết quả hash khác nhau giữa các lần tạo.')
sub('Khi đăng nhập')
p('PasswordHasher.Verify giải mã Base64, kiểm tra salt dài 16 byte và hash dài 32 byte, tính lại PBKDF2 rồi so sánh bằng FixedTimeEquals. Hàm này giảm rò rỉ do so sánh byte; không có nghĩa toàn bộ quy trình đăng nhập luôn có thời gian giống nhau. Chuỗi Base64 không hợp lệ bị từ chối thay vì làm văng ứng dụng.')
sub('Lý do lựa chọn')
p('PBKDF2 phù hợp yêu cầu bài 2.2 và có sẵn trong .NET. Băm mật khẩu không phải mã hóa để giải ngược. Salt không cần giữ bí mật nhưng phải ngẫu nhiên riêng; work factor làm mỗi lần đoán tốn tài nguyên hơn. Không dùng SHA-256 đơn thuần để lưu mật khẩu.')
sub('Giới hạn và hướng cải tiến')
p('Hiện số vòng lặp là hằng trong code. Nếu đổi hằng mà không lưu phiên bản/tham số của hash cũ, tài khoản cũ sẽ verify sai. Cải tiến dự kiến là versioned hash, nhánh kiểm tra legacy, rehash sau xác thực thành công và benchmark Argon2id. Các cải tiến này chưa được triển khai. OTP, giới hạn đăng nhập và phân quyền vẫn là những cơ chế riêng.')
page()
h('6  Tám trường hợp kiểm thử bắt buộc')
p('Bằng chứng lưu tại reports/evidence/2026-10-13: 28 PASS tự kiểm thử, 51 PASS API/OTP, 10 PASS SQL và 26 PASS UI/SQL cô lập. Các ca dưới dùng AuthService/UserRepository thật; API/OTP dùng kho dữ liệu và hộp thư thử. Phím được đưa qua ProcessDialogKey của WinForms, không phải thao tác tay.','SmallVN')
table(['Ca','Thao tác và mong đợi','Kết quả thực tế'],[
['01','Đăng ký hợp lệ; thêm một Users.','Đạt: SELECT xác nhận tên/hash trên SQL thật. UI cô lập: Login → Register; Enter tạo tài khoản và trở lại Login với mã điền sẵn.'],
['02','Đăng ký trùng; báo lỗi, không thêm bản ghi.','Đạt SQL thật: dịch vụ từ chối trùng; gọi INSERT bỏ qua precheck vẫn bị UNIQUE chặn. Không phải phép đo tải đồng thời.'],
['03','Mật khẩu xác nhận khác; báo lỗi tại chỗ, không lưu.','Đạt trên RegisterForm: Enter báo lỗi xác nhận, focus về ô xác nhận; SELECT xác nhận không có dòng SQL mới.'],
['04','Bỏ trống trường bắt buộc; báo lỗi đúng ô và focus.','Đạt trên RegisterForm với họ tên trống: Enter báo lỗi, focus về họ tên và không tạo dòng SQL. Chưa kiểm tra focus mọi tổ hợp lỗi.'],
['05','Đăng nhập đúng; mở Main và hiển thị đúng tên.','Đạt: Enter đăng nhập SQL, mở Main đúng tên; Enter đăng xuất trở lại Login. LastLogin đã được xác nhận trong bộ SQL.'],
['06','Đúng mã, sai mật khẩu; lỗi chung và xóa mật khẩu.','Đạt trên LoginForm thật với SQL: thông báo chung, mật khẩu bị xóa, nút được bật lại.'],
['07','Mã không tồn tại; thông báo giống ca 06.','Đạt trên LoginForm thật với SQL; thông báo giống ca 06 và giao diện vẫn dùng được.'],
['08','Dừng SQL Server; lỗi kết nối, bật lại nút, không crash.','Đạt: docker stop SQL thử, UI báo lỗi/xóa mật khẩu/bật lại nút; docker start rồi cùng tài khoản đăng nhập được.']
],[30,205,255])
p('Ca 08 dừng container hospital-course-sql-test độc lập; không dừng hospital-sql đang phục vụ ứng dụng. SQL thử chứa dữ liệu tổng hợp và được tự xóa khi hoàn tất. Phạm vi kiểm thử bàn phím và ảnh minh chứng được trình bày ở mục 10.')
page()
h('7  Điều chỉnh so với thiết kế bài 2.1')
table(['Thiết kế hoặc yêu cầu ban đầu','Hiện thực và lý do'],[['TCP Socket cho đồ án','Bài 2.2 giữ chế độ truy cập SQL trực tiếp theo đề. API HTTPS là phần mở rộng; chưa thay thế yêu cầu tự viết socket của đồ án.'],['Chưa duyệt thì chặn đăng nhập','Cho xem hồ sơ cá nhân để đáp ứng tiêu chí tài khoản mới đăng nhập được. Quyền giám sát vẫn chưa cấp.'],['Mật khẩu mô tả 12 nhưng regex 8 ký tự','Đăng ký thống nhất 12–64; login kiểm tra 8–64. Tránh áp lại chính sách tạo mật khẩu khi xác thực.'],['Gợi ý SHA-256 hoặc bcrypt','Dùng PBKDF2-HMAC-SHA256 600.000 vòng theo bài 2.2; không dùng SHA-256 đơn thuần.'],['Email chỉ hospitalX.vn','Cho phép thêm gmail.com mặc định để thử OTP. Giới hạn lưu 100 ký tự theo schema.'],['Regex điện thoại chứa dấu |','Dùng 0[35789][0-9]{8}, không chấp nhận ký tự | như một chữ số.'],['Checkbox cam kết không có nội dung đọc','Thêm tài liệu thỏa thuận và cửa sổ đọc; người dùng tự chọn đồng ý.'],['Ba form cơ bản','Giữ Login/Register/Main; bổ sung admin, OTP và quên mật khẩu trong chế độ API.']],[210,280])
sub('Đối chiếu thang điểm')
p('Đề bài phân bổ: giao diện 2,5; đăng ký 2,5; đăng nhập 2,5; cơ sở dữ liệu 1,0; băm mật khẩu 0,5; chất lượng code và lỗi 1,0. Báo cáo không tự quy đổi kiểm thử thành điểm: kết quả chấm phụ thuộc demo và chứng cứ tích hợp thực tế.')
page()
h('8  Hướng dẫn sử dụng và chuẩn bị nộp')
sub('Chạy để kiểm tra bài 2.2')
p('Trên máy phát triển, chuẩn bị .NET 10 SDK, SQL Server và schema Users cùng migration profile. Dùng cấu hình kết nối riêng, không ghi mật khẩu DB vào Git. Start-App.ps1 hỗ trợ chế độ legacy của bài tập; chọn chế độ này khi cần trình diễn kiến trúc truy cập SQL trực tiếp. Không phát hành credential DB cho người dùng Internet.')
sub('Chạy bản mở rộng Internet')
p('Giải nén toàn bộ ZIP Windows x64, mở HospitalUsers.exe và cấu hình ApiUrl trong hospital-client.json theo địa chỉ HTTPS của nhóm. Ubuntu API phải hoạt động. Bản phân phối yêu cầu file cấu hình và không fallback sang truy cập database khi thiếu file. Khi địa chỉ tunnel thay đổi, cập nhật cấu hình trước khi đăng nhập.')
p('Từ Login chọn Đăng ký, nhập dữ liệu hợp lệ, mở thỏa thuận bảo mật và chọn đồng ý. Chế độ API yêu cầu OTP qua email đã đăng ký. Đăng nhập thành công mở hồ sơ cá nhân. Chọn Đăng xuất khi kết thúc. Không gửi mật khẩu hoặc OTP trong ảnh chụp báo cáo.')
sub('Hoàn thiện bài nộp')
p('Nhánh nộp được nhóm xác nhận là feature/hospital-internet-api. Giảng viên có thể dùng liên kết trên bìa để xem nhánh và commit c99f2b5 đã kiểm thử. PDF, log và ảnh đã được rà soát: chỉ dùng tài khoản tổng hợp; không chứa mật khẩu, chuỗi kết nối hay SMTP secret. Không chuyển bài nộp sang main.')
sub('Tài liệu và bằng chứng')
p('1. BaiTap2.2_QuanLyNguoiDung.pdf, 11 trang: phạm vi trang 1–2; băm trang 6–7; tám ca kiểm thử trang 9–10; sản phẩm nộp trang 10; checklist trang 11.<br/>2. Thiết kế Nhóm 1 và mã nguồn HospitalUsers.<br/>3. reports/evidence/2026-10-13: log và ảnh của từng bộ kiểm thử.<br/>4. HospitalApi.SmokeTests/Program.cs, Run-SqlIntegrationTests.ps1, Run-UiIntegrationTests.ps1 và database/run-isolated-sql-test.sh.','SmallVN')
sub('Kết luận')
p('Tám ca bắt buộc đã có bằng chứng trong phạm vi ghi rõ tại bảng kiểm thử, gồm ca dừng SQL thật trong môi trường cô lập. Kết quả không thay thế kiểm thử tải, an ninh toàn diện hoặc thử nghiệm gửi Gmail thật; chưa coi ứng dụng là hệ thống bệnh viện sẵn sàng vận hành.')
page()
h('9  Bằng chứng chạy SQL Server thật')
shot('sql-wrong-password.png','Hình 4. Nhập sai mật khẩu với tài khoản có thật trong SQL Server: thông báo chung, ô mật khẩu đã xóa và nút Đăng nhập được bật lại.')
p('Lần chạy bắt đầu 20:28:05 ngày 13/10/2026 (Asia/Saigon). Build Release thành công, 0 lỗi và 0 cảnh báo. Bộ SQL có 10 PASS, không có FAIL. Kết nối dùng SSH tunnel; mật khẩu SQL và mật khẩu thử không được in ra log.')
p('Hai tài khoản tổng hợp BV-QD05C9E và BV-SD05C9E được giữ ở trạng thái PENDING, không có quyền admin. Cùng một mật khẩu thử sinh ngẫu nhiên được dùng để chứng minh hai bản ghi có salt/hash khác nhau. Mật khẩu này không được lưu trong báo cáo hoặc log. Có thể xóa hai tài khoản bằng quy trình quản trị sau khi hoàn tất đánh giá.')
p('Bộ tự kiểm thử cũ có dòng ghi “live registration pending” vì nó chỉ chạy trong bộ nhớ. Trạng thái tích hợp SQL trong báo cáo này được xác định bởi sql-test.txt của lần chạy riêng, không bởi dòng ghi chú chung đó. Bộ API dùng hộp thư giả nên không phải bằng chứng Gmail đã gửi OTP thật.','SmallVN')


page()
h('10  Bàn phím, chuyển form và dừng SQL')
shot('sql-stopped.png','Hình 5. LoginForm khi container SQL thử đã dừng: thông báo kết nối, ô mật khẩu trống và nút Đăng nhập được bật lại.')
p('Lần chạy UI/SQL: 22:31:36 ngày 13/10/2026. Xác nhận SQL dừng lúc 22:31:51; xác nhận đăng nhập phục hồi lúc 22:31:57 (giờ Việt Nam). Log có 26 PASS và không có FAIL. Sau kiểm thử, container thử và credential tạm đã được xóa.')
table(['Nhóm thao tác','Kết quả'],[
['Tab','Register: 11 bước từ Họ tên đến Hủy. Login: 6 bước từ định danh đến Thoát. Main: Tab quay về Đăng xuất với tài khoản không phải admin.'],
['Enter / Escape','Enter gửi đăng ký, từ chối sai xác nhận và tên trống, đăng nhập, đăng xuất. Escape đóng Register và trở về Login.'],
['Chuyển form','Login → Register → Login → Main → Login; kiểm tra mã điền sẵn, tên hiển thị và xóa mật khẩu.'],
['Sửa lỗi tìm được','RegisterForm dùng ActiveControl để đưa focus về trường lỗi sau khi bật lại controls. Ca sai xác nhận và tên trống đã chạy lại đạt.']
],[110,380])
p('Giới hạn: tự động điều khiển controls và xử lý phím của WinForms trên Windows; chưa là thử nghiệm bàn phím vật lý, trình đọc màn hình, mọi mức DPI hoặc mọi trường hợp lỗi. SQL thử dùng schema tối thiểu cho đăng ký/đăng nhập, không kiểm chứng migration quản trị hay reset password.','SmallVN')

def footer(c,d):
    c.setFont('ArialVN',8);c.setFillColor(colors.HexColor('#586778'))
    c.drawString(52,30,'Lập trình mạng căn bản | Bài tập 2.2')
    c.drawRightString(543,30,str(d.page))
dest=out/'BaoCao_BaiTap2_2_QuanLyNguoiDung_VI.pdf'
SimpleDocTemplate(str(dest),pagesize=(595.28,841.89),rightMargin=52,leftMargin=52,topMargin=48,bottomMargin=48,title='Báo cáo Bài tập 2.2 Quản lý người dùng',author='').build(story,onFirstPage=footer,onLaterPages=footer)
doc=pdfium.PdfDocument(str(dest)); qa=root/'tmp/pdfs/report-qa';qa.mkdir(parents=True,exist_ok=True)
for i in range(len(doc)):doc[i].render(scale=1.3).to_pil().save(qa/f'page-{i+1}.png')
print(str(dest));print('Pages:',len(doc))
