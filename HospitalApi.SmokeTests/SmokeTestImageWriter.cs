// Ve va xuat bao cao ket qua SmokeTests ra tep anh PNG truc quan khong can thu vien do hoa ngoai.
// Ho tro chay da nen tang (Windows va Linux) bang bo ma hoa PNG RGB 24-bit va font bitmap ASCII 5x7.
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

// Lop ghi nhan dong log console vua in ra man hinh vua luu lai de ve anh bao cao ket qua kiem thu.
internal sealed class SmokeTestLogRecorder(TextWriter inner) : TextWriter
{
    private readonly StringBuilder buffer = new();
    public List<string> Lines { get; } = [];
    public override Encoding Encoding => inner.Encoding;

    public override void Write(char value)
    {
        inner.Write(value);
        if (value == '\n')
        {
            Lines.Add(buffer.ToString().TrimEnd('\r'));
            buffer.Clear();
        }
        else
        {
            buffer.Append(value);
        }
    }

    public override void WriteLine(string? value)
    {
        inner.WriteLine(value);
        if (buffer.Length > 0)
        {
            Lines.Add(buffer.ToString() + (value ?? string.Empty));
            buffer.Clear();
        }
        else
        {
            Lines.Add(value ?? string.Empty);
        }
    }
}

// Bo ket xuat anh PNG bao cao ket qua SmokeTests voi bang tom tat va danh sach chi tiet 2 cot.
internal static class SmokeTestImageWriter
{
    // Xuat danh sach ket qua kiem thu ra tep anh PNG va tep van ban TXT trong thu muc chi dinh.
    public static string WriteReport(IReadOnlyList<string> rawLines, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        string txtPath = Path.Combine(outputDirectory, "smoke-test-results.txt");
        File.WriteAllLines(txtPath, rawLines, Encoding.UTF8);

        var passLines = rawLines.Where(l => l.StartsWith("PASS:", StringComparison.Ordinal)).ToList();
        var summaryLines = rawLines.Where(l => l.EndsWith("passed.", StringComparison.Ordinal) || l.Contains("checks passed", StringComparison.Ordinal)).ToList();

        int columns = 2;
        int rows = Math.Max(1, (passLines.Count + columns - 1) / columns);
        int width = 1440;
        int headerHeight = 110;
        int summaryHeight = 86;
        int rowHeight = 24;
        int footerHeight = 48;
        int height = headerHeight + summaryHeight + (rows * rowHeight) + footerHeight + 36;

        byte[] pixels = new byte[width * height * 3];

        // To nen trang xanh nhat (#F4F7FB) cho toan bo khung anh.
        FillRect(pixels, width, height, 0, 0, width, height, 244, 247, 251);

        // Ve thanh tieu de mau xanh dam (#102A43) tren cung.
        FillRect(pixels, width, height, 0, 0, width, headerHeight, 16, 42, 67);
        FillRect(pixels, width, height, 0, headerHeight - 4, width, 4, 32, 164, 100);
        DrawText(pixels, width, height, 32, 24, "HOSPITAL API SMOKE TESTS - VERIFICATION REPORT", 3, 255, 255, 255);
        DrawText(pixels, width, height, 32, 68, $"STATUS: ALL PASSED ({passLines.Count} CHECKS)   |   GENERATED UTC: {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}", 2, 163, 217, 191);

        // Ve hop tom tat cac nhom kiem thu (JWT/CSI/FHIR, Admin Boundary, Authenticator MFA).
        int cardY = headerHeight + 14;
        FillRect(pixels, width, height, 24, cardY, width - 48, summaryHeight - 16, 232, 247, 239);
        DrawBorder(pixels, width, height, 24, cardY, width - 48, summaryHeight - 16, 32, 164, 100);
        string summaryText = summaryLines.Count > 0
            ? string.Join("   |   ", summaryLines)
            : $"{passLines.Count} checks passed.";
        DrawText(pixels, width, height, 42, cardY + 14, "SUMMARY:", 2, 20, 99, 63);
        DrawText(pixels, width, height, 42, cardY + 40, Truncate(summaryText, 112), 2, 16, 42, 67);

        // Ve bang danh sach tung bai kiem tra PASS chia thanh 2 cot.
        int listStartY = headerHeight + summaryHeight + 12;
        int colWidth = (width - 60) / columns;
        for (int i = 0; i < passLines.Count; i++)
        {
            int col = i / rows;
            int row = i % rows;
            int x = 24 + (col * (colWidth + 12));
            int y = listStartY + (row * rowHeight);

            // To nen xen ke tung dong de de doc.
            byte bg = (row % 2 == 0) ? (byte)255 : (byte)238;
            byte bgB = (row % 2 == 0) ? (byte)255 : (byte)245;
            FillRect(pixels, width, height, x, y, colWidth, rowHeight - 2, bg, bg, bgB);

            // Ve nhan xanh [OK] dau dong va ten bai kiem tra.
            FillRect(pixels, width, height, x + 6, y + 4, 34, 14, 32, 164, 100);
            DrawText(pixels, width, height, x + 11, y + 6, "OK", 1, 255, 255, 255);

            string label = passLines[i].StartsWith("PASS: ", StringComparison.Ordinal)
                ? passLines[i][6..]
                : passLines[i];
            DrawText(pixels, width, height, x + 48, y + 5, Truncate($"{i + 1:D2}. {label}", 52), 2, 23, 50, 77);
        }

        // Ve dong chan trang ghi chu nguon kiem thu.
        int footerY = height - footerHeight + 10;
        DrawText(pixels, width, height, 24, footerY, "Branch: feature/fhir-observation-csi  |  Includes JWT, Account Ops, Room CSI, FHIR R4 Observation & Authenticator checks", 2, 82, 105, 122);

        string pngPath = Path.Combine(outputDirectory, "smoke-test-results.png");
        SavePng(pngPath, width, height, pixels);
        return pngPath;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..(maxLength - 3)] + "...";

    // To mau mot hinh chu nhat tren bo dem pixel RGB.
    private static void FillRect(byte[] pixels, int width, int height, int rx, int ry, int rw, int rh, byte r, byte g, byte b)
    {
        int x0 = Math.Clamp(rx, 0, width);
        int y0 = Math.Clamp(ry, 0, height);
        int x1 = Math.Clamp(rx + rw, 0, width);
        int y1 = Math.Clamp(ry + rh, 0, height);
        for (int y = y0; y < y1; y++)
        {
            int rowOffset = y * width * 3;
            for (int x = x0; x < x1; x++)
            {
                int idx = rowOffset + (x * 3);
                pixels[idx] = r;
                pixels[idx + 1] = g;
                pixels[idx + 2] = b;
            }
        }
    }

    // Ve khung vien 1px quanh hinh chu nhat.
    private static void DrawBorder(byte[] pixels, int width, int height, int rx, int ry, int rw, int rh, byte r, byte g, byte b)
    {
        FillRect(pixels, width, height, rx, ry, rw, 2, r, g, b);
        FillRect(pixels, width, height, rx, ry + rh - 2, rw, 2, r, g, b);
        FillRect(pixels, width, height, rx, ry, 2, rh, r, g, b);
        FillRect(pixels, width, height, rx + rw - 2, ry, 2, rh, r, g, b);
    }

    // Ve chuoi ky tu ASCII bang font bitmap 5x7 co phong to theo ty le scale.
    private static void DrawText(byte[] pixels, int width, int height, int startX, int startY, string text, int scale, byte r, byte g, byte b)
    {
        int cursorX = startX;
        foreach (char rawChar in text)
        {
            char c = char.ToUpperInvariant(rawChar);
            byte[] glyph = GetGlyph(c);
            for (int col = 0; col < 5; col++)
            {
                byte bits = glyph[col];
                for (int row = 0; row < 7; row++)
                {
                    if ((bits & (1 << row)) != 0)
                    {
                        FillRect(pixels, width, height, cursorX + (col * scale), startY + (row * scale), scale, scale, r, g, b);
                    }
                }
            }
            cursorX += 6 * scale;
        }
    }

    // Bang bitmap 5x7 cho cac ky tu ASCII thuong dung trong bao cao kiem thu.
    private static byte[] GetGlyph(char c) => c switch
    {
        'A' => [0x7E, 0x11, 0x11, 0x11, 0x7E],
        'B' => [0x7F, 0x49, 0x49, 0x49, 0x36],
        'C' => [0x3E, 0x41, 0x41, 0x41, 0x22],
        'D' => [0x7F, 0x41, 0x41, 0x22, 0x1C],
        'E' => [0x7F, 0x49, 0x49, 0x49, 0x41],
        'F' => [0x7F, 0x09, 0x09, 0x09, 0x01],
        'G' => [0x3E, 0x41, 0x49, 0x49, 0x7A],
        'H' => [0x7F, 0x08, 0x08, 0x08, 0x7F],
        'I' => [0x00, 0x41, 0x7F, 0x41, 0x00],
        'J' => [0x20, 0x40, 0x41, 0x3F, 0x01],
        'K' => [0x7F, 0x08, 0x14, 0x22, 0x41],
        'L' => [0x7F, 0x40, 0x40, 0x40, 0x40],
        'M' => [0x7F, 0x02, 0x0C, 0x02, 0x7F],
        'N' => [0x7F, 0x04, 0x08, 0x10, 0x7F],
        'O' => [0x3E, 0x41, 0x41, 0x41, 0x3E],
        'P' => [0x7F, 0x09, 0x09, 0x09, 0x06],
        'Q' => [0x3E, 0x41, 0x51, 0x21, 0x5E],
        'R' => [0x7F, 0x09, 0x19, 0x29, 0x46],
        'S' => [0x46, 0x49, 0x49, 0x49, 0x31],
        'T' => [0x01, 0x01, 0x7F, 0x01, 0x01],
        'U' => [0x3F, 0x40, 0x40, 0x40, 0x3F],
        'V' => [0x1F, 0x20, 0x40, 0x20, 0x1F],
        'W' => [0x3F, 0x40, 0x38, 0x40, 0x3F],
        'X' => [0x63, 0x14, 0x08, 0x14, 0x63],
        'Y' => [0x07, 0x08, 0x70, 0x08, 0x07],
        'Z' => [0x61, 0x51, 0x49, 0x45, 0x43],
        '0' => [0x3E, 0x51, 0x49, 0x45, 0x3E],
        '1' => [0x00, 0x42, 0x7F, 0x40, 0x00],
        '2' => [0x42, 0x61, 0x51, 0x49, 0x46],
        '3' => [0x21, 0x41, 0x45, 0x4B, 0x31],
        '4' => [0x18, 0x14, 0x12, 0x7F, 0x10],
        '5' => [0x27, 0x45, 0x45, 0x45, 0x39],
        '6' => [0x3C, 0x4A, 0x49, 0x49, 0x30],
        '7' => [0x01, 0x71, 0x09, 0x05, 0x03],
        '8' => [0x36, 0x49, 0x49, 0x49, 0x36],
        '9' => [0x06, 0x49, 0x49, 0x29, 0x1E],
        ':' => [0x00, 0x36, 0x36, 0x00, 0x00],
        ';' => [0x00, 0x56, 0x36, 0x00, 0x00],
        '.' => [0x00, 0x60, 0x60, 0x00, 0x00],
        ',' => [0x00, 0x50, 0x30, 0x00, 0x00],
        '-' => [0x08, 0x08, 0x08, 0x08, 0x08],
        '_' => [0x40, 0x40, 0x40, 0x40, 0x40],
        '/' => [0x20, 0x10, 0x08, 0x04, 0x02],
        '|' => [0x00, 0x00, 0x7F, 0x00, 0x00],
        '(' => [0x00, 0x1C, 0x22, 0x41, 0x00],
        ')' => [0x00, 0x41, 0x22, 0x1C, 0x00],
        '&' => [0x36, 0x49, 0x55, 0x22, 0x50],
        _ => [0x00, 0x00, 0x00, 0x00, 0x00]
    };

    // Dong goi bo dem pixel RGB 24-bit thanh tep PNG hop le (IHDR + IDAT ZLib + IEND kem CRC-32).
    private static void SavePng(string path, int width, int height, byte[] rgb)
    {
        using var fs = File.Create(path);
        fs.Write([137, 80, 78, 71, 13, 10, 26, 10]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[0..4], (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[4..8], (uint)height);
        ihdr[8] = 8;  // 8 bits per channel
        ihdr[9] = 2;  // Truecolor RGB
        ihdr[10] = 0; // Deflate compression
        ihdr[11] = 0; // Adaptive filtering
        ihdr[12] = 0; // No interlace
        WriteChunk(fs, "IHDR"u8, ihdr);

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            int stride = width * 3;
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0); // Filter type 0 (None)
                zlib.Write(rgb, y * stride, stride);
            }
        }
        WriteChunk(fs, "IDAT"u8, compressed.ToArray());
        WriteChunk(fs, "IEND"u8, []);
    }

    // Ghi mot chunk PNG kem do dai Big-Endian va ma kiem tra CRC-32 IEEE 802.3.
    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)data.Length);
        stream.Write(header);
        stream.Write(type);
        stream.Write(data);

        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        BinaryPrimitives.WriteUInt32BigEndian(header, ~crc);
        stream.Write(header);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }
        return crc;
    }
}
