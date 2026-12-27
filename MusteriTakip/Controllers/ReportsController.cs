using Microsoft.AspNetCore.Mvc;
using MusteriTakip.Models.ViewModels;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Raporlar: yalnız okuma yapar. Hesaplar ReportService'te. Tek dönem seçimi ve sekmeler adreste tutulur;
/// seçim değişince yalnız sekmenin içeriği /Reports/Panel üzerinden tazelenir.</summary>
public class ReportsController : Controller
{
    private readonly ReportService _rep;
    public ReportsController(ReportService rep) { _rep = rep; }

    public async Task<IActionResult> Index(RepQuery q) => View(await _rep.PageAsync(q));

    /// <summary>Yalnız açık sekmenin içeriği (reports.js).</summary>
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Panel(RepQuery q) => PartialView("_Panel", await _rep.PageAsync(q));

    /// <summary>Excel'e aktar: tab = nakit ya da altin, sayfadaki seçimle aynı sorgu.</summary>
    public async Task<IActionResult> Excel(RepQuery q)
    {
        var x = await _rep.ExcelAsync(q);
        if (x is not { } f) return NotFound();
        return File(f.bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", f.file);
    }
}
