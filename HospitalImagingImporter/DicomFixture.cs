using System.Globalization;
using System.Security.Cryptography;
using FellowOakDicom;
using FellowOakDicom.Imaging;
using FellowOakDicom.IO.Buffer;
using Hospital.Imaging;

namespace HospitalImagingImporter;

/// <summary>Ảnh DICOM tổng hợp và các trường dùng để đối chiếu kho ảnh.</summary>
/// <param name="PatientId">Mã bệnh nhân tổng hợp do bệnh viện cấp.</param>
/// <param name="Uids">Bộ UID của nghiên cứu, chuỗi và ảnh.</param>
/// <param name="SopClass">UID của lớp lưu trữ SOP.</param>
/// <param name="Modality">Mã phương thức chụp.</param>
/// <param name="StudyDate">Ngày nghiên cứu theo định dạng FHIR.</param>
/// <param name="Bytes">Byte nguyên bản của tệp DICOM.</param>
public sealed record DicomFixture(string PatientId, DicomUids Uids, string SopClass, string Modality,
    string? StudyDate, byte[] Bytes)
{
    public const int MaxBytes = 8 * 1024 * 1024;
    /// <summary>Mã băm SHA-256 của byte gốc để đối chiếu.</summary>
    public string Sha256 => Convert.ToHexString(SHA256.HashData(Bytes));

    /// <summary>Kiểm tra mã hợp lệ và bắt đầu bằng DEMO-.</summary>
    /// <param name="id">Mã bệnh nhân tổng hợp do bệnh viện cấp.</param>
    public static bool IsDemoPatient(string id) => ImagingTransport.IsId(id) &&
        id.StartsWith("DEMO-", StringComparison.Ordinal) && id.Length > 5;

    /// <summary>Đọc và kiểm tra tệp DICOM đã khử định danh, một khung.</summary>
    /// <param name="bytes">Nội dung tệp cần kiểm tra.</param>
    /// <param name="selectedPatient">Mã bệnh nhân đã chọn, phải trùng Patient ID.</param>
    public static DicomFixture Parse(byte[] bytes, string selectedPatient)
    {
        if (!IsDemoPatient(selectedPatient) || bytes.Length > MaxBytes)
            throw new InvalidDataException("Use a DEMO- patient ID and a DICOM fixture of at most 8 MiB.");
        var dataset = DicomFile.Open(new MemoryStream(bytes, writable: false), FileReadOption.ReadAll).Dataset;
        // key là thẻ DICOM cần đọc, nếu thiếu thì trả chuỗi rỗng.
        string Tag(DicomTag key) => dataset.GetSingleValueOrDefault(key, "");
        if (Tag(DicomTag.PatientID) != selectedPatient || Tag(DicomTag.PatientIdentityRemoved) != "YES" ||
            Tag(DicomTag.BurnedInAnnotation) != "NO" || !dataset.Contains(DicomTag.PixelData) ||
            DicomPixelData.Create(dataset).NumberOfFrames != 1)
            throw new InvalidDataException("Expected a matching, de-identified, single-frame demo image.");

        var uids = new DicomUids(Tag(DicomTag.StudyInstanceUID), Tag(DicomTag.SeriesInstanceUID), Tag(DicomTag.SOPInstanceUID));
        string sopClass = Tag(DicomTag.SOPClassUID), modality = Tag(DicomTag.Modality);
        if (!uids.IsValid || !ImagingTransport.IsUid(sopClass) || string.IsNullOrWhiteSpace(modality))
            throw new InvalidDataException("Required DICOM identifiers or modality are missing.");

        string? date = DateOnly.TryParseExact(Tag(DicomTag.StudyDate), "yyyyMMdd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var studyDate) ? studyDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
        return new(selectedPatient, uids, sopClass, modality, date, bytes);
    }

    /// <summary>Tạo ảnh thử dạng bàn cờ, độc lập với dữ liệu lâm sàng.</summary>
    /// <param name="patientId">Mã bệnh nhân tổng hợp do bệnh viện cấp.</param>
    public static async Task<byte[]> Create(string patientId)
    {
        if (!IsDemoPatient(patientId)) throw new InvalidDataException("Use a synthetic DEMO- patient ID.");
        // Sinh UID mới từ UUID một lần khi tạo ảnh, sau đó lưu để lần nhập lại dùng cùng tệp.
        string NewUid() => DicomUIDGenerator.GenerateDerivedFromUUID().UID;
        var dataset = new DicomDataset(DicomTransferSyntax.ExplicitVRLittleEndian)
        {
            { DicomTag.PatientID, patientId }, { DicomTag.PatientName, "SYNTHETIC^DEMO" },
            { DicomTag.PatientIdentityRemoved, "YES" }, { DicomTag.BurnedInAnnotation, "NO" },
            { DicomTag.SOPClassUID, DicomUID.SecondaryCaptureImageStorage.UID },
            { DicomTag.StudyInstanceUID, NewUid() }, { DicomTag.SeriesInstanceUID, NewUid() },
            { DicomTag.SOPInstanceUID, NewUid() }, { DicomTag.Modality, "OT" },
            { DicomTag.StudyDate, DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture) },
            { DicomTag.StudyID, "1" }, { DicomTag.SeriesNumber, "1" }, { DicomTag.InstanceNumber, "1" },
            { DicomTag.ConversionType, "SYN" }, { DicomTag.Rows, (ushort)128 }, { DicomTag.Columns, (ushort)128 },
            { DicomTag.SamplesPerPixel, (ushort)1 }, { DicomTag.PhotometricInterpretation, "MONOCHROME2" },
            { DicomTag.BitsAllocated, (ushort)8 }, { DicomTag.BitsStored, (ushort)8 },
            { DicomTag.HighBit, (ushort)7 }, { DicomTag.PixelRepresentation, (ushort)0 }
        };
        byte[] pixels = new byte[128 * 128];
        for (int y = 0; y < 128; y++)
            for (int x = 0; x < 128; x++)
                pixels[y * 128 + x] = (byte)(((x / 16) + (y / 16)) % 2 == 0 ? 40 + x : 180 + x / 2);
        DicomPixelData.Create(dataset, true).AddFrame(new MemoryByteBuffer(pixels));
        using var output = new MemoryStream();
        await new DicomFile(dataset).SaveAsync(output);
        return output.ToArray();
    }
}
