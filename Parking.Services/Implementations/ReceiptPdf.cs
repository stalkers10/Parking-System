using System.Globalization;
using System.Text;
using Parking.Data.Entities;
using Parking.Services.Extensions;
using Parking.Services.Models;

namespace Parking.Services.Implementations;

public static class ReceiptPdf
{
    public static byte[] Create(PaymentItem payment)
    {
        if (payment.Status != PaymentStatus.Succeeded || payment.ReceiptId is null || payment.IssuedAtUtc is null)
            throw new InvalidOperationException("A completed payment with a receipt is required.");

        static string PdfText(string value)
        {
            var ascii = new string(value.Select(c => c is >= ' ' and <= '~' ? c : '?').ToArray());
            return ascii.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
        }

        var lines = new[]
        {
            "Parking Reservation System",
            "Payment receipt",
            $"Receipt: {payment.ReceiptNumber}",
            $"Reservation: {payment.ReservationReference}",
            $"Amount paid: {payment.AmountXaf.ToString(CultureInfo.InvariantCulture)} XAF",
            $"Issued: {payment.IssuedAtUtc.Value.ToCameroonTime()} (Cameroon time)"
        };
        var content = new StringBuilder("BT\n/F1 16 Tf\n50 780 Td\n");
        foreach (var line in lines)
            content.Append('(').Append(PdfText(line)).Append(") Tj\n0 -28 Td\n");
        content.Append("ET\n");
        var stream = content.ToString();
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}endstream"
        };
        using var output = new MemoryStream();
        void Write(string text) => output.Write(Encoding.ASCII.GetBytes(text));
        Write("%PDF-1.4\n");
        var offsets = new List<long> { 0 };
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(output.Position);
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = output.Position;
        Write($"xref\n0 {offsets.Count}\n0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1))
            Write($"{offset.ToString("D10", CultureInfo.InvariantCulture)} 00000 n \n");
        Write($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }
}
