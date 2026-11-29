using System.Net;
using System.Text;
using Hospital.Imaging;
using HospitalImagingImporter;

// args chứa tên lệnh, mã bệnh nhân DEMO- và đường dẫn DICOM khi lệnh cần tệp.
if (args.Length == 1 && args[0] is "--help" or "-h")
{
    Usage();
    return 0;
}
if (args.Length < 2 || !DicomFixture.IsDemoPatient(args[1]) ||
    !((args[0] == "seed" && args.Length == 2) ||
        (args[0] is "fixture" or "validate" or "import" && args.Length == 3)))
{
    Usage();
    return 2;
}

string command = args[0], patientId = args[1];
using var operation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; operation.Cancel(); };
var ct = operation.Token;
try
{
    if (command == "fixture")
    {
        // Tạo tệp mới để giữ nguyên mọi tệp đầu vào đã dùng cho lần nhập trước.
        await using var output = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write);
        await output.WriteAsync(await DicomFixture.Create(patientId), ct);
        Console.WriteLine("Synthetic DICOM fixture created. Retain this file for retries.");
        return 0;
    }

    // name là phần tên cấu hình sau tiền tố riêng của công cụ nhập.
    string? Setting(string name) => Environment.GetEnvironmentVariable("HOSPITAL_IMAGING_" + name);
    var fhirBase = ImagingTransport.HttpsBase(Setting("FHIR_URL"));
    string? system = Setting("PATIENT_SYSTEM");
    if (!Uri.TryCreate(system, UriKind.Absolute, out _) || system.Contains('|'))
        throw new InvalidDataException("Configure HOSPITAL_IMAGING_PATIENT_SYSTEM as an absolute identifier URI.");
    using var fhirCertificate = ImagingTransport.LoadCertificate(Setting("FHIR_CERTIFICATE"), Setting("FHIR_CERTIFICATE_PASSWORD"));
    using var fhirHttp = ImagingTransport.CreateHttp();
    var fhir = new FhirClient(fhirHttp, fhirBase,
        ImagingTransport.FhirTokens(fhirBase, Setting("TENANT_ID"), Setting("FHIR_CLIENT_ID"), fhirCertificate));

    // Lệnh seed chỉ tạo tài nguyên FHIR và không kết nối tới Orthanc.
    using var orthancCertificate = command == "seed" ? null :
        ImagingTransport.LoadCertificate(Setting("ORTHANC_CERTIFICATE"), Setting("ORTHANC_CERTIFICATE_PASSWORD"), forTls: true);
    using var orthancHttp = ImagingTransport.CreateHttp(orthancCertificate, useProxy: false,
        trustedCaPath: command == "seed" ? null : Setting("ORTHANC_CA"));
    var dicom = new DicomWebClient(orthancHttp, command == "seed" ? fhirBase : ImagingTransport.HttpsBase(Setting("ORTHANC_URL")));
    var importer = new StudyImporter(fhir, dicom, system);
    if (command == "seed")
    {
        Console.WriteLine($"Synthetic Patient logical ID: {await importer.Seed(patientId, ct)}");
        Console.WriteLine("The matching synthetic Observation is present.");
        return 0;
    }

    // Giữ khóa tệp độc quyền trong suốt lần nhập trên máy vận hành được chỉ định.
    string lockDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HospitalImagingImporter");
    Directory.CreateDirectory(lockDirectory);
    using var importLock = command == "import" ? new FileStream(Path.Combine(lockDirectory, "import.lock"),
        FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None) : null;
    await using var input = File.OpenRead(args[2]);
    var fixture = DicomFixture.Parse(await ImagingTransport.ReadBounded(input, DicomFixture.MaxBytes, ct), patientId);
    using var hospital = HospitalClient(Setting("HOSPITAL_ADMIN_URL"));
    // Yêu cầu nhập trực tiếp để thông tin đăng nhập không đi qua đối số dòng lệnh.
    if (Console.IsInputRedirected) throw new InvalidDataException("Sign in from an interactive console.");
    Console.Write("Operator staff ID or email: ");
    string identifier = Console.ReadLine() ?? "";
    var mapping = await OperatorMapping.Read(hospital, patientId, identifier, Secret("Hospital password: "),
        () => Secret("Authenticator code: "), ct);
    string? id = await importer.Execute(fixture, mapping, command == "validate", ct);
    Console.WriteLine(command == "validate" ? "Validation passed." : $"Verified ImagingStudy/{id}.");
    Console.WriteLine($"Original SHA-256: {fixture.Sha256}");
    return 0;
}
catch (InvalidDataException ex) { Console.Error.WriteLine(ex.Message); return 1; }
catch (HttpRequestException ex) { Console.Error.WriteLine($"Service request failed ({(int?)ex.StatusCode ?? 0})."); return 1; }
catch (IOException ex) { Console.Error.WriteLine(ex.Message); return 1; }
catch (OperationCanceledException) { Console.Error.WriteLine("Operation cancelled or timed out."); return 1; }
catch (Exception ex) { Console.Error.WriteLine($"Importer failed: {ex.GetType().Name}."); return 1; }

// Tạo kết nối trực tiếp đến tuyến quản trị riêng. value là URL Tailscale IPv4 tại cổng 18082.
static HttpClient HospitalClient(string? value)
{
    if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Port != 18082 || uri.AbsolutePath != "/" ||
        uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 || uri.Query.Length != 0 ||
        uri.Fragment.Length != 0 || !IPAddress.TryParse(uri.Host, out var address) ||
        address.GetAddressBytes() is not [100, >= 64 and <= 127, _, _])
        throw new InvalidDataException("Configure the private HospitalApi Tailscale IPv4 origin on port 18082.");
    var client = ImagingTransport.CreateHttp(useProxy: false);
    client.BaseAddress = uri;
    return client;
}

// Đọc mật khẩu hoặc mã TOTP mà không hiện ký tự. prompt là lời nhắc trên màn hình.
static string Secret(string prompt)
{
    Console.Write(prompt);
    var text = new StringBuilder();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) break;
        if (key.Key == ConsoleKey.Backspace) { if (text.Length > 0) text.Length--; }
        else if (!char.IsControl(key.KeyChar)) text.Append(key.KeyChar);
    }
    Console.WriteLine();
    return text.ToString();
}

// In các lệnh tạo mẫu, tạo tài nguyên FHIR, xác minh và nhập dữ liệu.
static void Usage() => Console.WriteLine("""
    HospitalImagingImporter fixture DEMO-P001 fixture.dcm
    HospitalImagingImporter seed DEMO-P001
    HospitalImagingImporter validate DEMO-P001 fixture.dcm
    HospitalImagingImporter import DEMO-P001 fixture.dcm
    """);
