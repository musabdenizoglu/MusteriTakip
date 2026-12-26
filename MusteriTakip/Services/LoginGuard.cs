namespace MusteriTakip.Services;

/// <summary>Şifre denemesi sayacı olan hesap (yönetici ya da müşteri).</summary>
public interface ILoginLock
{
    /// <summary>Son doğru girişten (ya da kilitten) beri üst üste yapılan hatalı deneme sayısı.</summary>
    int LoginFails { get; set; }
    /// <summary>Hesap bu ana kadar kilitli (UTC). Boşsa ya da geçmişse kilit yok.</summary>
    DateTime? LoginLockedUntil { get; set; }
}

/// <summary>Şifre deneme sınırı: üst üste 3 hatalı denemede hesap 15 dakika kilitlenir.
/// Sayaç hesapta (veritabanında) tutulur; program yeniden başlasa da kilit kalkmaz.</summary>
public static class LoginGuard
{
    public const int MaxFails = 3;
    public const int LockMinutes = 15;

    /// <summary>Şifre denemeleri sırayla işlenir: aynı anda gönderilen istekler sayaç yazılmadan fazladan deneme yapamasın.</summary>
    public static readonly SemaphoreSlim Gate = new(1, 1);

    public static bool IsLocked(ILoginLock a) => a.LoginLockedUntil > DateTime.UtcNow;

    /// <summary>Hatalı denemeyi sayar; sınır dolduysa hesabı kilitler. Kaydetmek çağırana aittir.</summary>
    public static void Fail(ILoginLock a)
    {
        if (IsLocked(a)) return;
        a.LoginLockedUntil = null;
        a.LoginFails++;
        if (a.LoginFails < MaxFails) return;
        a.LoginFails = 0;   // süre dolunca yeniden 3 hak
        a.LoginLockedUntil = DateTime.UtcNow.AddMinutes(LockMinutes);
    }

    /// <summary>Doğru giriş ya da yeni şifre: sayaç ve kilit temizlenir.</summary>
    public static void Clear(ILoginLock a)
    {
        a.LoginFails = 0;
        a.LoginLockedUntil = null;
    }

    public static int Left(ILoginLock a) => MaxFails - a.LoginFails;

    public static string LockedMessage(ILoginLock a)
    {
        var min = Math.Max(1, (int)Math.Ceiling(((a.LoginLockedUntil ?? DateTime.UtcNow) - DateTime.UtcNow).TotalMinutes));
        return $"Çok fazla hatalı deneme. {min} dakika sonra tekrar deneyin.";
    }
}
