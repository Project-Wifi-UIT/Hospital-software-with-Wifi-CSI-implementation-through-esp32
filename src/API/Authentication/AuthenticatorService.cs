// Xu ly dang ky, dang nhap, lien ket ung dung xac thuc va doi mat khau.
// Chi cap phien sau khi kiem tra ma xac thuc; lien ket ung dung khong tu dang nhap.
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services;

namespace HospitalApi;

// Dieu phoi toan bo luong dang ky, dang nhap, lien ket TOTP, khoi phuc va doi mat khau.
public sealed class AuthenticatorService(IUserRepository users,IAuthenticatorRepository credentials,
    AuthService passwords,AuthenticatorChallenges challenges,MfaSecretProtector protector,SessionStore sessions,TimeProvider clock)
{
    private static (ApiResult,int) Invalid() => (new(false,"Mã hoặc yêu cầu không hợp lệ, đã dùng hoặc hết hạn. Hãy thử lại."),400);
    // Login, Setup va Verify dung until de thong bao thoi han; accountLocked chon thong bao khoa tai khoan.
    private static (ApiResult,int) CodeLocked(DateTimeOffset until, bool accountLocked) =>
        (new(false, accountLocked
            ? "Đã nhập sai mã 5 lần. Vui lòng thử lại khi hết thời gian khóa 5 phút."
            : "Đã dùng hết 5 lần nhập mã. Hãy đóng cửa sổ và bắt đầu lại bước xác thực.",
            BlockedUntil:until),429);
    // Tao chuoi phien ban thong tin xac thuc: doi mat khau, doi MFA hay tang TokenVersion deu lam phien cu het hieu luc.
    public static string SessionVersion(User user,AuthenticatorCredential credential) => AuthenticatorCodes.Hash(OtpStore.CredentialVersion(user)+":"+credential.Id+":"+user.TokenVersion);
    // Khoi tao phien thu thach tam thoi (challenge) va tra ve URI QR khi can thiet lap TOTP.
    private (ApiResult,int) Challenge(AuthenticatorChallenge payload,bool showSecret=false)
    {
        var created=challenges.Create(payload);
        if(created is null) return (new(false,"Máy chủ đang bận. Vui lòng thử lại."),503);
        // Label giu nguyen dau hai cham raw (issuer:account) vi Microsoft Authenticator giai ma tot hon dang percent-encode.
        string? uri=showSecret ? $"otpauth://totp/{Uri.EscapeDataString("Hospital")}:{Uri.EscapeDataString(payload.StaffId)}?secret={payload.Secret}&issuer=Hospital&algorithm=SHA1&digits=6&period=30" : null;
        string message=payload.Purpose switch
        {
            "totp-setup-required"=>"Cần mã thiết lập một lần do quản trị viên cấp để liên kết ứng dụng xác thực.",
            "totp-enrollment" or "totp-registration"=>"Quét QR bằng ứng dụng xác thực, rồi nhập mã 6 chữ số. Email chỉ dùng làm thông tin liên hệ.",
            "totp-self-reset"=>"Nhập mã 6 chữ số từ Authenticator hoặc mã khôi phục chưa dùng.",
            "totp-recovery"=>"Nhập một mã khôi phục đã lưu khi thiết lập ứng dụng xác thực.",
            _=>"Nhập mã từ ứng dụng xác thực hoặc một mã khôi phục chưa dùng."
        };
        return (new(true,message,ChallengeId:created.Value.Token,OtpPurpose:payload.Purpose,ExpiresAt:created.Value.Expiry,
            AuthenticatorSecret:showSecret?payload.Secret:null,AuthenticatorUri:uri),200);
    }
    // Kiem tra du lieu dang ky, bam mat khau va tao thu thach gan TOTP truoc khi ghi nguoi dung vao DB.
    public async Task<(ApiResult,int)> Register(Registration input)
    {
        var r=input with { StaffId=input.StaffId??"",FullName=input.FullName??"",Email=input.Email??"",Phone=input.Phone??"",Password=input.Password??"",Confirmation=input.Confirmation??"" };
        var errors=Validation.Register(r);
        if(errors.Count>0) return (new(false,"Vui lòng kiểm tra thông tin đăng ký.",errors),400);
        r=r with { StaffId=r.StaffId.Trim(),FullName=Validation.NormalizeName(r.FullName),Email=r.Email.Trim().ToLowerInvariant(),Phone=r.Phone.Trim() };
        if(await users.ExistsAsync(r.StaffId,r.Email)) return (new(false,"Mã nhân viên hoặc email đã được sử dụng."),400);
        var hash=await Task.Run(()=>PasswordHasher.Create(r.Password));
        return Challenge(new("totp-registration",r.StaffId,"",Secret:AuthenticatorCodes.NewSecret(),
            Registration:r with {Password="",Confirmation=""},Salt:hash.Salt,PasswordHash:hash.Hash),true);
    }
    // Xac thuc mat khau, chan tai khoan bi khoa/tu choi roi tao buoc nhap TOTP hoac ma kich hoat.
    public async Task<(ApiResult,int)> Login(LoginRequest input)
    {
        // result cho Login biet mat khau hop le va thoi diem het khoa neu co.
        var result=await passwords.VerifyCredentialsAsync(input.Identifier??"",input.Password??"");
        if(result.BlockedUntil is not null) return (new(false,result.Message,BlockedUntil:result.BlockedUntil),429);
        if(!result.Success) return (new(false,result.Message==AuthService.InvalidCredentials||result.Errors is not null?result.Message:"Máy chủ không thể xác thực tài khoản.",result.Errors),result.Errors is not null?400:result.Message==AuthService.InvalidCredentials?401:503);
        var user=result.User!;
        if(user.ApprovalStatus is "SUSPENDED" or "REJECTED") return (new(false,"Tài khoản không hoạt động."),403);
        var state=await credentials.Get(user.UserId);
        if(state?.LockedUntil is { } until && until>clock.GetUtcNow()) return CodeLocked(until,true);
        return Challenge(new(state is null?"totp-setup-required":"totp-login",user.StaffId,OtpStore.CredentialVersion(user),state?.Id));
    }
    // Xac nhan ma thiet lap do quan tri cap qua SSH, sau do sinh khoa TOTP moi de nguoi dung quet QR.
    public async Task<(ApiResult,int)> Setup(AuthenticatorSetupRequest input)
    {
        // payload giu yeu cau thiet lap; Failure dung limitUntil de tra loi khi het luot.
        var payload=challenges.Get(input.ChallengeId,"totp-setup-required",true,out var limitUntil);
        (ApiResult,int) Failure() => limitUntil is { } limit ? CodeLocked(limit,false) : Invalid();
        if(payload is null||input.EnrollmentToken?.Length!=64||!input.EnrollmentToken.All(Uri.IsHexDigit)) return Failure();
        var user=await users.FindAsync(payload.StaffId);
        if(user is null||OtpStore.CredentialVersion(user)!=payload.CredentialVersion) return Invalid();
        string tokenHash=AuthenticatorCodes.Hash(input.EnrollmentToken.ToUpperInvariant());
        if(!await credentials.HasEnrollment(user.UserId,tokenHash,clock.GetUtcNow())||!challenges.Consume(input.ChallengeId)) return Failure();
        return Challenge(new("totp-enrollment",user.StaffId,payload.CredentialVersion,Secret:AuthenticatorCodes.NewSecret(),EnrollmentHash:tokenHash),true);
    }
    // Khoi tao buoc khoi phuc mat khau bang ma khoi phuc; khong de lo tai khoan co ton tai hay khong.
    public Task<(ApiResult,int)> Recovery(RecoveryRequest input)
    {
        string identifier=(input.Identifier??"").Trim();
        if(!Validation.IsStaffId(identifier)&&!Validation.IsEmail(identifier)) return Task.FromResult<(ApiResult,int)>((new(false,"Nhập mã nhân viên hoặc email hợp lệ."),400));
        return RecoveryCore(identifier, "totp-recovery");
    }
    public Task<(ApiResult,int)> SelfReset(RecoveryRequest input)
    {
        string id = input.Identifier?.Trim() ?? "";
        return Validation.IsStaffId(id) || Validation.IsEmail(id)
            ? RecoveryCore(id, "totp-self-reset")
            : Task.FromResult<(ApiResult,int)>((new(false,"Nhập mã nhân viên hoặc email hợp lệ."),400));
    }

    private async Task<(ApiResult,int)> RecoveryCore(string identifier, string purpose)
    {
        var user=await users.FindAsync(identifier);
        var state=user is null?null:await credentials.Get(user.UserId);
        return Challenge(new(purpose,user?.StaffId??"",user is null?"":OtpStore.CredentialVersion(user),state?.Id));
    }
    // Xac minh ma TOTP hoac ma khoi phuc cho cac luong dang ky, lien ket MFA, dang nhap va khoi phuc.
    public async Task<(ApiResult,int)> Verify(OtpRequest input)
    {
        string purpose=input.Purpose??"";
        // payload gan ma voi yeu cau; Failure dung limitUntil de bao challenge het luot.
        var payload=challenges.Get(input.ChallengeId,purpose,true,out var limitUntil);
        (ApiResult,int) Failure() => limitUntil is { } limit ? CodeLocked(limit,false) : Invalid();
        if(payload is null) return Failure();
        string code=(input.Code??"").Trim();
        if(purpose is "totp-enrollment" or "totp-registration")
        {
            if(!AuthenticatorCodes.Verify(payload.Secret!,code,clock.GetUtcNow(),out long step)) return Failure();
            User? user=null;
            if(purpose=="totp-enrollment")
            {
                user=await users.FindAsync(payload.StaffId);
                if(user is null||OtpStore.CredentialVersion(user)!=payload.CredentialVersion) return Invalid();
            }
            if(!challenges.Consume(input.ChallengeId)) return Invalid();
            string[] codes=AuthenticatorCodes.NewRecoveryCodes(),hashes=codes.Select(x=>AuthenticatorCodes.RecoveryHash(x)!).ToArray();
            string encrypted=protector.Protect(payload.Secret!,payload.StaffId);
            if(purpose=="totp-registration")
            {
                try { await credentials.Register(payload.Registration!,payload.Salt!,payload.PasswordHash!,encrypted,step,hashes); }
                catch(DuplicateUserException) { return (new(false,"Mã nhân viên hoặc email đã được sử dụng."),400); }
            }
            else
            {
                if(!await credentials.Enable(user!.UserId,user.PasswordHash,payload.EnrollmentHash!,encrypted,step,hashes,clock.GetUtcNow())) return Invalid();
                sessions.RevokeUser(user.StaffId);
            }
            return (new(true,"Đã liên kết ứng dụng xác thực. Lưu các mã khôi phục; chúng chỉ hiển thị lần này. Đăng nhập lại bằng mã mới. Tài khoản mới vẫn cần quản trị viên duyệt.",RecoveryCodes:codes),purpose=="totp-registration"?201:200);
        }
        if(purpose is not ("totp-login" or "totp-recovery" or "totp-self-reset")) return Invalid();
        var current=await users.FindAsync(payload.StaffId);
        if(current is null||current.ApprovalStatus is "SUSPENDED" or "REJECTED"||OtpStore.CredentialVersion(current)!=payload.CredentialVersion) return Failure();
        var credential=await credentials.Get(current.UserId);
        if(credential is null||credential.Id!=payload.AuthenticatorId) return Failure();
        if(credential.LockedUntil is { } until && until>clock.GetUtcNow())
            return purpose=="totp-login" ? CodeLocked(until,true) : Failure();
        // RecordFailure tang bo dem MFA va dung updated de xac dinh tai khoan da bi khoa.
        async Task<(ApiResult,int)> RecordFailure()
        {
            await credentials.Failed(current.UserId,clock.GetUtcNow());
            var updated=await credentials.Get(current.UserId);
            return purpose=="totp-login" && updated?.LockedUntil is { } locked && locked>clock.GetUtcNow()
                ? CodeLocked(locked,true) : Failure();
        }
        string? recoveryHash=AuthenticatorCodes.RecoveryHash(code);
        long matchedStep=-1;
        bool totp=(purpose is "totp-login" or "totp-self-reset")&&recoveryHash is null&&AuthenticatorCodes.Verify(protector.Unprotect(credential.ProtectedSecret,current.StaffId),code,clock.GetUtcNow(),out matchedStep);
        if(!totp&&recoveryHash is null) return await RecordFailure();
        // Consume challenge before atomic SQL replay check; a concurrent request cannot reuse it.
        // Tieu thu thu thach truoc khi cap nhat SQL nguyen tu de hai yeu cau song song khong dung lai ma.
        if(!challenges.Consume(input.ChallengeId)) return Invalid();
        bool accepted=totp?await credentials.UseTotp(current.UserId,credential.Id,matchedStep,clock.GetUtcNow()):await credentials.UseRecovery(current.UserId,credential.Id,recoveryHash!,clock.GetUtcNow());
        if(!accepted) return await RecordFailure();
        if(purpose is "totp-recovery" or "totp-self-reset")
        {
            var grant=challenges.Create(payload with { Purpose="totp-reset", ResetVersion=SessionVersion(current,credential) });
            return grant is null?(new(false,"Máy chủ đang bận."),503):(new(true,"Đã xác minh. Đặt mật khẩu mới.",RecoveryToken:grant.Value.Token,ExpiresAt:grant.Value.Expiry),200);
        }
        var latest=await credentials.Get(current.UserId);
        if(latest?.Id!=credential.Id) return Invalid();
        var loginTime=await users.UpdateLastLoginAsync(current.UserId);
        // Danh dau phien bat dau o trang thai PENDING de ho tro tai lai khi admin duyet ma khong bo qua thu hoi phien.
        var session=sessions.Create(current.StaffId,SessionVersion(current,credential),current.ApprovalStatus=="PENDING");
        return session is null?(new(false,"Máy chủ đang bận."),503):(new(true,"Đăng nhập thành công.",User:UserProfile.From(current with {LastLogin=loginTime}),AccessToken:session.Value.Token,ExpiresAt:session.Value.ExpiresAt),200);
    }
    // Dat mat khau moi sau khi da xac minh ma khoi phuc va thu hoi moi phien dang nhap cu.
    public async Task<(ApiResult,int)> Reset(PasswordResetRequest input)
    {
        var payload=challenges.Get(input.RecoveryToken,"totp-reset");
        if(payload is null) return Invalid();
        var user=await users.FindAsync(payload.StaffId);
        var state=user is null?null:await credentials.Get(user.UserId);
        if(user is null || user.ApprovalStatus is "SUSPENDED" or "REJECTED" || state is null || state.Id!=payload.AuthenticatorId||OtpStore.CredentialVersion(user)!=payload.CredentialVersion) return Invalid();
        if(payload.ResetVersion != SessionVersion(user,state)) return Invalid();
        string password=input.Password??"";
        string? error=Validation.PasswordError(password,user.FullName,user.Email);
        if(error is not null) return (new(false,error),400);
        if(password!=input.Confirmation) return (new(false,"Mật khẩu xác nhận không khớp."),400);
        if(await Task.Run(()=>PasswordHasher.Verify(password,user.Salt,user.PasswordHash))) return (new(false,"Hãy chọn mật khẩu khác mật khẩu cũ."),400);
        var hash=await Task.Run(()=>PasswordHasher.Create(password));
        if(!challenges.Consume(input.RecoveryToken)||!await users.ResetPasswordAsync(user.UserId,user.PasswordHash,hash.Salt,hash.Hash)) return Invalid();
        sessions.RevokeUser(user.StaffId);
        return (new(true,"Đã đổi mật khẩu. Đăng nhập lại với ứng dụng xác thực hoặc mã khôi phục còn lại."),200);
    }
}
