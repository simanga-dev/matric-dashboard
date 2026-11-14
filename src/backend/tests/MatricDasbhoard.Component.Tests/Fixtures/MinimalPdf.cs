using System.Globalization;
using System.Text;

namespace MatricDasbhoard.Component.Tests.Fixtures;

/// <summary>
/// Builds tiny, structurally valid PDF documents (with a correct cross-reference table) for rendering tests.
/// </summary>
internal static class MinimalPdf
{
    /// <summary>
    /// Builds a document with <paramref name="pageCount"/> pages of the given size in points. Each page draws a
    /// filled rectangle so the render is not blank.
    /// </summary>
    public static byte[] Create(int widthPoints = 612, int heightPoints = 792, int pageCount = 1)
    {
        const string content = "0 0 1 rg 20 20 100 100 re f";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>"
        };

        var kids = string.Join(' ', Enumerable.Range(0, pageCount).Select(i => $"{4 + i} 0 R"));
        objects.Add($"<< /Type /Pages /Kids [{kids}] /Count {pageCount} >>");
        objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        for (var i = 0; i < pageCount; i++)
        {
            objects.Add(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {widthPoints} {heightPoints}] /Contents 3 0 R /Resources << >> >>"));
        }

        var builder = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(builder.Length);
            builder.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xrefOffset = builder.Length;
        builder.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            builder.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        builder.Append(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(builder.ToString());
    }
}
