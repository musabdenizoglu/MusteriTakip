using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Models;

namespace MusteriTakip.Services;

/// <summary>Müşteri kodu (2-3 harf) ve model kodu (KOD-0001; 2027'den itibaren KOD-27001) üretimi.</summary>
public class CodeService
{
    private readonly AppDbContext _db;
    public CodeService(AppDbContext db) { _db = db; }

    const string Alpha = "ABCÇDEFGĞHIİJKLMNOÖPRSŞTUÜVYZ";
    static readonly Regex CodeRe = new("^[A-ZÇĞİÖŞÜ]{2,3}$");

    public static string LettersOnly(string? s) =>
        new string(Fmt.Upper(s).Where(ch => Alpha.Contains(ch) || (ch >= 'A' && ch <= 'Z')).ToArray());

    async Task<HashSet<string>> TakenAsync(int? selfId) =>
        (await _db.Customers.IgnoreQueryFilters()
            .Where(c => c.DeletedAt == null && c.Code != null && (selfId == null || c.Id != selfId))
            .Select(c => c.Code!).ToListAsync())
        .Select(Fmt.Upper).ToHashSet();

    /// <summary>Addan benzersiz kod: kelimelerin baş harfleri (tek kelimede ilk 3 harf).</summary>
    public async Task<string> UniqueCodeAsync(string name, int? selfId = null)
    {
        var taken = await TakenAsync(selfId);
        var words = Fmt.Upper(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(LettersOnly).Where(w => w.Length > 0).ToList();
        var cands = new List<string>();
        if (words.Count >= 3) cands.Add(string.Concat(words.Take(3).Select(w => w[0])));
        if (words.Count >= 2)
        {
            cands.Add("" + words[0][0] + words[^1][0]);
            if (words[^1].Length > 1) cands.Add("" + words[0][0] + words[^1][0] + words[^1][1]);
            if (words[0].Length > 1) cands.Add("" + words[0][0] + words[0][1] + words[^1][0]);
        }
        if (words.Count >= 1)
        {
            var w = words[0];
            if (w.Length >= 3) cands.Add(w[..3]);
            if (w.Length >= 2) cands.Add(w[..2]);
        }
        foreach (var c in cands) if (CodeRe.IsMatch(c) && !taken.Contains(c)) return c;
        var first = words.Count > 0 ? words[0][0].ToString() : "M";
        foreach (var b in Alpha) foreach (var d in Alpha)
        {
            var c = first + b + d;
            if (!taken.Contains(c)) return c;
        }
        return "MXX";
    }

    /// <summary>Girilen kodu doğrular; boşsa addan üretir. Hata varsa (null, mesaj).</summary>
    public async Task<(string? code, string? error)> MakeCustomerCodeAsync(string? input, string name, int? selfId)
    {
        var raw = (input ?? "").Trim();
        if (raw == "") return (await UniqueCodeAsync(name, selfId), null);
        var v = LettersOnly(raw);
        if (!CodeRe.IsMatch(v) || raw.Any(char.IsDigit) || raw.Contains('-'))
            return (null, "Müşteri kodu 2 veya 3 harften oluşmalı (örn. KY veya MRT).");
        var owner = await _db.Customers.Where(c => c.Code == v && (selfId == null || c.Id != selfId)).Select(c => c.Name).FirstOrDefaultAsync();
        if (owner != null) return (null, $"“{v}” kodu başka bir müşteride kayıtlı ({owner}). Farklı bir kod yazın ya da boş bırakın.");
        return (v, null);
    }

    // ======================= MODEL NUMARASI =======================
    // Eski düzen (tarihi 2026 ve öncesi siparişler): KOD-0024. Yıl değişince sıfırlanmaz; sayacı Customer.LastModelNo.
    // Yıllı düzen (tarihi 2027 ve sonrası): KOD-27001 = yılın son iki hanesi + en az üç haneli sıra no. Her müşteride ve her
    // yılda 001'den başlar; 999'dan sonra uzar (KOD-27999 → KOD-271000). Sayacı ModelCounters (müşteri + yıl).
    // Yıl her zaman siparişin tarihinden alınır; bugünün tarihine ya da sene sonu devrine bakılmaz.

    /// <summary>Yıllı model kodlarının başladığı yıl.</summary>
    public const int YearlyFrom = 2027;
    /// <summary>Kodda yılın yalnız son iki hanesi yazıldığı için desteklenen son yıl.</summary>
    const int YearlyTo = 2099;

    static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Numara verip kaydetme tek sıradan yürür: aynı anda kaydedilen iki sipariş aynı numarayı almasın.</summary>
    public static async Task<IDisposable> LockAsync()
    {
        await Gate.WaitAsync();
        return new Releaser();
    }
    sealed class Releaser : IDisposable { public void Dispose() => Gate.Release(); }

    /// <summary>Sıra numarasının koddaki yazılışı: 2026, 25 → "0025"; 2027, 5 → "27005"; 2027, 1000 → "271000".</summary>
    static string FormatNo(int year, int no) => year >= YearlyFrom ? $"{year % 100:00}{no:D3}" : no.ToString("D4");

    /// <summary>Koddaki numarayı ayırır. "KY-27005" → yıl 2027, no 5; "KY-0024" → yıl null (eski düzen), no 24.
    /// Numarası olmayan kodlarda ("KY-Eski B.") false.</summary>
    static bool TryParseNo(string? code, out int? year, out int no)
    {
        year = null; no = 0;
        var i = code?.LastIndexOf('-') ?? -1;
        if (i <= 0) return false;
        var s = code![(i + 1)..];
        if (s == "" || !s.All(char.IsAsciiDigit)) return false;
        s = s.TrimStart('0');
        if (s == "") return true;
        if (s.Length >= 5 && int.Parse(s[..2]) >= YearlyFrom % 100) { year = 2000 + int.Parse(s[..2]); s = s[2..]; }
        return int.TryParse(s, out no);
    }

    /// <summary>Müşterinin, tarihi verilen sipariş için sıradaki model numarası: o düzenin / yılın sayacı ile kayıtlardaki
    /// (çöp kutusundakiler dahil) en büyük numaradan büyük olanın bir fazlası.</summary>
    public async Task<string> NextModelNoAsync(int customerId, DateOnly date)
    {
        int? year = date.Year >= YearlyFrom ? date.Year : null;
        int max = year == null
            ? await _db.Customers.IgnoreQueryFilters().Where(c => c.Id == customerId).Select(c => c.LastModelNo ?? 0).FirstOrDefaultAsync()
            : await _db.ModelCounters.IgnoreQueryFilters().Where(x => x.CustomerId == customerId && x.Year == year).Select(x => x.LastNo).FirstOrDefaultAsync();
        var codes = await _db.OrderRecords.IgnoreQueryFilters()
            .Where(r => r.CustomerId == customerId && r.Code != null)
            .Select(r => r.Code).ToListAsync();
        foreach (var c in codes)
            if (TryParseNo(c, out var y, out var n) && y == year && n > max) max = n;
        return FormatNo(date.Year, max + 1);
    }

    /// <summary>Kutuya yazılan numarayı siparişin tarihine göre koddaki yazılışına çevirir. Boşsa sıradaki numara verilir.
    /// Yıllı düzende yalnız sıra no yazılabilir (2027'de "5" → "27005"). Hata varsa (null, mesaj).</summary>
    public async Task<(string? no, string? error)> ResolveModelNoAsync(int customerId, string? input, DateOnly date)
    {
        if (date.Year > YearlyTo) return (null, $"Sipariş tarihinin yılı ({date.Year}) hatalı görünüyor. Tarihi düzeltin.");
        var s = new string((input ?? "").Where(char.IsAsciiDigit).ToArray());
        if (s == "") return (await NextModelNoAsync(customerId, date), null);
        if (s.Length > 9) return (null, $"“{s}” model numarası çok uzun.");
        var next = await NextModelNoAsync(customerId, date);
        // Başka yılın numarası mı? (5 ve daha çok hane, başında 27 ve sonrası)
        int? typedYear = s.Length >= 5 && int.Parse(s[..2]) >= YearlyFrom % 100 ? 2000 + int.Parse(s[..2]) : null;
        if (typedYear != null && typedYear != date.Year)
            return (null, $"“{s}” {typedYear} yılının numarasıdır, sipariş tarihi ise {date.Year}. Numarayı ya da tarihi düzeltin (sıradaki: {next}).");

        if (date.Year < YearlyFrom)
        {
            var n = int.Parse(s);
            // Eski düzende numara 4 hanelidir; sayaç gerçekten 9999'u geçmedikçe daha uzunu yazım hatasıdır
            if (n > 9999 && next.Length <= 4)
                return (null, $"“{s}” numarası {date.Year} tarihli sipariş için çok büyük; en fazla 4 hane yazın (sıradaki: {next}).");
            return (FormatNo(date.Year, n), null);
        }

        var yy = (date.Year % 100).ToString("00");
        var seq = s.Length <= 3 ? s : typedYear != null ? s[2..] : null;
        // 4 hane (0025, 2705) eski düzenle karışır; 270005 gibi gereksiz sıfırlı yazım da belirsizdir
        if (seq == null || (seq.Length > 3 && seq[0] == '0'))
            return (null, $"“{s}” numarası anlaşılamadı. {date.Year} tarihli siparişte yalnız sıra numarasını (örn. 5) ya da tam numarayı (örn. {yy}005) yazın (sıradaki: {next}).");
        var no = int.Parse(seq);
        if (no == 0) return (null, $"Sıra numarası 1'den başlar (sıradaki: {next}).");
        return (FormatNo(date.Year, no), null);
    }

    /// <summary>Müşterinin sayaçlarını verilen kodlardaki en büyük numaralara yükseltir (hiç düşürmez). Eski düzendeki numaralar
    /// LastModelNo'ya, yıllı numaralar o yılın sayacına yazılır. Müşterinin ModelCounters listesi yüklenmiş olmalıdır.</summary>
    public static void RaiseCounters(Customer c, IEnumerable<string?> codes)
    {
        foreach (var code in codes)
        {
            if (!TryParseNo(code, out var year, out var n) || n == 0) continue;
            if (year is { } y) RaiseCounter(c, y, n);
            else if (n > (c.LastModelNo ?? 0)) c.LastModelNo = n;
        }
    }

    public static void RaiseCounter(Customer c, int year, int no)
    {
        var x = c.ModelCounters.FirstOrDefault(x => x.Year == year);
        if (x == null) c.ModelCounters.Add(new ModelCounter { Year = year, LastNo = no });
        else if (no > x.LastNo) x.LastNo = no;
    }

    /// <summary>Bütün müşterilerin sayaçlarını kayıtlardaki kodlardan günceller (sene sonu devrinde ve arşivlemede).</summary>
    public async Task BackfillCountersAsync()
    {
        var customers = await _db.Customers.IgnoreQueryFilters().Include(c => c.ModelCounters).ToListAsync();
        var codes = (await _db.OrderRecords.IgnoreQueryFilters().Where(r => r.Code != null).Select(r => new { r.CustomerId, r.Code }).ToListAsync())
            .ToLookup(x => x.CustomerId, x => x.Code);
        foreach (var c in customers) RaiseCounters(c, codes[c.Id]);
        await _db.SaveChangesAsync();
    }

    public async Task<bool> ModelCodeTakenAsync(int customerId, string code, int? exceptRecordId)
    {
        var up = code.ToUpperInvariant();
        var codes = await _db.OrderRecords.Where(r => r.CustomerId == customerId && r.Code != null && (exceptRecordId == null || r.Id != exceptRecordId))
            .Select(r => r.Code!).ToListAsync();
        return codes.Any(c => c.ToUpperInvariant() == up);
    }
}
