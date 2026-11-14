// Chon bo kiem thu va tao kho tai khoan gia cho cac bai thu.
// Mac dinh khong ket noi database that; --sql-integration la che do rieng.
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Security;
if(args.Contains("--sql-integration")) { await AuthenticatorSqlChecks.Run(); await OperationsSqlChecks.Run(); }
else { await OperationsChecks.Run(); await AuthenticatorChecks.Run(); }
// Dong ho gia lap cho phep tua thoi gian de kiem thu het han OTP va khoa tai khoan
sealed class MutableClock : TimeProvider
{
    public DateTimeOffset Now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => Now;
}
// Kho tai khoan gia trong bo nho dung cho SmokeTests
sealed class MemoryRepository:IUserRepository
{
    public const string AdminPassword="Network!123456";
    public readonly Dictionary<int,User> Users=new();public int Audits;public bool ThrowReads;
    public MemoryRepository(){var h=PasswordHasher.Create(AdminPassword);Users[99]=new(99,"BV-A999","Test Administrator","admin@hospitalX.vn","CNTT","Doctor","0912345678",true,DateTime.Now,null,h.Salt,h.Hash,true,"APPROVED","Doctor");}
    public Task<bool> ExistsAsync(string id,string email)=>Task.FromResult(Users.Values.Any(x=>x.StaffId==id||x.Email==email));
    public Task AddAsync(Registration r,string salt,string hash){if(Users.Values.Any(x=>x.StaffId==r.StaffId||x.Email==r.Email))throw new DuplicateUserException();Users[1]=new(1,r.StaffId,r.FullName,r.Email,r.Department,r.RequestedRole,r.Phone,r.Consent,DateTime.Now,null,salt,hash);return Task.CompletedTask;}
    public Task<User?> FindAsync(string id){if(ThrowReads)throw new IOException("Sensitive details");return Task.FromResult(Users.Values.FirstOrDefault(x=>x.StaffId==id||x.Email==id));}
    public Task<DateTime> UpdateLastLoginAsync(int id){Users[id]=Users[id] with {LastLogin=DateTime.Now};return Task.FromResult(Users[id].LastLogin!.Value);}
    public Task<IReadOnlyList<User>> GetPendingUsersAsync()=>Task.FromResult<IReadOnlyList<User>>(Users.Values.Where(x=>!x.IsAdmin&&x.ApprovalStatus=="PENDING").ToArray());
    public Task<bool> DecideRequestAsync(int id,int admin,string decision,string? role){if(!Users[admin].IsAdmin||!Users.TryGetValue(id,out var u)||u.IsAdmin||u.ApprovalStatus!="PENDING"||decision=="APPROVED"&&u.RequestedRole!=role)return Task.FromResult(false);Users[id]=u with {ApprovalStatus=decision,ApprovedRole=decision=="APPROVED"?role:null};Audits++;return Task.FromResult(true);}
    public Task<bool> ResetPasswordAsync(int id,string expected,string salt,string hash){if(!Users.TryGetValue(id,out var u)||u.PasswordHash!=expected)return Task.FromResult(false);Users[id]=u with {Salt=salt,PasswordHash=hash};return Task.FromResult(true);}
}
