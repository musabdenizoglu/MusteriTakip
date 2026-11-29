using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Müşteri girişi: müşteri yalnız kendi sayfasını, yetki verilen bölümleri salt okunur görür.
/// Burada hiçbir kayıt değiştiren (POST) işlem yoktur.</summary>
[Authorize(Policy = AuthPolicies.Customer)]
public class PortalController : Controller
{
    private readonly LedgerService _ledger;
    private readonly SettingsService _settings;

    public PortalController(LedgerService ledger, SettingsService settings)
    {
        _ledger = ledger; _settings = settings;
    }

    /// <summary>Oturumdaki müşteriyi yükler; giriş kapatıldıysa ya da şifre değiştiyse null döner.</summary>
    private async Task<Customer?> CurrentAsync()
    {
        if (!int.TryParse(User.FindFirst(AuthPolicies.CustomerIdClaim)?.Value, out var id)) return null;
        var c = await _ledger.LoadCustomerAsync(id);
        if (c == null || !c.PortalEnabled || string.IsNullOrEmpty(c.PasswordHash)) return null;
        if (User.FindFirst(AuthPolicies.StampClaim)?.Value != AuthPolicies.Stamp(c.PasswordHash)) return null;
        return c;
    }

    private async Task<IActionResult> Kick()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        TempData["Error"] = "Oturumunuz sona erdi. Lütfen yeniden giriş yapın.";
        return RedirectToAction("Login", "Account", new { mode = "customer" });
    }

    // GET /Portal?tab=records|cari
    public async Task<IActionResult> Index(string? tab)
    {
        var c = await CurrentAsync();
        if (c == null) return await Kick();
        var st = await _settings.GetAsync();
        var t = tab == "cari" && c.PortalMovements ? "cari" : (c.PortalRecords ? "records" : (c.PortalMovements ? "cari" : "none"));
        return View(new PortalVm
        {
            Customer = c,
            ShopName = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName!,
            Totals = LedgerService.CustomerTotals(c),
            Tab = t,
            Records = c.PortalRecords
                ? c.Records.Where(r => !r.IsDebt).OrderByDescending(r => r.Date).ThenByDescending(r => r.CreatedAt).ToList()
                : new(),
            Rows = c.PortalMovements ? LedgerService.Statement(c, null, null, null) : new()
        });
    }

    // GET /Portal/Statement?from=..&to=..&print=true
    public async Task<IActionResult> Statement(string? from, string? to, bool print = false)
    {
        var c = await CurrentAsync();
        if (c == null) return await Kick();
        if (!c.PortalStatement) return RedirectToAction(nameof(Index));
        var st = await _settings.GetAsync();
        var f = Dates.TryParse(from);
        var t = Dates.TryParse(to);
        ViewData["Portal"] = true;
        return View("~/Views/Customers/Statement.cshtml", new StatementVm
        {
            Customer = c,
            ShopName = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName!,
            From = f,
            To = t,
            Rows = LedgerService.Statement(c, f, t, null),
            Totals = LedgerService.CustomerTotals(c),
            AutoPrint = print
        });
    }
}
