using System.Security.Cryptography;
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
    if (command == "seed")
    {
        var fhirBase = ImagingTransport.HttpsBase(Setting("FHIR_URL"));
        string? system = Setting("PATIENT_SYSTEM");
        if (!Uri.TryCreate(system, UriKind.Absolute, out _) || system.Contains('|'))
            throw new InvalidDataException("Configure HOSPITAL_IMAGING_PATIENT_SYSTEM as an absolute identifier URI.");
        using var certificate = ImagingTransport.LoadCertificate(Setting("FHIR_CERTIFICATE"), Setting("FHIR_CERTIFICATE_PASSWORD"));
        using var fhirHttp = ImagingTransport.CreateHttp();
        var fhir = new FhirClient(fhirHttp, fhirBase,
            ImagingTransport.FhirTokens(fhirBase, Setting("TENANT_ID"), Setting("FHIR_CLIENT_ID"), certificate));
        string identifierToken = system + "|" + patientId;
        await fhir.ConditionalCreate("Patient", identifierToken, new
        {
            resourceType = "Patient", identifier = new[] { new { system, value = patientId } },
            name = new[] { new { text = "Synthetic Demo Patient" } }
        }, ct);
        var page = await fhir.Search("Patient", "identifier", identifierToken, 2, ct);
        if (page.Next is not null || page.Resources.Count != 1 ||
            page.Resources[0].Text("id") is not { } fhirId || !ImagingTransport.IsId(fhirId) ||
            !page.Resources[0].Array("identifier").Any(item => item.Text("system") == system && item.Text("value") == patientId))
            throw new InvalidDataException("Expected exactly one matching synthetic FHIR Patient.");
        Console.WriteLine($"Synthetic Patient logical ID: {fhirId}");
        return 0;
    }

    // Giữ khóa tệp độc quyền trong suốt lần nhập trên máy vận hành được chỉ định.
    string lockDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HospitalImagingImporter");
    Directory.CreateDirectory(lockDirectory);
    using var importLock = command == "import" ? new FileStream(Path.Combine(lockDirectory, "import.lock"),
        FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None) : null;
    await using var input = File.OpenRead(args[2]);
    var bytes = await ImagingTransport.ReadBounded(input, DicomFixture.MaxBytes, ct);
    using var hospital = HospitalClient(Setting("HOSPITAL_API_URL"));
    // Yêu cầu nhập trực tiếp để thông tin đăng nhập không đi qua đối số dòng lệnh.
    if (Console.IsInputRedirected) throw new InvalidDataException("Sign in from an interactive console.");
    Console.Write("Operator staff ID or email: ");
    string identifier = Console.ReadLine() ?? "";
    try
    {
        Guid? id = await OperatorMapping.ImportAsync(hospital, patientId, identifier, Secret("Hospital password: "),
            () => Secret("Authenticator code: "), bytes, command == "validate", ct);
        Console.WriteLine(command == "validate" ? "Validation passed." : $"Verified protected study {id:N}.");
        Console.WriteLine($"Original SHA-256: {Convert.ToHexString(SHA256.HashData(bytes))}");
    }
    finally { CryptographicOperations.ZeroMemory(bytes); }
    return 0;
}
catch (InvalidDataException ex) { Console.Error.WriteLine(ex.Message); return 1; }
catch (HttpRequestException ex) { Console.Error.WriteLine($"Service request failed ({(int?)ex.StatusCode ?? 0})."); return 1; }
catch (IOException ex) { Console.Error.WriteLine(ex.Message); return 1; }
catch (OperationCanceledException) { Console.Error.WriteLine("Operation cancelled or timed out."); return 1; }
catch (Exception ex) { Console.Error.WriteLine($"Importer failed: {ex.GetType().Name}."); return 1; }

// Phiên bác sĩ dùng HospitalApi qua HTTPS.
static HttpClient HospitalClient(string? value)
{
    var uri = ImagingTransport.HttpsBase(value);
    if (uri.AbsolutePath != "/") throw new InvalidDataException("Configure the HTTPS HospitalApi origin.");
    var client = ImagingTransport.CreateHttp();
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
