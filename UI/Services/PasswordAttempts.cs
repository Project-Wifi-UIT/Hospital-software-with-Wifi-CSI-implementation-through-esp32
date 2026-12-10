namespace HospitalUsers.Services;

// Theo doi so lan nhap mat khau sai trong bo nho; clock duoc VerifyAsync dung de tinh han khoa.
public sealed class PasswordAttempts(TimeProvider clock)
{
    // Count va ExpiresAt duoc VerifyAsync dung de biet so lan sai va thoi diem het hieu luc.
    private sealed record Failure(int Count, DateTimeOffset ExpiresAt);
    // VerifyAsync tra cuu bo dem theo ma tai khoan hoac dinh danh chua xac dinh.
    private readonly Dictionary<string, Failure> failures = new(StringComparer.OrdinalIgnoreCase);
    // VerifyAsync chon mot semaphore theo dinh danh de tuan tu hoa cac lan thu cung tai khoan.
    private readonly SemaphoreSlim[] gates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1)).ToArray();

    // verify kiem tra mat khau; tra ve ket qua va thoi diem mo khoa neu da vuot nguong.
    public async Task<(bool Verified, DateTimeOffset? BlockedUntil)> VerifyAsync(string identifier, Func<bool> verify)
    {
        // gate bao ve ca buoc kiem tra mat khau va cap nhat bo dem cho dinh danh nay.
        var gate = gates[(int)((uint)StringComparer.OrdinalIgnoreCase.GetHashCode(identifier) % gates.Length)];
        await gate.WaitAsync();
        try
        {
            // now va count xac dinh cua so dem hien tai trong VerifyAsync.
            var now = clock.GetUtcNow();
            int count;
            lock (failures)
            {
                count = failures.TryGetValue(identifier, out var failure) && failure.ExpiresAt > now ? failure.Count : 0;
                if (count >= 5) return (false, failure!.ExpiresAt);
                if (count == 0)
                {
                    if (failures.Count >= 10_000)
                    {
                        foreach (var entry in failures.Where(entry => entry.Value.ExpiresAt <= now).ToArray())
                            failures.Remove(entry.Key);
                        if (failures.Count >= 10_000) throw new InvalidOperationException("Password attempt capacity reached.");
                    }
                    failures[identifier] = new(0, now.AddMinutes(5));
                }
            }

            // verified quyet dinh xoa hoac tang bo dem; expiresAt la han cua lan sai moi.
            bool verified = await Task.Run(verify);
            var expiresAt = clock.GetUtcNow().AddMinutes(5);
            lock (failures)
            {
                if (verified) failures.Remove(identifier);
                else failures[identifier] = new(++count, expiresAt);
            }
            return (verified, count >= 5 ? expiresAt : null);
        }
        finally { gate.Release(); }
    }
}
