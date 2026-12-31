using Microsoft.AspNetCore.Mvc;
using MusteriTakip.Models.ViewModels;
using MusteriTakip.Services;

namespace MusteriTakip.Helpers;

/// <summary>Ekstre yanıtı: yönetici, Kasa, müşteri girişi ve müşteri önizlemesi aynı biçimde döndürür; wwwroot/js/statement.js okur.</summary>
public static class StatementFiles
{
    public const string TooLong = "Bu ekstre tek resme sığmayacak kadar uzun. PDF'i kullanın ya da daha kısa bir dönem seçin.";

    /// <summary>PDF ya da (jpg) aynı tasarımın tek uzun resmi. Hareket yoksa "X-Stmt-Empty" başlığı eklenir: önizleme açılmaz, uyarı gösterilir.</summary>
    public static IActionResult StatementFile(this Controller ctl, StatementVm vm, bool jpg)
    {
        ctl.Response.Headers.CacheControl = "private, no-store";
        ctl.Response.Headers.XContentTypeOptions = "nosniff";
        if (vm.Empty) ctl.Response.Headers["X-Stmt-Empty"] = "1";
        if (!jpg) return ctl.File(StatementPdf.Build(vm), "application/pdf");
        return StatementPdf.BuildJpg(vm) is { } img ? ctl.File(img, "image/jpeg") : ctl.UnprocessableEntity(new { msg = TooLong });
    }
}
