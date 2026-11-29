using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Azure.Core;
using Azure.Identity;

namespace Hospital.Imaging;

/// <summary>Thiết lập HTTPS, chứng thư và giới hạn dữ liệu dùng chung.</summary>
public static partial class ImagingTransport
{
    /// <summary>Chuẩn hóa URL gốc trước khi ghép đường dẫn tương đối.</summary>
    /// <param name="value">URL HTTPS từ cấu hình.</param>
    public static Uri HttpsBase(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new IOException("An HTTPS imaging service URL is required.");
        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
    }

    /// <summary>Nạp chứng thư có khóa riêng từ PFX.</summary>
    /// <param name="path">Đường dẫn tệp PFX.</param>
    /// <param name="password">Mật khẩu tệp PFX.</param>
    /// <param name="forTls">Dùng khóa cho bắt tay TLS thay vì chỉ ký mã xác thực.</param>
    public static X509Certificate2 LoadCertificate(string? path, string? password, bool forTls = false)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new IOException("Imaging certificate file is required.");
        try
        {
            // Schannel cần khóa có thể truy cập trong hồ sơ người dùng khi xác thực mTLS trên Windows.
            // Không dùng PersistKeySet để khóa được dọn khi chứng thư được giải phóng.
            var storage = forTls && OperatingSystem.IsWindows()
                ? X509KeyStorageFlags.UserKeySet
                : X509KeyStorageFlags.EphemeralKeySet;
            var certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password, storage);
            if (certificate.HasPrivateKey) return certificate;
            certificate.Dispose();
            throw new IOException("Imaging certificate needs a private key.");
        }
        catch (CryptographicException ex) { throw new IOException("Could not load imaging certificate.", ex); }
    }

    /// <summary>Tạo máy khách xác thực TLS theo kho tin cậy cấu hình và chặn chuyển hướng.</summary>
    /// <param name="clientCertificate">Chứng thư mTLS khi cần.</param>
    /// <param name="useProxy">Cho phép dùng proxy hệ thống.</param>
    /// <param name="trustedCaPath">Tệp CA riêng chỉ được tin cậy cho kết nối của máy khách này.</param>
    public static HttpClient CreateHttp(X509Certificate2? clientCertificate = null, bool useProxy = true,
        string? trustedCaPath = null) =>
        new(CreateHandler(clientCertificate, useProxy, trustedCaPath)) { Timeout = TimeSpan.FromSeconds(20) };

    public static HttpMessageHandler CreateHandler(X509Certificate2? clientCertificate = null, bool useProxy = true,
        string? trustedCaPath = null)
    {
        if (!string.IsNullOrWhiteSpace(trustedCaPath))
        {
            // Giới hạn CA riêng vào máy khách Orthanc; TLS vẫn kiểm tra tên máy chủ.
            var policy = new X509ChainPolicy
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                RevocationMode = X509RevocationMode.NoCheck
            };
            try { policy.CustomTrustStore.Add(X509CertificateLoader.LoadCertificateFromFile(trustedCaPath)); }
            catch (CryptographicException ex) { throw new IOException("Could not load the Orthanc CA.", ex); }
            var privateHandler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = useProxy,
                SslOptions = { CertificateChainPolicy = policy }
            };
            if (clientCertificate is not null) privateHandler.SslOptions.ClientCertificates = [clientCertificate];
            return privateHandler;
        }

        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = useProxy };
        if (clientCertificate is not null) handler.ClientCertificates.Add(clientCertificate);
        return handler;
    }

    /// <summary>Tạo bộ lấy mã Entra theo phạm vi của dịch vụ FHIR.</summary>
    /// <param name="fhirBase">URL gốc xác định đối tượng mã truy cập.</param>
    /// <param name="tenant">Mã tenant Entra.</param>
    /// <param name="clientId">Mã ứng dụng Entra.</param>
    /// <param name="certificate">Chứng thư của ứng dụng có khóa riêng.</param>
    public static Func<CancellationToken, Task<string>> FhirTokens(Uri fhirBase, string? tenant, string? clientId,
        X509Certificate2 certificate)
    {
        if (!Guid.TryParse(tenant, out var directory) || !Guid.TryParse(clientId, out var application))
            throw new IOException("FHIR tenant and application GUIDs are required.");
        if (fhirBase.AbsolutePath != "/") throw new IOException("FHIR service URL must be the service origin.");
        var credential = new ClientCertificateCredential(directory.ToString(), application.ToString(), certificate);
        var scope = new TokenRequestContext([fhirBase.GetLeftPart(UriPartial.Authority) + "/.default"]);
        return async ct =>
        {
            try { return (await credential.GetTokenAsync(scope, ct)).Token; }
            catch (AuthenticationFailedException ex) { throw new IOException("FHIR credential was rejected.", ex); }
        };
    }

    /// <summary>Kiểm tra độ dài khai báo và đọc nội dung HTTP.</summary>
    /// <param name="content">Nội dung phản hồi.</param>
    /// <param name="maxBytes">Số byte tối đa.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public static async Task<byte[]> ReadBounded(HttpContent content, int maxBytes, CancellationToken ct)
    {
        if (content.Headers.ContentLength > maxBytes) throw new InvalidDataException("Imaging response exceeds its size limit.");
        await using var stream = await content.ReadAsStreamAsync(ct);
        return await ReadBounded(stream, maxBytes, ct);
    }

    /// <summary>Dừng đọc luồng nếu vượt giới hạn byte.</summary>
    /// <param name="stream">Luồng đầu vào.</param>
    /// <param name="maxBytes">Số byte tối đa.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public static async Task<byte[]> ReadBounded(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var data = new MemoryStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(), ct)) > 0)
        {
            if (data.Length + read > maxBytes) throw new InvalidDataException("Imaging response exceeds its size limit.");
            data.Write(buffer, 0, read);
        }
        return data.ToArray();
    }

    /// <summary>Kiểm tra cú pháp mã tài nguyên.</summary>
    /// <param name="value">Mã cần kiểm tra.</param>
    public static bool IsId(string? value) => value is { Length: > 0 and <= 64 } &&
        value is not ("." or "..") && IdPattern().IsMatch(value);
    /// <summary>Kiểm tra cú pháp UID DICOM.</summary>
    /// <param name="value">UID cần kiểm tra.</param>
    public static bool IsUid(string? value) => value is { Length: > 0 and <= 64 } && UidPattern().IsMatch(value);

    [System.Text.RegularExpressions.GeneratedRegex(@"\A[A-Za-z0-9.-]+\z")]
    private static partial System.Text.RegularExpressions.Regex IdPattern();

    [System.Text.RegularExpressions.GeneratedRegex(@"\A(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*))+\z")]
    private static partial System.Text.RegularExpressions.Regex UidPattern();
}
