using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Authorization;
using MusteriTakip.Controllers;

namespace MusteriTakip.Helpers;

public static class AuthPolicies
{
    /// <summary>Yönetici (müşteri olmayan) girişi.</summary>
    public const string Staff = "Staff";
    /// <summary>Müşteri girişi (portal).</summary>
    public const string Customer = "Customer";
    public const string CustomerRole = "Customer";
    /// <summary>Müşteri girişindeki müşteri kimliği.</summary>
    public const string CustomerIdClaim = "CustomerId";
    /// <summary>Şifre değişince / erişim kapanınca eski oturumu geçersiz kılmak için.</summary>
    public const string StampClaim = "PortalStamp";

    /// <summary>Şifre karmasından kısa damga (karma ekrana/çereze olduğu gibi yazılmaz).</summary>
    public static string Stamp(string? passwordHash)
    {
        if (string.IsNullOrEmpty(passwordHash)) return "";
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(passwordHash));
        return Convert.ToHexString(bytes, 0, 8);
    }
}

/// <summary>Portal dışındaki tüm controller'lar yönetici girişi ister.
/// (AccountController [AllowAnonymous] olduğu için giriş sayfası açık kalır.)</summary>
public class StaffOnlyConvention : IControllerModelConvention
{
    public void Apply(ControllerModel controller)
    {
        if (controller.ControllerType.AsType() == typeof(PortalController)) return;
        // Siparişe özel link ve e-posta dosya linkleri: giriş gerektirmez ([AllowAnonymous]), kendi anahtarıyla denetlenir
        if (controller.ControllerType.AsType() == typeof(ShareController)) return;
        // Filigranlı sipariş fotoğrafı: siparişe özel linkte de görünür, adresi rastgele anahtarlıdır
        if (controller.ControllerType.AsType() == typeof(PhotoController)) return;
        controller.Filters.Add(new AuthorizeFilter(AuthPolicies.Staff));
    }
}
