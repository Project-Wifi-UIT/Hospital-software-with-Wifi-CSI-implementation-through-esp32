# Tich hop JWT, tai khoan va CSI

Task: FRIEND-INTEGRATION-01. Owner: Codex. Nhanh: feature/friend-auth-improvements.

Chu du an da chon tich hop ca JWT, quan ly tai khoan va CSI trong huong dan,
giu SQL Server va buoc xac thuc TOTP. Day la ban tich hop phan mem; chua trien
khai len Ubuntu va chua chung minh do chinh xac cua thiet bi.

## Cach hoat dong

1. Nhan vien nhap mat khau va ma TOTP hoac ma khoi phuc nhu truoc.
2. May chu cap ve JWT, co han tam gio. Ung dung chi giu ve, khong giu khoa ky.
3. Moi yeu cau duoc kiem tra chu ky, han dung, danh sach phien va tai khoan/MFA
   moi nhat. Quyen khong lay tu vai tro nguoi dung tu khai trong ve.
4. Dang xuat xoa phien ngay. Doi mat khau, reset MFA hoac tang TokenVersion
   lam phien cu khong con dung duoc. Khoi dong lai API cung ket thuc moi phien.
5. JWT chi chua dinh danh va thoi gian; TokenVersion duoc kiem tra o may chu
   qua SessionVersion. Khong can them khoa JWT vao Windows client.

Khong chep nguyen hai file trong tmp vao HospitalUsers. Ban da sua nam tai
HospitalApi/JwtTokenManager.cs va HospitalApi/DeviceApiKeyValidator.cs.
Khong dung khoa mac dinh trong ban tham khao. Khoi dong API se that bai neu
thieu HOSPITAL_JWT_KEY; thieu danh sach thiet bi thi khong thiet bi nao duoc gui.

## Chuan bi database va khoa

- Chay cac migration SQL Server 002, 003, 004, roi 005-account-csi.sql tren
  database thu da sao luu. 005 them cot va bang, khong doi sang PostgreSQL.
- Tao HOSPITAL_JWT_KEY bang 32 byte ngau nhien, ma hoa Base64 chuan (44 ky tu).
  Khong dung cau van, mat khau de nho hay gia tri trong ma nguon.
- Moi thiet bi dung mot khoa ngau nhien rieng cung dinh dang tren.
- Tren Ubuntu, start-api.py doc ~/.config/hospital-api/security.env, quyen 600.
  File nay chi nam tren may chu, khong dua vao Git. Vi du TEN BIEN (cac gia tri
  trong dau ngoac la cho trong can thay, khong phai khoa dung duoc):

```dotenv
HOSPITAL_JWT_KEY=<khoa JWT rieng>
CsiDevices__0__Id=esp1
CsiDevices__0__Key=<khoa rieng cua esp1>
CsiDevices__0__Rooms=R1,R2
```

Them thiet bi bang chi so 1, 2... Id, session va phong chi gom chu ASCII,
so, gach duoi hoac gach ngang; dai 1-50 ky tu, phan biet hoa/thuong.
Sau khi doi cau hinh khoa hoac phong thiet bi, khoi dong lai API.
Khong dung chung khoa JWT voi khoa thiet bi.

## API quan ly tai khoan

Tat ca lenh ben duoi can JWT cua quan tri vien va duong mang rieng hien co.
Duong cong khai tra 404; tren mang rieng thieu phien tra 401, sai quyen tra 403.
Du lieu sai tra 400, khong the doi trang thai tra 409, thanh cong tra 200.

| Lenh | Dia chi | Noi dung |
| --- | --- | --- |
| PUT | /api/admin/users/{staffId}/revoke-sessions | Khong can body |
| PUT | /api/admin/users/{staffId}/suspend | Chi khoa nhan vien dang APPROVED |
| PUT | /api/admin/users/{staffId}/unsuspend | Chi mo lai nhan vien SUSPENDED |
| PUT | /api/admin/users/{staffId}/room | `{"roomNumber":"R1"}`; chi dieu duong APPROVED |

Khong khoa quan tri vien bang cac lenh nay. Ca bon thao tac tang TokenVersion
va luu nhat ky trong cung giao dich. Loi ghi nhat ky thi huy thay doi.
Phan phong moi yeu cau nhan vien dang nhap lai. Luong duyet tai khoan cu van
dung /api/admin/users/{id}/decision.

HospitalApiClient.ChangeAccountAsync(staffId, action, room) goi cac lenh tren.
action nhan revoke-sessions, suspend, unsuspend hoac room. Day la cac ham API
da tich hop; cua so quan tri hien tai van la cua so duyet, chua them nut moi.

Dang ky va duyet moi chi nhan Doctor/Nurse. IsAdmin van la quyen cap rieng.
Du lieu Edge_Engineer cu duoc giu de khong tu doi quyen lich su; vai tro nay
khong duoc doc CSI va khong con nam trong danh sach dang ky/duyet moi.

## Gui va doc CSI

POST /api/csi/records can X-Device-Id va X-Device-Api-Key. JWT nguoi dung
khong thay the khoa thiet bi. Vi du noi dung du lieu gia:

```json
{
  "schemaVersion": 1,
  "deviceId": "esp1",
  "sessionId": "capture-001",
  "sequence": 0,
  "roomNumber": "R1",
  "capturedAt": "2026-11-14T08:00:00Z",
  "data": "1,2,3"
}
```

- data la chuoi du lieu tho, khong rong, toi da 8192 byte UTF-8. May chu chua
  giai ma goi song va khong xac nhan du lieu nay hop le ve mat vat ly.
- Toan bo body JSON toi da 65536 byte. Cac API khac van giu muc 16384 byte.
- capturedAt la gio do ben gui khai, tu nam 1970 den toi da nam phut sau gio
  may chu; khong tu thay bang gio nhan. Gio nhan duoc luu rieng.
- deviceId phai khop header va roomNumber phai nam trong danh sach phong
  cua thiet bi. sequence khong am, phai duoc giu nguyen khi gui lai.
- Cung deviceId/sessionId/sequence va cung noi dung: tra 200, khong ghi them.
  Khac noi dung: tra 409. Ban ghi moi: 201. Dinh dang sai: 400; sai khoa: 401;
  sai phong/thiet bi: 403; body qua lon: 413; sai Content-Type: 415; loi kho: 503.
- Gioi han chung 120 yeu cau/phut/IP van giu nguyen. Day la giao dien upload
  co gioi han, khong phai duong truyen moi goi radio toc do cao.

GET /api/csi/rooms/{room}?limit=20 can JWT. limit tu 1 den 100. Nhan vien
phai APPROVED: Doctor doc duoc cac phong; Nurse chi doc ManagedRoom. May chu
kiem tra lai quyen trong giao dich doc va ghi nhat ky truoc khi tra du lieu.
HospitalApiClient.GetRoomCsiAsync(room, limit) doc ket qua; chua co dashboard.

Day la kho ban ghi tho phuc vu bai tap, khong tao ket luan FHIR hay chan doan.
Chua co firmware uploader, danh gia radio loss, thu phan cung, luu tru dai han,
xoa/xuat du lieu hay lien ket benh nhan. Chi dung du lieu gia/co phep trong lab.

## Kiem tra va ban giao

```powershell
dotnet build HospitalApi/HospitalApi.csproj -c Release --no-restore
dotnet build HospitalUsers/HospitalUsers.csproj -c Release --no-restore
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release --no-restore
git diff --check
```

Bo mac dinh dung kho gia, khong SQL/SMTP/SMS. Bo --sql-integration can ca
HOSPITAL_TEST_DB_CONNECTION va HOSPITAL_TEST_ADMIN_CONNECTION tro cung database
thu HospitalMfaTest_*, da ap dung 002-005 va co user hospital_app han che quyen.
Bo SQL thu gui trung dong thoi va loi ghi nhat ky de xac nhan huy toan bo giao dich.
Script deploy-authenticator.py da cap nhat de chay bo nay truoc khi doi ban chay.

Trong lan lam viec nay, ket noi localhost\SQL2025DEV that bai (loi SSL trong
sandbox; ngoai sandbox khong tim thay instance/het thoi gian). Chua ap dung
migration va chua chay bo SQL. Khong lay ket qua kho gia thay cho ket qua SQL.

Ban API moi can migration 005 va khoa JWT truoc khi chay. Client hien tai coi
AccessToken la chuoi va gui lai, nen khong can tu giai ma JWT. Phien cu ket thuc
khi doi ban chay. Quay lai API cu can xem lai tai khoan SUSPENDED truoc: API cu
chua hieu trang thai moi, khong duoc chi thay executable roi coi la rollback an toan.

Chu thich tieng Viet khong dau duoc them vao 79 tep ma nguon C#, Python,
PowerShell, Bash va SQL (gom tep bao cao lich su). Khong sua noi dung bao cao
da xuat, file sinh trong bin/obj, hay prototype bi ignore trong output/.
README.md va cac thay doi bao cao co san cua nguoi dung duoc giu nguyen.
