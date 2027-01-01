using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Models;

namespace MusteriTakip.Services;

public class ImportResult
{
    public int Customers { get; set; }
    public int Records { get; set; }
    public int Payments { get; set; }
    public int Expenses { get; set; }
    public int Users { get; set; }
    public int Images { get; set; }
}

/// <summary>
/// HTML sürümünün yedek dosyasıyla (app: "musteri-takip", version: 1) uyumlu içe/dışa aktarma.
/// Böylece tarayıcıdaki mevcut kayıtlarınızı "Yedek Al" ile indirip bu uygulamaya yükleyebilirsiniz.
/// </summary>
public class BackupService
{
    private readonly AppDbContext _db;
    private readonly ImageService _img;
    private readonly IPasswordHasher<AppUser> _hasher = new PasswordHasher<AppUser>();

    private readonly OrderFileService _files;
    private readonly OrderPhotoService _photos;
    private readonly StatementArchiveService _stmts;
    /// <summary>Tümüyle geri yüklemede klasörde kalan orijinal fotoğraflar kopyalanmadan yeni kayıtlara bağlanır.</summary>
    private bool _relinkOriginals;
    private readonly HashSet<string> _linkedOriginals = new(StringComparer.OrdinalIgnoreCase);

    public BackupService(AppDbContext db, ImageService img, OrderFileService files, OrderPhotoService photos, StatementArchiveService stmts) { _db = db; _img = img; _files = files; _photos = photos; _stmts = stmts; }

    /// <summary>İçe aktarmada okunan sipariş dosyaları: sipariş kaydedilip yeni kimliği belli olunca
    /// (RestoreFilesAsync) dosyalar diskteki yerlerinden yeni siparişe bağlanır / kopyalanır ve kayıtları eklenir.
    /// Dosya içerikleri yedeğe yazılmaz; App_Data/SiparisDosyalari klasörü ayrıca saklanmalıdır.</summary>
    private readonly List<(OrderRecord rec, int srcRid, List<OrderFile> files)> _pendingFiles = new();

    private readonly HashSet<string> _pendingTokens = new();

    /// <summary>Yedekteki filigranlı fotoğrafı müşteri klasörüne yazar; orijinali klasörde duruyorsa siparişe bağlar.</summary>
    private async Task SavePhotoAsync(OrderRecord rec, Customer cust, string image, string? original, string? thumb)
    {
        if (!_photos.OriginalExists(original)) { await _photos.SaveAsync(rec, cust, image, thumbDataUrl: thumb); return; }
        if (_relinkOriginals && _linkedOriginals.Add(original!)) { await _photos.SaveAsync(rec, cust, image, linkOriginal: original, thumbDataUrl: thumb); return; }
        // Orijinal programdaki başka bir kayda ait: paylaşılmaz, kopyalanır
        await using var s = _photos.OpenOriginal(original);
        await _photos.SaveAsync(rec, cust, image, s, original, thumbDataUrl: thumb);
    }

    private async Task RestoreFilesAsync()
    {
        if (_pendingFiles.Count == 0) return;
        var linked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rec, srcRid, files) in _pendingFiles)
        {
            if (rec.Id == 0) continue;
            foreach (var f in files)
            {
                await _files.RestoreAsync(f, srcRid, rec.Id, linked);
                _db.OrderFiles.Add(f);
            }
        }
        _pendingFiles.Clear();
        await _db.SaveChangesAsync();
    }

    // ======================= İÇE AKTARMA =======================

    public async Task<ImportResult> ImportHtmlBackupAsync(Stream json, bool replaceAll)
    {
        using var doc = await JsonDocument.ParseAsync(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("customers", out var custs) || custs.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Bu dosya bir Müşteri Takip yedeği değil (customers listesi yok).");

        var res = new ImportResult();
        await using var tx = await _db.Database.BeginTransactionAsync();

        if (replaceAll)
        {
            var oldPaths = await _db.Customers.IgnoreQueryFilters().Select(c => c.ImagePath).ToListAsync();
            var oldPhotos = await _db.OrderRecords.IgnoreQueryFilters().Where(r => r.ImagePath != null).Select(r => new PhotoRef(r.ImagePath, r.PhotoFile, r.PhotoOriginal)).ToListAsync();
            _db.OrderExpenses.RemoveRange(await _db.OrderExpenses.ToListAsync());
            _db.OrderRecords.RemoveRange(await _db.OrderRecords.IgnoreQueryFilters().ToListAsync());
            _db.Payments.RemoveRange(await _db.Payments.IgnoreQueryFilters().ToListAsync());
            _db.Customers.RemoveRange(await _db.Customers.IgnoreQueryFilters().ToListAsync());
            _db.Expenses.RemoveRange(await _db.Expenses.IgnoreQueryFilters().ToListAsync());
            await _db.SaveChangesAsync();
            foreach (var p in oldPaths) _img.Delete(p);
            // Orijinal fotoğraflar yedekte yoktur: silinmez, aşağıda yedekteki siparişlere yeniden bağlanır
            foreach (var p in oldPhotos) _photos.Delete(p, keepOriginal: true);
            _relinkOriginals = true;
        }

        // ---- Yıl sonu raporları: tümüyle geri yüklemede yedektekiler gelir (eski yedekte yoksa rapor kayıtlardan hesaplanır) ----
        if (replaceAll)
        {
            _db.YearReports.RemoveRange(await _db.YearReports.ToListAsync());
            await _db.SaveChangesAsync();
            if (root.TryGetProperty("settings", out var yst) && yst.ValueKind == JsonValueKind.Object
                && yst.TryGetProperty("yearReports", out var yrs) && yrs.ValueKind == JsonValueKind.Array)
                foreach (var g in yrs.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object
                             && x.TryGetProperty("year", out var yv) && yv.ValueKind == JsonValueKind.Number && yv.TryGetInt32(out _)
                             && !string.IsNullOrEmpty(Str(x, "json"))).GroupBy(x => x.GetProperty("year").GetInt32()))
                {
                    var x = g.First();
                    _db.YearReports.Add(new YearReport
                    {
                        Year = g.Key, Json = Str(x, "json")!,
                        CreatedAt = x.TryGetProperty("createdAt", out var ca) && ca.ValueKind == JsonValueKind.String && ca.TryGetDateTime(out var cad) ? cad : DateTime.UtcNow
                    });
                }
        }

        // ---- Ayarlar ve gider etiketleri ----
        var settings = await _db.Settings.FirstOrDefaultAsync(x => x.Id == 1);
        if (settings == null) { settings = new AppSetting { Id = 1, WatermarkBrand = "ARTE DESIGN" }; _db.Settings.Add(settings); }
        var tags = await _db.ExpenseTags.ToListAsync();
        if (root.TryGetProperty("settings", out var st) && st.ValueKind == JsonValueKind.Object)
        {
            settings.MumGrFiyat = Dec(st, "mumGrFiyat") ?? settings.MumGrFiyat;
            settings.GumusGrFiyat = Dec(st, "gumusGrFiyat") ?? settings.GumusGrFiyat;
            settings.AltinGrFiyat = Dec(st, "altinGrFiyat") ?? settings.AltinGrFiyat;
            settings.AltinFirePayi = Dec(st, "altinFirePayi") ?? settings.AltinFirePayi;
            var shop = Str(st, "shopName");
            if (!string.IsNullOrWhiteSpace(shop)) settings.ShopName = Cut(shop, 60);
            // Yıl sonu devri: tümüyle geri yüklemede yedekteki kapanmış yıl da geri gelir (eski yedeklerde yoksa değişmez)
            if (replaceAll && st.TryGetProperty("closedYear", out var cyEl))
                settings.ClosedYear = cyEl.ValueKind == JsonValueKind.Number && cyEl.TryGetInt32(out var cyv) && cyv > 1900 ? cyv : null;
            if (st.TryGetProperty("expTags", out var et) && et.ValueKind == JsonValueKind.Array)
                foreach (var t in et.EnumerateArray())
                    EnsureTag(tags, t.ValueKind == JsonValueKind.String ? t.GetString() : null);
        }

        // ---- Kullanıcılar (HTML'de { "kullanıcı": "şifre" }) ----
        if (root.TryGetProperty("users", out var us) && us.ValueKind == JsonValueKind.Object)
        {
            var existing = (await _db.Users.Select(u => u.UserName).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var u in us.EnumerateObject())
            {
                var uname = Cut(u.Name.Trim(), 60)!;
                // Aynı ad yedekte iki kez (ör. "Ali" / "ali") geçse de benzersiz indeks bozulmasın
                if (uname == "" || u.Value.ValueKind != JsonValueKind.String || !existing.Add(uname)) continue;
                var user = new AppUser { UserName = uname, DisplayName = Cut(u.Name.Trim(), 80), CreatedAt = DateTime.UtcNow };
                user.PasswordHash = _hasher.HashPassword(user, u.Value.GetString() ?? "");
                _db.Users.Add(user);
                res.Users++;
            }
        }
        await _db.SaveChangesAsync();

        // ---- Müşteriler, siparişler, ödemeler ----
        var stmtActions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in custs.EnumerateArray())
        {
            var name = Fmt.Upper(Str(c, "name"));
            if (name == "") continue;
            var cust = new Customer
            {
                Name = Cut(name, 120),
                Phone = Cut(Str(c, "phone"), 40),
                Email = Cut(Str(c, "email"), 120),
                Code = Cut(CodeService.LettersOnly(Str(c, "code")), 3) is { Length: >= 2 } cc ? cc : null,
                Note = Cut(Str(c, "note"), 2000),
                LegacyId = Cut(Str(c, "id"), 40),
                CreatedAt = FromLegacyId(Str(c, "id")) ?? DateTime.UtcNow,
                LastModelNo = Dec(c, "lastModelNo") is > 0 and var lmn ? (int)lmn : null
            };
            // Müşteri girişi ayarları (eski yedeklerde yoksa varsayılanlar kalır). Şifre yedekte yoktur:
            // müşteri ilk girişte 1234 ile girip yeni şifre oluşturur.
            if (c.TryGetProperty("portal", out var po) && po.ValueKind == JsonValueKind.Object)
            {
                cust.PortalEnabled = BoolOr(po, "enabled", false);
                cust.PortalRecordsBasic = BoolOr(po, "recordsBasic", false);
                cust.PortalRecords = BoolOr(po, "records", true) && !cust.PortalRecordsBasic;
                cust.PortalMovements = BoolOr(po, "movements", true);
                cust.PortalStatement = BoolOr(po, "statement", true);
                cust.PortalLimitUsd = Dec(po, "limitUsd") is > 0 and var lu ? Math.Round(lu, 2) : null;
                cust.PortalLimitGold = Dec(po, "limitGold") is > 0 and var lg ? Math.Round(lg, 3) : null;
                cust.PortalUserName = Cut(Str(po, "userName"), 60);
                cust.PortalPrices = BoolOr(po, "prices", true);
                cust.PortalGold = BoolOr(po, "gold", true);
                cust.PortalDownload = BoolOr(po, "download", true);
                cust.PortalMail = BoolOr(po, "mail", true);
                // Eski yedeklerde yok: bakiye kutuları eskiden sipariş geçmişi ya da ödemelerle birlikte görünürdü
                cust.PortalBalance = BoolOr(po, "balance", cust.PortalOrders || cust.PortalMovements);
                cust.PortalNoZoom = BoolOr(po, "noZoom", false);
                cust.PortalFiles = BoolOr(po, "files", true);
                cust.PortalNotifyFiles = BoolOr(po, "notifyFiles", false);
            }
            var cimg = Str(c, "image");
            if (!string.IsNullOrEmpty(cimg)) { cust.ImagePath = await _img.SaveDataUrlAsync(cimg, "customers"); if (cust.ImagePath != null) res.Images++; }

            if (c.TryGetProperty("records", out var recs) && recs.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in recs.EnumerateArray())
                {
                    var rec = await ParseRecordAsync(r, cust);
                    if (rec.ImagePath != null) res.Images++;
                    cust.Records.Add(rec);
                    res.Records++;
                }
            }

            // Yıllı model numarası sayaçları: { "2027": 12 }. Eski yedeklerde yoktur; o zaman kayıtlardaki kodlardan hesaplanır
            if (c.TryGetProperty("modelNos", out var mns) && mns.ValueKind == JsonValueKind.Object)
                foreach (var x in mns.EnumerateObject())
                    if (int.TryParse(x.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var my) && my >= CodeService.YearlyFrom
                        && x.Value.ValueKind == JsonValueKind.Number && x.Value.TryGetInt32(out var mn) && mn > 0)
                        CodeService.RaiseCounter(cust, my, mn);
            CodeService.RaiseCounters(cust, cust.Records.Select(r => r.Code));

            if (c.TryGetProperty("payments", out var pays) && pays.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in pays.EnumerateArray())
                {
                    cust.Payments.Add(ParsePayment(p));
                    res.Payments++;
                }
            }

            // Ekstre arşivi: dosyalar klasörde durur, yedekte yalnız hangi işlemle kaydedildikleri vardır
            if (c.TryGetProperty("statements", out var sts) && sts.ValueKind == JsonValueKind.Array)
                foreach (var x in sts.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.Object && Str(x, "file") is { Length: > 0 } sf) stmtActions[sf] = Str(x, "actions") ?? "";

            _db.Customers.Add(cust);
            res.Customers++;
        }
        await _db.SaveChangesAsync();
        await RestoreFilesAsync();

        // ---- Giderler ----
        if (root.TryGetProperty("expenses", out var exps) && exps.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in exps.EnumerateArray())
            {
                _db.Expenses.Add(ParseExpense(e, tags));
                res.Expenses++;
            }
        }
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        foreach (var id in _db.Customers.Local.Select(c => c.Id).ToList())
        {
            await _photos.SyncCustomerAsync(id);
            await _files.SyncCustomerAsync(id);
            await _stmts.RelinkAsync(id, stmtActions);
        }
        return res;
    }

    async Task<OrderRecord> ParseRecordAsync(JsonElement r, Customer cust)
    {
        var rec = new OrderRecord
        {
            Code = Cut(Str(r, "code"), 24),
            Model = Cut(Str(r, "model") is { Length: > 0 } m ? m : "—", 160),
            Kind = ParseKind(Str(r, "kind")),
            Date = ParseDate(Str(r, "date")),
            Price = Dec(r, "price"),
            IsDebt = Bool(r, "debt"),
            IsOpening = Bool(r, "opening"),
            MumGram = Dec(r, "mumGram"),
            MumIscilik = Dec(r, "mumIscilik"),
            GumusGram = Dec(r, "gumusGram"),
            GumusUsd = Dec(r, "gumusUsd"),
            AltinGram = Dec(r, "altinGram"),
            AltinMilyem = Dec(r, "altinMilyem"),
            AltinSatisMilyem = Dec(r, "altinSatisMilyem"),
            AltinIscilikMilyem = Dec(r, "altinIscilikMilyem"),
            AltinCikis = Dec(r, "altinCikis"),
            AltinIscilik = Dec(r, "altinIscilik"),
            Cizim = Dec(r, "cizim"),
            Note = Cut(Str(r, "note"), 2000),
            EditNote = Cut(Str(r, "editNote"), 2000),
            ArchDevirYear = (int?)Dec(r, "archDevir"),
            LegacyId = Cut(Str(r, "id"), 40),
            CreatedAt = FromMs(Dec(r, "createdAt")) ?? FromLegacyId(Str(r, "id")) ?? DateTime.UtcNow,
            EditedAt = FromMs(Dec(r, "editedAt")),
            UpdatedAt = FromMs(Dec(r, "updatedAt"))
        };
        if (r.TryGetProperty("calc", out var calc) && calc.ValueKind == JsonValueKind.Object)
        {
            rec.SnapMumGrFiyat = Dec(calc, "mumGrFiyat");
            rec.SnapGumusGrFiyat = Dec(calc, "gumusGrFiyat");
            rec.SnapAltinGrFiyat = Dec(calc, "altinGrFiyat");
            rec.SnapUsdTry = Dec(calc, "usdTry");
            rec.SnapGramAltinTl = Dec(calc, "gramAltinTl");
            var t = Str(calc, "tarih");
            if (!string.IsNullOrEmpty(t)) rec.SnapDate = ParseDate(t);
        }
        if (r.TryGetProperty("expenses", out var exs) && exs.ValueKind == JsonValueKind.Array)
            foreach (var e in exs.EnumerateArray())
                rec.Expenses.Add(new OrderExpense { Description = Cut(Str(e, "desc"), 160) ?? "", Amount = Dec(e, "amount") ?? 0m });
        var rimg = Str(r, "image");
        if (!string.IsNullOrEmpty(rimg)) await SavePhotoAsync(rec, cust, rimg, Str(r, "photoOriginal"), Str(r, "imageThumb"));
        // Harici linkler; eski yedeklerde sipariş başına tek link vardır (downloadUrl)
        void AddLink(string? url, string? name, DateTime? at)
        {
            if (Controllers.OrdersController.CleanUrl(url) is { } u) rec.Links.Add(new OrderLink { Url = u, Name = Cut(name, 260), CreatedAt = at ?? rec.CreatedAt });
        }
        if (r.TryGetProperty("links", out var lks) && lks.ValueKind == JsonValueKind.Array)
            foreach (var l in lks.EnumerateArray()) AddLink(Str(l, "url"), Str(l, "name"), FromMs(Dec(l, "at")));
        else AddLink(Str(r, "downloadUrl"), Str(r, "downloadName"), null);
        // Sipariş dosyaları (yalnız bilgileri; içerik diskteki eski klasörden kopyalanır)
        if (r.TryGetProperty("files", out var fls) && fls.ValueKind == JsonValueKind.Array && Dec(r, "rid") is { } srcRid)
        {
            var list = new List<OrderFile>();
            foreach (var f in fls.EnumerateArray())
            {
                var fname = Cut(Str(f, "name"), 260);
                var stored = Cut(Str(f, "stored"), 260);
                if (string.IsNullOrEmpty(fname) || string.IsNullOrEmpty(stored)) continue;
                list.Add(new OrderFile
                {
                    FileName = fname,
                    StoredName = stored,   // yalnız dosya adı ya da "MSB-AD_3B/..." yolu; RestoreAsync denetler
                    Size = (long)(Dec(f, "size") ?? 0),
                    Is3D = OrderFileService.Is3D(fname),
                    CreatedAt = FromMs(Dec(f, "at")) ?? DateTime.UtcNow,
                    CustomerSeenAt = FromMs(Dec(f, "seen"))
                });
            }
            if (list.Count > 0) _pendingFiles.Add((rec, (int)srcRid, list));
        }
        // Siparişe özel link: aynı anahtar başka kayıtta yoksa geri gelir (eski link çalışmaya devam eder)
        if (r.TryGetProperty("share", out var sh) && sh.ValueKind == JsonValueKind.Object)
        {
            rec.SharePrice = Bool(sh, "price");
            rec.ShareDownload = BoolOr(sh, "download", true);
            var tok = Cut(Str(sh, "token"), 32);
            if (!string.IsNullOrEmpty(tok) && !await _db.OrderRecords.IgnoreQueryFilters().AnyAsync(x => x.ShareToken == tok)
                && !_pendingTokens.Contains(tok))
            {
                rec.ShareToken = tok; rec.ShareCreatedAt = FromMs(Dec(sh, "createdAt")) ?? DateTime.UtcNow;
                rec.ShareDays = (int?)Dec(sh, "days"); rec.ShareExpiresAt = FromMs(Dec(sh, "expiresAt"));
                _pendingTokens.Add(tok);
            }
        }
        return rec;
    }

    static Payment ParsePayment(JsonElement p)
    {
        var pt = Str(p, "payType");
        var pay = new Payment
        {
            Date = ParseDate(Str(p, "date")),
            Amount = Dec(p, "amount") ?? 0m,
            Kind = ParseKind(Str(p, "kind")) ?? (pt is "usd" or "tl" or "eur" && !(Dec(p, "goldEq") > 0) && p.TryGetProperty("kind", out _) ? null : IslemTuru.Altin),
            PayType = pt switch { "gr" => OdemeTuru.Gram, "hurda" => OdemeTuru.Gram, "tl" => OdemeTuru.Tl, "usd" => OdemeTuru.Usd, "eur" => OdemeTuru.Eur, _ => OdemeTuru.Yok },
            // Havale ödeme şekli kullanılmıyor: yedekte havale olarak gelen ödeme Nakit sayılır
            Method = Cut(Str(p, "method") is { Length: > 0 } me && !me.Contains("Havale", StringComparison.OrdinalIgnoreCase) ? me : "Nakit", 40)!,
            Gram = Dec(p, "gram"),
            GoldPrice = Dec(p, "goldPrice"),
            Tl = Dec(p, "tl"),
            Rate = Dec(p, "rate"),
            Eur = Dec(p, "eur"),
            EurRate = Dec(p, "eurRate"),
            HurdaGr = Dec(p, "hurdaGr"),
            HurdaMil = Dec(p, "hurdaMil"),
            HurdaHas = Dec(p, "hurdaHas"),
            GoldEq = Dec(p, "goldEq"),
            GoldEqPrice = Dec(p, "goldEqPrice"),
            Note = Cut(Str(p, "note"), 1000),
            ArchDevirYear = (int?)Dec(p, "archDevir"),
            LegacyId = Cut(Str(p, "id"), 40),
            CreatedAt = FromMs(Dec(p, "createdAt")) ?? FromLegacyId(Str(p, "id")) ?? DateTime.UtcNow
        };
        if (pt == "hurda") pay.Method = "Hurda altın";
        return pay;
    }

    Expense ParseExpense(JsonElement e, List<ExpenseTag> tags)
    {
        var tag = EnsureTag(tags, Str(e, "tag"));
        return new Expense
        {
            Tag = tag,
            TagName = tag?.Name,
            Name = Cut(Str(e, "name"), 160),
            Note = Cut(Str(e, "note"), 500),
            Amount = Dec(e, "amount") ?? 0m,
            Rate = Dec(e, "rate"),
            Date = ParseDate(Str(e, "date")),
            LegacyId = Cut(Str(e, "id"), 40),
            CreatedAt = FromMs(Dec(e, "createdAt")) ?? FromLegacyId(Str(e, "id")) ?? DateTime.UtcNow
        };
    }

    // ======================= YIL ARŞİVİ =======================

    static string RecKey(OrderRecord r) => r.LegacyId ?? "r_" + r.Id;
    static string PayKey(Payment p) => p.LegacyId ?? "p_" + new DateTimeOffset(DateTime.SpecifyKind(p.CreatedAt, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
    static string ExpKey(Expense e) => e.LegacyId ?? "e_" + e.Id;
    static string CustKey(Customer c) => c.LegacyId ?? "c_" + c.Id;

    /// <summary>Arşivlenebilecek yıllar: içinde (eski devir kaydı olmayan) sipariş/ödeme ya da gider bulunan, bu yıl dahil yıllar.
    /// Arşivleme kayıt silmediği için bu yıl da arşivlenebilir (o ana kadarki kayıtların yedeği).</summary>
    public async Task<List<int>> ArchiveYearsAsync()
    {
        var cy = Dates.Today.Year;
        var ys = new HashSet<int>();
        ys.UnionWith(await _db.OrderRecords.Where(r => r.ArchDevirYear == null && r.Date.Year <= cy).Select(r => r.Date.Year).Distinct().ToListAsync());
        ys.UnionWith(await _db.Payments.Where(p => p.ArchDevirYear == null && p.Date.Year <= cy).Select(p => p.Date.Year).Distinct().ToListAsync());
        ys.UnionWith(await _db.Expenses.Where(e => e.Date.Year <= cy).Select(e => e.Date.Year).Distinct().ToListAsync());
        return ys.OrderByDescending(y => y).ToList();
    }

    /// <summary>Arşivlenecek kayıt sayıları (onay mesajı için).</summary>
    public async Task<(int recs, int pays, int exps)> ArchiveCountsAsync(int year) =>
        (await _db.OrderRecords.CountAsync(r => r.ArchDevirYear == null && r.Date.Year == year),
         await _db.Payments.CountAsync(p => p.ArchDevirYear == null && p.Date.Year == year),
         await _db.Expenses.CountAsync(e => e.Date.Year == year));

    /// <summary>
    /// HTML: archBtn — yılın siparişleri, ödemeleri ve giderleri bir arşiv dosyasına yazılır ve sunucudaki arşiv klasörüne kaydedilir.
    /// Hiçbir kayıt silinmez (yıl sonu devri tabloları ayrıca sıfırlar). Müşteri şifresi, giriş bilgileri ve izinleri arşive yazılmaz.
    /// </summary>
    public async Task<(byte[] json, int recs, int pays, int exps, string path)> ArchiveYearAsync(int year, string saveDir)
    {
        var customers = await _db.Customers
            .Include(c => c.Records.Where(r => r.ArchDevirYear == null && r.Date.Year == year)).ThenInclude(r => r.Expenses)
            .Include(c => c.Payments.Where(p => p.ArchDevirYear == null && p.Date.Year == year))
            .AsSplitQuery().AsNoTracking().ToListAsync();
        var expenses = await _db.Expenses.Where(e => e.Date.Year == year).ToListAsync();

        var outCustomers = new List<object>();
        int nR = 0, nP = 0;
        foreach (var c in customers.Where(c => c.Records.Count > 0 || c.Payments.Count > 0))
        {
            var recs = new List<object>();
            foreach (var r in c.Records) recs.Add(await RecordJsonAsync(r, true));
            outCustomers.Add(new Dictionary<string, object?>
            {
                ["id"] = CustKey(c), ["name"] = c.Name, ["phone"] = c.Phone ?? "", ["image"] = null,
                ["records"] = recs, ["payments"] = c.Payments.Select(PaymentJson).ToList()
            });
            nR += c.Records.Count; nP += c.Payments.Count;
        }
        var data = new Dictionary<string, object?>
        {
            ["app"] = "musteri-takip", ["version"] = 1, ["archive"] = year.ToString(CultureInfo.InvariantCulture),
            ["exportedAt"] = DateTime.UtcNow.ToString("o"),
            ["customers"] = outCustomers,
            ["expenses"] = expenses.Select(ExpenseJson).ToList()
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data);

        // Sunucudaki arşiv klasörüne kaydedilir (program yerelde çalışıyorsa bu bilgisayarda, sunucudaysa sunucuda)
        var path = await SaveToDirAsync(saveDir, $"musteri-takip-arsiv-{year}_{DateTime.Now:yyyyMMdd-HHmmss}.json", bytes);
        return (bytes, nR, nP, expenses.Count, path);
    }

    /// <summary>Dosyayı klasöre yazar (klasör yoksa oluşturur), tam yolunu döndürür.</summary>
    public static async Task<string> SaveToDirAsync(string dir, string fileName, byte[] bytes)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        await File.WriteAllBytesAsync(path, bytes);
        return path;
    }

    /// <summary>Dosyanın yıl arşivi olup olmadığını ve yılını döndürür (geçersizse null).</summary>
    public static string? ArchiveYearOf(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && Str(root, "app") == "musteri-takip" && root.TryGetProperty("customers", out var c) && c.ValueKind == JsonValueKind.Array
            ? Str(root, "archive") is { Length: > 0 } y ? y : null : null;

    /// <summary>HTML: mergeArchive — arşivdeki kayıtlar mevcutların yanına eklenir, o yılın devir kayıtları kaldırılır; hiçbir şey silinmez.</summary>
    public async Task<(int recs, int pays, int exps, string year)> MergeArchiveAsync(Stream json)
    {
        using var doc = await JsonDocument.ParseAsync(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        var root = doc.RootElement;
        var ys = ArchiveYearOf(root) ?? throw new InvalidDataException("Bu dosya bir Müşteri Takip arşivi değil. Yıl arşivi olarak kaydedilmiş dosyayı seçin.");
        int.TryParse(ys, NumberStyles.Integer, CultureInfo.InvariantCulture, out var year);

        await using var tx = await _db.Database.BeginTransactionAsync();
        var all = await _db.Customers.IgnoreQueryFilters().Include(c => c.Records).Include(c => c.Payments).Include(c => c.ModelCounters).AsSplitQuery().ToListAsync();
        var tags = await _db.ExpenseTags.ToListAsync();
        int nR = 0, nP = 0, nE = 0;
        foreach (var ac in root.GetProperty("customers").EnumerateArray())
        {
            var id = Str(ac, "id");
            var name = Fmt.Upper(Str(ac, "name"));
            var c = all.FirstOrDefault(x => id != null && CustKey(x) == id && x.DeletedAt == null)
                    ?? all.FirstOrDefault(x => x.Name == name && x.DeletedAt == null);
            if (c == null)
            {
                if (name == "") continue;
                c = new Customer { Name = Cut(name, 120)!, Phone = Cut(Str(ac, "phone"), 40), LegacyId = Cut(id, 40), CreatedAt = FromLegacyId(id) ?? DateTime.UtcNow };
                _db.Customers.Add(c); all.Add(c);
            }
            // O yılın devir kayıtları kaldırılır (arşivdeki asıl kayıtlar geri geliyor)
            foreach (var r in c.Records.Where(r => r.ArchDevirYear == year).ToList()) { _db.OrderRecords.Remove(r); c.Records.Remove(r); }
            foreach (var p in c.Payments.Where(p => p.ArchDevirYear == year).ToList()) { _db.Payments.Remove(p); c.Payments.Remove(p); }
            var rk = c.Records.Select(RecKey).ToHashSet();
            var pk = c.Payments.Select(PayKey).ToHashSet();
            if (ac.TryGetProperty("records", out var recs) && recs.ValueKind == JsonValueKind.Array)
                foreach (var r in recs.EnumerateArray())
                {
                    if (Str(r, "id") is { } rid && !rk.Add(rid)) continue;
                    c.Records.Add(await ParseRecordAsync(r, c)); nR++;
                }
            CodeService.RaiseCounters(c, c.Records.Select(r => r.Code));   // geri gelen numaralar da tekrar verilmesin
            if (ac.TryGetProperty("payments", out var pays) && pays.ValueKind == JsonValueKind.Array)
                foreach (var p in pays.EnumerateArray())
                {
                    if (Str(p, "id") is { } pid && !pk.Add(pid)) continue;
                    c.Payments.Add(ParsePayment(p)); nP++;
                }
        }
        if (root.TryGetProperty("expenses", out var exps) && exps.ValueKind == JsonValueKind.Array)
        {
            var ek = (await _db.Expenses.IgnoreQueryFilters().ToListAsync()).Select(ExpKey).ToHashSet();
            foreach (var e in exps.EnumerateArray())
            {
                if (Str(e, "id") is { } eid && !ek.Add(eid)) continue;
                _db.Expenses.Add(ParseExpense(e, tags)); nE++;
            }
        }
        await _db.SaveChangesAsync();
        await RestoreFilesAsync();
        await tx.CommitAsync();
        foreach (var id in all.Select(c => c.Id).ToList()) await _files.SyncCustomerAsync(id);
        return (nR, nP, nE, ys);
    }

    ExpenseTag? EnsureTag(List<ExpenseTag> tags, string? name)
    {
        name = Cut((name ?? "").Trim(), 60)!.TrimEnd();
        if (name == "") return null;
        // SQL Server harmanlaması "Kira" ile "KİRA"yı aynı sayar; uygulama kültürü invariant olduğu için
        // karşılaştırmayı Türkçe büyük harfe çevirip (İ/I farkını da yok sayarak) yapıyoruz.
        var key = TagKey(name);
        var t = tags.FirstOrDefault(x => TagKey(x.Name) == key);
        if (t != null) return t;
        t = new ExpenseTag { Name = Cut(name, 60)!, SortOrder = tags.Count + 1 };
        tags.Add(t);
        _db.ExpenseTags.Add(t);
        return t;
    }

    static readonly CultureInfo TrCulture = CultureInfo.GetCultureInfo("tr-TR");
    static string TagKey(string s) => s.Trim().ToUpper(TrCulture).Replace('İ', 'I');

    // ======================= DIŞA AKTARMA =======================

    /// <summary>HTML sürümünün de açabileceği biçimde tam yedek (resimler data URL olarak gömülür).</summary>
    /// <param name="includePortal">false: müşteri giriş bilgileri, izinleri ve bakiye limitleri yazılmaz (yıl sonu devri yedeği).
    /// Şifre hiçbir yedeğe yazılmaz.</param>
    public async Task<byte[]> ExportAsync(bool includeImages, bool includePortal = true)
    {
        var customers = await _db.Customers
            .Include(c => c.Records).ThenInclude(r => r.Expenses)
            .Include(c => c.Records).ThenInclude(r => r.Files)
            .Include(c => c.Records).ThenInclude(r => r.Links)
            .Include(c => c.Payments)
            .Include(c => c.ModelCounters)
            .AsSplitQuery().AsNoTracking().ToListAsync();
        var expenses = await _db.Expenses.AsNoTracking().ToListAsync();
        var settings = await _db.Settings.AsNoTracking().FirstOrDefaultAsync() ?? new AppSetting();
        var tags = await _db.ExpenseTags.AsNoTracking().OrderBy(t => t.SortOrder).Select(t => t.Name).ToListAsync();

        var stmts = (await _db.StatementArchives.AsNoTracking().ToListAsync()).ToLookup(x => x.CustomerId);
        var outCustomers = new List<object>();
        foreach (var c in customers)
        {
            var recs = new List<object>();
            foreach (var r in c.Records.OrderByDescending(r => r.Date))
                recs.Add(await RecordJsonAsync(r, includeImages));
            var pays = c.Payments.OrderByDescending(p => p.Date).Select(PaymentJson).ToList();
            outCustomers.Add(new Dictionary<string, object?>
            {
                ["id"] = CustKey(c),
                ["name"] = c.Name,
                ["phone"] = c.Phone ?? "",
                ["email"] = c.Email ?? "",
                ["code"] = c.Code,
                ["lastModelNo"] = c.LastModelNo,
                ["modelNos"] = c.ModelCounters.OrderBy(x => x.Year).ToDictionary(x => x.Year.ToString(CultureInfo.InvariantCulture), x => x.LastNo),
                ["note"] = c.Note,
                ["statements"] = stmts[c.Id].Select(x => new Dictionary<string, object?> { ["file"] = x.File, ["actions"] = x.Actions }).ToList(),
                ["image"] = includeImages ? await _img.ReadAsDataUrlAsync(c.ImagePath) : null,
                // Müşteri girişi ayarları ve bakiye limitleri (şifre güvenlik için yedeğe yazılmaz)
                ["portal"] = !includePortal ? null : new Dictionary<string, object?>
                {
                    ["enabled"] = c.PortalEnabled,
                    ["records"] = c.PortalRecords,
                    ["recordsBasic"] = c.PortalRecordsBasic,
                    ["movements"] = c.PortalMovements,
                    ["statement"] = c.PortalStatement,
                    ["limitUsd"] = c.PortalLimitUsd,
                    ["limitGold"] = c.PortalLimitGold,
                    ["userName"] = c.PortalUserName,
                    ["prices"] = c.PortalPrices,
                    ["gold"] = c.PortalGold,
                    ["download"] = c.PortalDownload,
                    ["mail"] = c.PortalMail,
                    ["balance"] = c.PortalBalance,
                    ["noZoom"] = c.PortalNoZoom,
                    ["files"] = c.PortalFiles,
                    ["notifyFiles"] = c.PortalNotifyFiles
                },
                ["records"] = recs,
                ["payments"] = pays
            });
        }

        var data = new Dictionary<string, object?>
        {
            ["app"] = "musteri-takip",
            ["version"] = 1,
            ["exportedAt"] = DateTime.UtcNow.ToString("o"),
            ["customers"] = outCustomers,
            ["expenses"] = expenses.Select(ExpenseJson).ToList(),
            ["settings"] = new
            {
                mumGrFiyat = settings.MumGrFiyat,
                gumusGrFiyat = settings.GumusGrFiyat,
                altinGrFiyat = settings.AltinGrFiyat,
                altinFirePayi = settings.AltinFirePayi,
                shopName = settings.ShopName,
                expTags = tags,
                closedYear = settings.ClosedYear,
                yearReports = await _db.YearReports.AsNoTracking().OrderBy(r => r.Year).Select(r => new { year = r.Year, createdAt = r.CreatedAt, json = r.Json }).ToListAsync()
            }
        };
        return JsonSerializer.SerializeToUtf8Bytes(data, new JsonSerializerOptions { WriteIndented = false });
    }

    async Task<Dictionary<string, object?>> RecordJsonAsync(OrderRecord r, bool includeImages) => new()
    {
        ["id"] = RecKey(r),
        ["image"] = includeImages ? await _photos.ReadAsDataUrlAsync(r) : null,
        ["imageThumb"] = includeImages ? await _photos.ReadThumbAsDataUrlAsync(r) : null,
        ["photoOriginal"] = r.PhotoOriginal,   // yalnız yolu; dosya App_Data/SiparisFotograflari altındadır
        ["code"] = r.Code,
        ["model"] = r.Model,
        ["kind"] = r.Kind == null ? null : Fmt.KindText(r.Kind),
        ["date"] = Fmt.InputDate(r.Date),
        ["price"] = r.Price,
        ["debt"] = r.IsDebt ? true : null,
        ["opening"] = r.IsOpening ? true : null,
        ["mumGram"] = r.MumGram,
        ["mumIscilik"] = r.MumIscilik,
        ["gumusGram"] = r.GumusGram,
        ["gumusUsd"] = r.GumusUsd,
        ["altinGram"] = r.AltinGram,
        ["altinMilyem"] = r.AltinMilyem,
        ["altinSatisMilyem"] = r.AltinSatisMilyem,
        ["altinIscilikMilyem"] = r.AltinIscilikMilyem,
        ["altinCikis"] = r.AltinCikis,
        ["altinIscilik"] = r.AltinIscilik,
        ["cizim"] = r.Cizim,
        ["note"] = r.Note,
        ["editNote"] = r.EditNote,
        ["links"] = r.Links.Count > 0 ? r.Links.OrderBy(l => l.Id).Select(l => new { url = l.Url, name = l.Name, at = Ms(l.CreatedAt) }).ToList() : null,
        // Sipariş dosyalarının yalnız bilgileri (içerik App_Data/SiparisDosyalari/{rid}/ altında) ve özel link
        ["rid"] = r.Files.Count > 0 ? r.Id : null,
        ["files"] = r.Files.Count > 0 ? r.Files.Select(f => new { name = f.FileName, stored = f.StoredName, size = f.Size, at = Ms(f.CreatedAt), seen = f.CustomerSeenAt is { } fs ? Ms(fs) : (long?)null }).ToList() : null,
        ["share"] = r.ShareToken != null ? new { token = r.ShareToken, price = r.SharePrice, download = r.ShareDownload, createdAt = r.ShareCreatedAt is { } sc ? Ms(sc) : (long?)null, days = r.ShareDays, expiresAt = r.ShareExpiresAt is { } se ? Ms(se) : (long?)null } : null,
        ["archDevir"] = r.ArchDevirYear,
        ["createdAt"] = Ms(r.CreatedAt),
        ["editedAt"] = r.EditedAt is { } ed ? Ms(ed) : null,
        ["updatedAt"] = r.UpdatedAt is { } ud ? Ms(ud) : null,
        ["expenses"] = r.Expenses.Select(e => new { desc = e.Description, amount = e.Amount }).ToList(),
        ["calc"] = new
        {
            mumGrFiyat = r.SnapMumGrFiyat,
            gumusGrFiyat = r.SnapGumusGrFiyat,
            altinGrFiyat = r.SnapAltinGrFiyat,
            tarih = Fmt.InputDate(r.SnapDate),
            usdTry = r.SnapUsdTry,
            gramAltinTl = r.SnapGramAltinTl
        }
    };

    static Dictionary<string, object?> PaymentJson(Payment p) => new()
    {
        ["id"] = PayKey(p),
        ["amount"] = p.Amount,
        ["date"] = Fmt.InputDate(p.Date),
        ["kind"] = Fmt.KindText(p.Kind),
        ["note"] = p.Note ?? "",
        ["method"] = p.Method,
        ["payType"] = p.PayType switch { OdemeTuru.Gram => "gr", OdemeTuru.Tl => "tl", OdemeTuru.Usd => "usd", OdemeTuru.Eur => "eur", _ => null },
        ["gram"] = p.Gram,
        ["tl"] = p.Tl,
        ["rate"] = p.Rate,
        ["eur"] = p.Eur,
        ["eurRate"] = p.EurRate,
        ["goldPrice"] = p.GoldPrice,
        ["hurdaGr"] = p.HurdaGr,
        ["hurdaMil"] = p.HurdaMil,
        ["hurdaHas"] = p.HurdaHas,
        ["goldEq"] = p.GoldEq,
        ["goldEqPrice"] = p.GoldEqPrice,
        ["archDevir"] = p.ArchDevirYear,
        ["createdAt"] = Ms(p.CreatedAt)
    };

    static long Ms(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    static object ExpenseJson(Expense e) => new
    {
        id = ExpKey(e),
        name = e.Name ?? "",
        note = e.Note ?? "",
        tag = e.TagName ?? "",
        amount = e.Amount,
        rate = e.Rate,
        date = Fmt.InputDate(e.Date),
        createdAt = Ms(e.CreatedAt)
    };

    // ======================= JSON yardımcıları =======================

    static string? Str(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            _ => null
        };
    }

    static decimal? Dec(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d)) return d;
        if (v.ValueKind == JsonValueKind.String)
        {
            var s = (v.GetString() ?? "").Trim();
            if (s == "") return null;
            if (decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out d)) return d;
            if (decimal.TryParse(s, NumberStyles.Number, Fmt.Tr, out d)) return d;
        }
        return null;
    }

    static bool Bool(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.String && v.GetString() == "true"));

    /// <summary>Alan yoksa varsayılan değer; true/false (ya da "true"/"false") okunur.</summary>
    static bool BoolOr(JsonElement el, string name, bool def)
    {
        if (!el.TryGetProperty(name, out var v)) return def;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => v.GetString() == "true" || (v.GetString() != "false" && def),
            _ => def
        };
    }

    static IslemTuru? ParseKind(string? k) => k switch
    {
        "Altın" or "Altin" => IslemTuru.Altin,
        "Kalıp" or "Kalip" => IslemTuru.Kalip,
        _ => null
    };

    static DateOnly ParseDate(string? s) =>
        DateOnly.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : DateOnly.FromDateTime(DateTime.Today);

    /// <summary>"r_1726580000000" → oluşturulma zamanı.</summary>
    static DateTime? FromLegacyId(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var parts = id.Split('_');
        return parts.Length > 1 && long.TryParse(parts[1], out var ms) ? FromMs(ms) : null;
    }

    static DateTime? FromMs(decimal? ms)
    {
        if (ms == null || ms < 946684800000m || ms > 4102444800000m) return null;
        return DateTimeOffset.FromUnixTimeMilliseconds((long)ms.Value).UtcDateTime;
    }

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(s))]
    static string? Cut(string? s, int max) => s == null ? null : (s.Length > max ? s[..max] : s);
}
