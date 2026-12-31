using MusteriTakip.Helpers;
using MusteriTakip.Models.ViewModels;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MusteriTakip.Services;

/// <summary>Hesap ekstresinin PDF dosyası; düzeni Views/Customers/Statement.cshtml ile aynıdır (biri değişirse diğeri de değiştirilmeli).</summary>
public static class StatementPdf
{
    static StatementPdf()
    {
        // Community lisansı: yıllık cirosu 1 milyon doların altındaki işletmelere ücretsiz (questpdf.com/pricing)
        QuestPDF.Settings.License = LicenseType.Community;
        // Açıklamada yazı tipinde olmayan bir işaret (emoji…) varsa ekstre hata vermesin, boş kutu basılsın
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
    }

    public static byte[] Build(StatementVm m)
    {
        var c = m.Customer;
        var sel = m.Sel != null;
        var (debt, pay, rest) = m.Sums();
        var now = DateTime.Now;

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(32);
            page.DefaultTextStyle(t => t.FontSize(9.5f).FontColor(Colors.Black));

            page.Content().Column(col =>
            {
                col.Item().BorderBottom(1.5f).PaddingBottom(6).Row(r =>
                {
                    r.RelativeItem().Column(x =>
                    {
                        x.Item().Text("Hesap Ekstresi").FontSize(18).Bold();
                        x.Item().Text(m.ShopName);
                    });
                    r.ConstantItem(170).AlignRight().Text("Düzenlenme: " + now.ToString("dd.MM.yyyy HH:mm", Fmt.Tr)).FontColor(Colors.Grey.Darken3);
                });

                col.Item().PaddingTop(10).Text(c.Name).FontSize(13).Bold();
                if (!string.IsNullOrWhiteSpace(c.Phone)) col.Item().Text("Tel: " + c.Phone);
                if (!string.IsNullOrWhiteSpace(c.Code)) col.Item().Text("Müşteri kodu: " + c.Code);
                if (sel) col.Item().Text($"Seçili kayıtlar ({m.Rows.Count(r => !r.IsCarry)})");
                else if (m.From != null || m.To != null)
                    col.Item().Text($"Dönem: {(m.From == null ? "Başlangıç" : Fmt.Date(m.From))} – {Fmt.Date(m.To ?? Dates.Today)}");

                col.Item().PaddingVertical(12).Border(0.75f).Row(r =>
                {
                    void Box(string label, string value, bool first = false, bool last = false)
                    {
                        var b = r.RelativeItem().Background(last ? Colors.Grey.Lighten3 : Colors.White).BorderLeft(first ? 0 : 0.75f).PaddingVertical(6).PaddingHorizontal(10);
                        b.Column(x =>
                        {
                            x.Item().Text(label).FontSize(8.5f).FontColor(Colors.Grey.Darken3);
                            x.Item().Text(value).FontSize(12).Bold();
                        });
                    }
                    Box(sel ? "Seçilenlerin borcu" : "Toplam (borç)", Fmt.Usd(debt), first: true);
                    Box("Ödenen", Fmt.Usd(pay));
                    Box(rest < 0 ? "Alacak" : sel ? "Fark" : "Kalan Bakiye", Fmt.Usd(Math.Abs(rest)), last: true);
                });

                col.Item().PaddingBottom(4).Text("Hesap Hareketleri").FontSize(12).Bold();
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(d =>
                    {
                        d.ConstantColumn(62); d.RelativeColumn(); d.ConstantColumn(84); d.ConstantColumn(84); d.ConstantColumn(90);
                    });
                    // Başlık her sayfada yinelenir
                    t.Header(h =>
                    {
                        Head(h.Cell(), "Tarih"); Head(h.Cell(), "Açıklama");
                        Head(h.Cell(), "Borç", true); Head(h.Cell(), "Ödeme", true); Head(h.Cell(), "Bakiye", true);
                    });
                    foreach (var r in m.Rows)
                    {
                        Cell(t.Cell()).Text(Fmt.Date(r.Date));
                        var desc = Cell(t.Cell()).Text(r.Description);
                        if (r.IsCarry) desc.Italic();
                        Cell(t.Cell()).AlignRight().Text(r.Debt > 0 ? Fmt.Usd(r.Debt) : "");
                        Cell(t.Cell()).AlignRight().Text(r.Pay > 0 ? Fmt.Usd(r.Pay) : "");
                        Cell(t.Cell()).AlignRight().Text(Fmt.Usd(r.Balance));
                    }
                    if (m.Rows.Count == 0) Cell(t.Cell().ColumnSpan(5)).Text("Hareket yok.");
                    // Toplam satırı tablonun sonunda bir kez (Footer her sayfada yinelenirdi)
                    Cell(t.Cell().ColumnSpan(2)).Text(sel ? "Seçilenlerin toplamı" : m.From != null ? "Dönem toplamı" : "Toplam").Bold();
                    Cell(t.Cell()).AlignRight().Text(Fmt.Usd(debt)).Bold();
                    Cell(t.Cell()).AlignRight().Text(Fmt.Usd(pay)).Bold();
                    Cell(t.Cell()).AlignRight().Text(Fmt.Usd(rest)).Bold();
                });

                if (!sel)
                    col.Item().PaddingTop(16).ShowEntire().Column(g =>
                    {
                        g.Item().PaddingBottom(4).Text("Altın Hesabı (Tüm Zamanlar)").FontSize(12).Bold();
                        g.Item().Table(t =>
                        {
                            t.ColumnsDefinition(d => { d.RelativeColumn(); d.RelativeColumn(); d.RelativeColumn(); });
                            Head(t.Cell(), "Toplam Altın", true); Head(t.Cell(), "Alınan Altın", true); Head(t.Cell(), "Kalan Altın Bakiyesi", true);
                            Cell(t.Cell()).AlignRight().Text(Fmt.Gr(m.Totals.GoldTotal));
                            Cell(t.Cell()).AlignRight().Text(Fmt.Gr(m.Totals.GoldPaid));
                            Cell(t.Cell()).AlignRight().Text(Fmt.Gr(m.Totals.GoldRest));
                        });
                    });

                col.Item().PaddingTop(12).Text("Tutarlar ABD doları ($) cinsindendir.").FontSize(8.5f).FontColor(Colors.Grey.Darken2);
            });

            page.Footer().AlignRight().DefaultTextStyle(t => t.FontSize(8).FontColor(Colors.Grey.Darken1))
                .Text(t => { t.CurrentPageNumber(); t.Span(" / "); t.TotalPages(); });
        }))
        .WithMetadata(new DocumentMetadata { Title = $"Hesap Ekstresi {c.Name} {Fmt.Date(Dates.Today)}", Author = m.ShopName })
        .GeneratePdf();
    }

    static IContainer Cell(IContainer c) => c.Border(0.5f).BorderColor(Colors.Grey.Medium).PaddingVertical(3.5f).PaddingHorizontal(5);

    static void Head(IContainer c, string text, bool right = false)
    {
        var x = Cell(c.Background(Colors.Grey.Lighten3));
        (right ? x.AlignRight() : x).Text(text).Bold();
    }
}
