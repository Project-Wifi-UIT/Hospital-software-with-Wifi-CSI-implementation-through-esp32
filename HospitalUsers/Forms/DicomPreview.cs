using FellowOakDicom;
using FellowOakDicom.Imaging;

namespace HospitalUsers.Forms;

internal static class DicomPreview
{
    static DicomPreview() => new DicomSetupBuilder()
        .RegisterServices(services => services.AddFellowOakDicom().AddImageManager<WinFormsImageManager>())
        .Build();

    public static Bitmap Render(byte[] data, string instanceUid)
    {
        using var input = new MemoryStream(data, writable: false);
        var dataset = DicomFile.Open(input, FileReadOption.ReadAll).Dataset;
        if (dataset.GetSingleValueOrDefault(DicomTag.SOPInstanceUID, "") != instanceUid ||
            !dataset.Contains(DicomTag.PixelData) ||
            dataset.GetSingleValueOrDefault<ushort>(DicomTag.Rows, 0) is 0 or > 4096 ||
            dataset.GetSingleValueOrDefault<ushort>(DicomTag.Columns, 0) is 0 or > 4096 ||
            dataset.GetSingleValueOrDefault<ushort>(DicomTag.SamplesPerPixel, 0) is not (1 or 3) ||
            dataset.GetSingleValueOrDefault<ushort>(DicomTag.BitsAllocated, 0) is not (8 or 16 or 32) ||
            dataset.InternalTransferSyntax.IsEncapsulated)
            throw new InvalidDataException("Unsupported DICOM preview or mismatched instance.");
        using var image = new DicomImage(dataset).RenderImage(0);
        return image.AsClonedBitmap();
    }
}
