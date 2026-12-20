using Microsoft.AspNetCore.Mvc;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Raporlar: yalnız okuma yapar. Hesaplar ReportService'te; her kart kendi seçicisiyle /Reports/Card üzerinden tazelenir.</summary>
public class ReportsController : Controller
{
    private readonly ReportService _rep;
    public ReportsController(ReportService rep) { _rep = rep; }

    public async Task<IActionResult> Index(int? year) => View(await _rep.PageAsync(year));

    /// <summary>Tek bir kartı (başlığı ve içeriğiyle) yeniden çizer.</summary>
    public async Task<IActionResult> Card(string name, int? year, string? month, string? kind, string? unit, string? v, int? days) => name switch
    {
        "period" => PartialView("_CardPeriod", await _rep.PeriodAsync(month)),
        "recon" => PartialView("_CardRecon", await _rep.ReconAsync()),
        "open" => PartialView("_CardOpen", await _rep.OpenBalancesAsync()),
        "inactive" => PartialView("_CardInactive", await _rep.InactiveAsync(days)),
        "top" => PartialView("_CardTop", await _rep.TopAsync(year)),
        "custprofit" => PartialView("_CardCustProfit", await _rep.CustProfitAsync(year)),
        "profit" => PartialView("_CardProfit", await _rep.ProfitAsync(year, kind)),
        "exptypes" => PartialView("_CardExpTypes", await _rep.ExpenseTypesAsync(year, unit)),
        "dist" => PartialView("_CardDist", await _rep.DistributionAsync(year)),
        "monthly" => PartialView("_CardMonthly", await _rep.MonthlyAsync(year)),
        "years" => PartialView("_CardYears", await _rep.YearsAsync()),
        "monthrep" or "yearrep" => PartialView("_CardBreakdown", await _rep.BreakdownAsync(name, year, month, v)),
        _ => NotFound()
    };

    /// <summary>Excel'e aktar: custprofit, open, monthly, exptypes.</summary>
    public async Task<IActionResult> Excel(string name, int? year)
    {
        var x = await _rep.ExcelAsync(name, year);
        if (x is not { } f) return NotFound();
        return File(f.bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", f.file);
    }
}
