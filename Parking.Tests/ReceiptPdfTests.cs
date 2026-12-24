using System.Text;
using Parking.Data.Entities;
using Parking.Services.Implementations;
using Parking.Services.Models;

namespace Parking.Tests;

public class ReceiptPdfTests
{
    [Fact]
    public void Create_CompletedPayment_ReturnsPdf()
    {
        var payment = new PaymentItem(Guid.NewGuid(), "booking (1)", 2500, PaymentStatus.Succeeded,
            new DateTime(2026, 12, 23), Guid.Parse("ab12cd34-0000-0000-0000-000000000000"), new DateTime(2026, 12, 23, 23, 30, 0));
        var pdf = Encoding.ASCII.GetString(ReceiptPdf.Create(payment));
        Assert.StartsWith("%PDF-1.4", pdf);
        Assert.Contains("2500 XAF", pdf);
        Assert.Contains("Receipt: AB12CD34", pdf);
        Assert.Contains("24 Dec 2026, 00:30", pdf);
        Assert.Contains("booking \\(1\\)", pdf);
        Assert.Contains("%%EOF", pdf);
    }

    [Fact]
    public void Create_PendingPayment_RejectsRequest()
    {
        var payment = new PaymentItem(Guid.NewGuid(), "booking", 2500, PaymentStatus.Pending,
            DateTime.UtcNow, null, null);
        Assert.Throws<InvalidOperationException>(() => ReceiptPdf.Create(payment));
    }
}
