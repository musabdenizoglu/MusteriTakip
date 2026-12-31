using MusteriTakip.Helpers;
using MusteriTakip.Models.ViewModels;
using QuestPDF.Drawing;
using QuestPDF.Drawing.Exceptions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MusteriTakip.Services;

/// <summary>Hesap ekstresinin tek tasarımı: PDF (A4 sayfalar) ve JPG (sayfasız tek uzun resim) buradan üretilir. İçerik: StatementBuilder.</summary>
public static class StatementPdf
{
    // Programın Kurumsal Mavi teması (site.css)
    const string White = "#FFFFFF", Blue = "#0072BC", BlueSoft = "#E6F1FA", Name = "#005A96", Ink = "#2B2F36", Soft = "#4B5260", Line = "#C3CEDD", Zebra = "#F1F4F7",
        PayInk = "#1D6B41", DebtInk = "#C0392B", CreditInk = "#15803D";
    const string Font = "Noto Sans";
    const float Margin = 32;

    // JPG: nokta başına piksel en çok 4 (A4 genişliği 2380 piksel, telefonda büyütünce net). Uzun ekstrede telefonun belleği dolmasın diye
    // resim toplam 32 milyon pikselde tutulur, çözünürlük ona göre azalır.
    const double MaxScale = 4, MaxPixels = 32_000_000;

    static StatementPdf()
    {
        // Community lisansı: yıllık cirosu 1 milyon doların altındaki işletmelere ücretsiz (questpdf.com/pricing)
        QuestPDF.Settings.License = LicenseType.Community;
        // Açıklamada yazı tipinde olmayan bir işaret (emoji…) varsa ekstre hata vermesin, boş kutu basılsın
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
        // Yazı tipi programın içindedir (Assets/Fonts, OFL lisansı): sunucuda hangi yazı tiplerinin kurulu olduğu sonucu değiştirmez
        QuestPDF.Settings.UseSystemFonts = false;
        var asm = typeof(StatementPdf).Assembly;
        foreach (var res in asm.GetManifestResourceNames().Where(n => n.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)))
            using (var s = asm.GetManifestResourceStream(res)!) FontManager.RegisterFontFromStream(s);
    }

    public static byte[] Build(StatementVm m) => Create(m, pages: true).GeneratePdf();

    /// <summary>Sayfasız tek resim. Tek resme sığmayacak kadar uzunsa null.</summary>
    public static byte[]? BuildJpg(StatementVm m)
    {
        try
        {
            // Önce küçük bir çizimle boyu ölçülür, sonra o boya uygun çözünürlükte üretilir
            var probe = Create(m, pages: false).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 36 }).Take(2).ToList();
            if (probe.Count != 1) return null;
            double h = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(probe[0].AsSpan(20, 4)) * 2.0;   // PNG başlığındaki yükseklik (36 dpi → nokta)
            var scale = Math.Min(MaxScale, Math.Sqrt(MaxPixels / (PageSizes.A4.Width * h)));
            return Create(m, pages: false).GenerateImages(new ImageGenerationSettings
            {
                ImageFormat = ImageFormat.Jpeg, ImageCompressionQuality = ImageCompressionQuality.High, RasterDpi = (int)(72 * scale)
            }).Single();
        }
        catch (DocumentLayoutException) { return null; }
    }

    static Document Create(StatementVm m, bool pages)
    {
        var doc = Document.Create(d => d.Page(page =>
        {
            if (pages) page.Size(PageSizes.A4); else page.ContinuousSize(PageSizes.A4.Width);
            page.Margin(Margin);
            page.PageColor(White);
            page.DefaultTextStyle(t => t.FontFamily(Font).FontSize(9).FontColor(Ink));
            page.Content().Column(col => Body(col, m));
            if (pages)
                page.Footer().PaddingTop(6).AlignRight().DefaultTextStyle(t => t.FontSize(8).FontColor(Soft))
                    .Text(t => { t.CurrentPageNumber(); t.Span(" / "); t.TotalPages(); });
        }));
        return doc.WithMetadata(new DocumentMetadata { Title = $"Hesap Ekstresi {m.Customer.Name} {Fmt.Date(Dates.Today)}", Author = m.ShopName });
    }

    static void Body(ColumnDescriptor col, StatementVm m)
    {
        var c = m.Customer;
        col.Item().Background(Blue).PaddingVertical(12).PaddingHorizontal(14).Row(r =>
        {
            r.RelativeItem().Column(x =>
            {
                x.Item().Text("Hesap Ekstresi").FontSize(18).Bold().FontColor(White);
                x.Item().Text(m.ShopName).FontSize(10).FontColor(White);
            });
            r.ConstantItem(150).AlignRight().AlignMiddle().Column(x =>
            {
                x.Item().AlignRight().Text("Düzenlenme").FontSize(8).FontColor(White);
                x.Item().AlignRight().Text(DateTime.Now.ToString("dd.MM.yyyy HH:mm", Fmt.Tr)).FontColor(White);
            });
        });

        col.Item().PaddingTop(12).Text(c.Name).FontSize(14).Bold().FontColor(Name);
        var info = new List<string>();
        if (!string.IsNullOrWhiteSpace(c.Code)) info.Add("Müşteri kodu: " + c.Code);
        if (!string.IsNullOrWhiteSpace(c.Phone)) info.Add("Tel: " + c.Phone);
        if (info.Count > 0) col.Item().Text(string.Join("   ·   ", info)).FontColor(Soft);
        col.Item().Text(m.Selected is { } n ? $"Seçili kayıtlar ({n})"
            : m.From != null || m.To != null ? $"Dönem: {(m.From == null ? "Başlangıç" : Fmt.Date(m.From))} – {Fmt.Date(m.To ?? Dates.Today)}"
            : "Dönem: Tüm zamanlar").FontColor(Soft);

        if (m.Usd.HasBox || m.Gold.HasBox)
            col.Item().PaddingTop(12).Row(r =>
            {
                r.Spacing(12);
                if (m.Usd.HasBox) Box(r.RelativeItem(), m, m.Usd, gold: false);
                if (m.Gold.HasBox) Box(r.RelativeItem(), m, m.Gold, gold: true);
            });

        if (m.Usd.HasTable) Moves(col, m, m.Usd, gold: false);
        if (m.Gold.HasTable) Moves(col, m, m.Gold, gold: true);
        if (m.Empty) col.Item().PaddingTop(16).Border(0.75f).BorderColor(Line).Padding(12).Text("Hareket yok.");

        col.Item().PaddingTop(12).DefaultTextStyle(t => t.FontSize(8).FontColor(Soft)).Column(x =>
        {
            if (!m.Usd.ShowDebt) x.Item().Text("Sipariş fiyatları bu ekstrede gösterilmez.");
            x.Item().Text(m.GoldHidden ? "Tutarlar ABD doları ($) cinsindendir." : "Dolar hesabı ABD doları ($), altın hesabı has gram cinsindendir.");
        });
    }

    static string Amount(decimal v, bool gold) => gold ? Fmt.Gr(v) : Fmt.Usd(v);

    static void Box(IContainer box, StatementVm m, StatementAccount a, bool gold)
    {
        var rest = a.Today ?? a.Balance;
        var unit = gold ? "altın" : "dolar";
        var title = m.Selected != null ? $"Seçilenlerin farkı · {(gold ? "altın (has)" : "dolar")}{(rest < 0 ? " · fazla ödeme" : "")}"
            : rest < 0 ? $"Alacağınız · {(gold ? "altın (has)" : "dolar")}"
            : $"Kalan {unit} borcu{(gold ? " (has)" : "")}";
        if (a.Today != null) title += " · bugün";
        box.Border(1).BorderColor(Blue).Background(BlueSoft).PaddingVertical(9).PaddingHorizontal(12).Column(x =>
        {
            x.Item().Text(title).FontSize(9.5f).Bold().FontColor(Name);
            x.Item().Text(Amount(Math.Abs(rest), gold)).FontSize(20).Bold().FontColor(RestColor(rest));
            if (a.Today != null) return;
            x.Item().Text((a.Open != 0m ? $"Devreden {Amount(a.Open, gold)} + " : "") + $"Borç {Amount(a.Debt, gold)} − Ödenen {Amount(a.Pay, gold)}").FontSize(8).FontColor(Soft);
        });
    }

    /// <summary>Bir hesabın hareketleri. Başlık sığmayan her sayfada yinelenir, satır iki sayfaya bölünmez,
    /// toplam satırı son hareketle aynı sayfada kalır.</summary>
    static void Moves(ColumnDescriptor col, StatementVm m, StatementAccount a, bool gold)
    {
        col.Item().PaddingTop(16).Decoration(d =>
        {
            d.Before().Column(h =>
            {
                h.Item().PaddingBottom(4).Text(gold ? "Altın Hesabı Hareketleri (has gram)" : "Dolar Hesabı Hareketleri").FontSize(12).Bold().FontColor(Blue);
                TableRow(h.Item(), a, Blue, "Tarih", x => x.Text("Açıklama").Bold().FontColor(White), ("Borç", White), ("Ödeme", White), ("Bakiye", White), bold: true, dateColor: White);
            });
            d.Content().Column(rows =>
            {
                for (var i = 0; i < a.Rows.Count; i++)
                {
                    var r = a.Rows[i];
                    var bg = i % 2 == 1 ? Zebra : White;
                    void Draw(IContainer c) => TableRow(c, a, bg, Fmt.Date(r.Date), x => Desc(x, r),
                        (r.Debt != 0m ? Amount(r.Debt, gold) : "", Blue), (r.Pay != 0m ? Amount(r.Pay, gold) : "", PayInk), (Amount(r.Balance, gold), Ink));
                    if (i < a.Rows.Count - 1) { Draw(rows.Item().ShowEntire()); continue; }
                    rows.Item().ShowEntire().Column(last =>
                    {
                        Draw(last.Item());
                        var label = m.Selected != null ? "Seçilenlerin toplamı" : m.From != null || m.To != null ? "Dönem toplamı" : "Toplam";
                        if (a.ShowBalance || a.ShowDebt == false)
                            TableRow(last.Item(), a, BlueSoft, null, x => x.Text(label).Bold().FontColor(Name),
                                (Amount(a.Debt, gold), Blue), (Amount(a.Pay, gold), PayInk), (Amount(a.Balance, gold), RestColor(a.Balance)), bold: true);
                    });
                }
            });
        });
    }

    static void Desc(IContainer c, StatementRow r) => c.Column(x =>
    {
        var t = x.Item().Text(r.Description);
        if (r.IsCarry) t.Italic();
        foreach (var s in r.Subs) x.Item().Text(s).FontSize(7.5f).FontColor(Soft);
    });

    /// <summary>Tablonun bir satırı (başlık, hareket ve toplam ortak; sütunlar her yerde aynı hizada). date null: açıklama tarih sütununu da kaplar.</summary>
    static void TableRow(IContainer c, StatementAccount a, string bg, string? date, Action<IContainer> desc,
        (string Text, string Color) debt, (string Text, string Color) pay, (string Text, string Color) bal, bool bold = false, string dateColor = Ink)
    {
        c.BorderHorizontal(0.5f).BorderColor(Line).Background(bg).Row(r =>
        {
            void Num((string Text, string Color) v)
            {
                var t = r.ConstantItem(88).BorderRight(0.5f).BorderColor(Line).PaddingVertical(3.5f).PaddingHorizontal(5).AlignRight().Text(v.Text).FontColor(v.Color);
                if (bold) t.Bold();
            }
            if (date != null)
            {
                var t = r.ConstantItem(62).BorderVertical(0.5f).BorderColor(Line).PaddingVertical(3.5f).PaddingHorizontal(5).Text(date).FontColor(dateColor);
                if (bold) t.Bold();
                desc(r.RelativeItem().BorderRight(0.5f).BorderColor(Line).PaddingVertical(3.5f).PaddingHorizontal(5));
            }
            else desc(r.RelativeItem().BorderVertical(0.5f).BorderColor(Line).PaddingVertical(3.5f).PaddingHorizontal(5));
            if (a.ShowDebt) Num(debt);
            Num(pay);
            if (a.ShowBalance && a.ShowDebt) Num(bal);
        });
    }

    // Kalan bakiye: borç kırmızı, alacak yeşil (müşteri listesindeki bakiye gibi)
    static string RestColor(decimal v) => v > 0 ? DebtInk : v < 0 ? CreditInk : Ink;
}
