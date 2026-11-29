namespace Hospital.Imaging;

/// <summary>Bộ ba định danh của ảnh DICOM.</summary>
/// <param name="StudyUid">Study Instance UID.</param>
/// <param name="SeriesUid">Series Instance UID.</param>
/// <param name="SopInstanceUid">SOP Instance UID.</param>
public sealed record DicomUids(string StudyUid, string SeriesUid, string SopInstanceUid)
{
    /// <summary>Cho biết cả ba UID có hợp lệ hay không.</summary>
    public bool IsValid => ImagingTransport.IsUid(StudyUid) && ImagingTransport.IsUid(SeriesUid) &&
        ImagingTransport.IsUid(SopInstanceUid);
}
