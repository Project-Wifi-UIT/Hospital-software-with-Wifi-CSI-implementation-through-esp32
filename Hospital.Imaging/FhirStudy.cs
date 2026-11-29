using System.Globalization;
using System.Text.Json;

namespace Hospital.Imaging;

/// <summary>Bộ ba định danh của ảnh DICOM.</summary>
/// <param name="StudyUid">Study Instance UID.</param>
/// <param name="SeriesUid">Series Instance UID.</param>
/// <param name="SopInstanceUid">SOP Instance UID.</param>
public sealed record DicomUids(string StudyUid, string SeriesUid, string SopInstanceUid)
{
    /// <summary>Đường dẫn DICOMweb tới ảnh.</summary>
    public string InstancePath => $"studies/{StudyUid}/series/{SeriesUid}/instances/{SopInstanceUid}";
    /// <summary>Cho biết cả ba UID có hợp lệ hay không.</summary>
    public bool IsValid => ImagingTransport.IsUid(StudyUid) && ImagingTransport.IsUid(SeriesUid) &&
        ImagingTransport.IsUid(SopInstanceUid);
}

/// <summary>Dữ liệu sử dụng từ tài nguyên ImagingStudy.</summary>
/// <param name="Id">Mã logic ImagingStudy.</param>
/// <param name="PatientReference">Tham chiếu Patient.</param>
/// <param name="Started">Thời điểm bắt đầu nếu có.</param>
/// <param name="Modalities">Mã phương thức chụp.</param>
/// <param name="Image">Bộ UID của ảnh nếu xác định được.</param>
public sealed record FhirStudy(string Id, string PatientReference, DateTimeOffset? Started, string[] Modalities, DicomUids? Image)
{
    public const string UidSystem = "urn:dicom:uid";
    public const string OidPrefix = "urn:oid:";

    /// <summary>Đọc các định danh và liên kết của nghiên cứu.</summary>
    /// <param name="resource">Tài nguyên ImagingStudy dạng JSON.</param>
    public static FhirStudy Parse(JsonElement resource)
    {
        var id = resource.Text("id");
        var subject = resource.Property("subject").Text("reference");
        if (resource.Text("resourceType") != "ImagingStudy" || !ImagingTransport.IsId(id) || subject is null)
            throw new InvalidDataException("FHIR returned an invalid ImagingStudy.");
        var series = resource.Array("series").ToArray();
        var modalities = resource.Array("modality").Select(m => m.Text("code"))
            .Concat(series.Select(s => s.Property("modality").Text("code")))
            .OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        DateTimeOffset? started = DateTimeOffset.TryParse(resource.Text("started"), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var date) ? date : null;

        DicomUids? image = null;
        var studyIdentifiers = resource.Array("identifier").Where(i => i.Text("system") == UidSystem).ToArray();
        if (resource.Text("status") == "available" && series.Length == 1 && studyIdentifiers.Length == 1)
        {
            var instances = series[0].Array("instance").ToArray();
            string? study = studyIdentifiers[0].Text("value");
            if (instances.Length == 1 && study?.StartsWith(OidPrefix, StringComparison.Ordinal) == true)
            {
                var candidate = new DicomUids(study[OidPrefix.Length..], series[0].Text("uid") ?? "", instances[0].Text("uid") ?? "");
                if (candidate.IsValid) image = candidate;
            }
        }
        return new(id!, subject, started, modalities, image);
    }
}
