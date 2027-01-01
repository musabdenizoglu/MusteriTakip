using System.Globalization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Services;

var builder = WebApplication.CreateBuilder(args);

// ---- Veritabanı: appsettings.json → "DatabaseProvider": "Sqlite" (varsayılan) ya da "SqlServer" ----
var provider = builder.Configuration["DatabaseProvider"] ?? "Sqlite";
// Hareket kayıtları: sipariş / ödeme / gider / müşteri değişiklikleri kaydedilirken kendiliğinden yazılır
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<ActivityInterceptor>();
builder.Services.AddDbContext<AppDbContext>((sp, opt) =>
{
    if (provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
        opt.UseSqlServer(builder.Configuration.GetConnectionString("SqlServer"));
    else
        opt.UseSqlite(builder.Configuration.GetConnectionString("Sqlite"));
    opt.AddInterceptors(sp.GetRequiredService<ActivityInterceptor>());
});

builder.Services.AddScoped<LedgerService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<CodeService>();
builder.Services.AddScoped<ImageService>();
builder.Services.AddScoped<OrderFileService>();
builder.Services.AddScoped<OrderPhotoService>();
builder.Services.AddScoped<StatementArchiveService>();
builder.Services.AddSingleton<LinkPreviewService>();
builder.Services.AddHostedService<LinkNameWorker>();   // önceden kaydedilmiş Drive linklerinin dosya adları
// E-postadaki dosya linklerinin imzası için anahtarlar App_Data altında kalıcı tutulur (yeniden başlatmada linkler bozulmasın)
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "Anahtarlar")))
    .SetApplicationName("MusteriTakip");
builder.Services.AddScoped<BackupService>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<TrashService>();
builder.Services.AddScoped<ActivityService>();
builder.Services.AddScoped<PeriodService>();
// E-posta (müşteri girişi → "Mail Gönder"): appsettings.json → "Mail" bölümü
builder.Services.Configure<MailOptions>(builder.Configuration.GetSection("Mail"));
builder.Services.AddScoped<MailService>();
// Yedeği e-postayla gönderme + her gün otomatik gönderim (Ayarlar → Yedekleme)
builder.Services.AddScoped<BackupMailService>();
builder.Services.AddHostedService<BackupMailWorker>();

// ---- Giriş (çerez) ----
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Account/Login";
        o.LogoutPath = "/Account/Logout";
        o.AccessDeniedPath = "/Account/Denied";
        o.ExpireTimeSpan = TimeSpan.FromDays(14);
        o.SlidingExpiration = true;
    });

// Yetki: "Staff" = yönetici (müşteri olmayan her giriş), "Customer" = müşteri girişi
builder.Services.AddAuthorization(o =>
{
    o.AddPolicy(AuthPolicies.Staff, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => !ctx.User.IsInRole(AuthPolicies.CustomerRole)));
    o.AddPolicy(AuthPolicies.Customer, p => p.RequireAuthenticatedUser().RequireRole(AuthPolicies.CustomerRole));
});

builder.Services.AddControllersWithViews(o =>
{
    // Tüm sayfalar yönetici girişi ister; PortalController müşteriye açık, AccountController [AllowAnonymous]
    o.Conventions.Add(new StaffOnlyConvention());
});
// Telefonda önce "Ad.Mobile.cshtml" aranır, yoksa normal sayfa açılır (Helpers/MobileView.cs)
builder.Services.Configure<Microsoft.AspNetCore.Mvc.Razor.RazorViewEngineOptions>(o => o.ViewLocationExpanders.Add(new MobileViewLocationExpander()));

// Büyük resimli yedek dosyaları için istek boyutu sınırı
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = 512L * 1024 * 1024);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 512L * 1024 * 1024);

// Betik ve stil dosyaları sıkıştırılarak gönderilir (mobil veride hızlı açılış). Sayfalar bilerek dışarıda: kişisel içerik + https'te sıkıştırma güvenlik açığı doğurabilir
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.MimeTypes = new[] { "text/css", "text/javascript", "application/javascript" };
});

var app = builder.Build();

// ---- Veritabanını oluştur ve başlangıç verilerini (seed) yaz ----
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (db.Database.GetMigrations().Any())
        db.Database.Migrate();      // "dotnet ef migrations add ..." ile migration eklediyseniz
    else
    {
        db.Database.EnsureCreated(); // migration yoksa şemayı modelden oluşturur (seed dahil)
        // Sonradan eklenen sütunlar: eski veritabanına elle eklenir
        // Mevcut sıralama korunsun: eskiden Kasa düzenleme anına göre sıralanıyordu
        db.Database.ExecuteSqlRaw(@"
IF COL_LENGTH('OrderRecords', 'UpdatedAt') IS NULL
BEGIN
    ALTER TABLE OrderRecords ADD UpdatedAt datetime2 NULL;
    EXEC('UPDATE OrderRecords SET UpdatedAt = EditedAt');
END
IF COL_LENGTH('OrderRecords', 'EditNote') IS NULL
    ALTER TABLE OrderRecords ADD EditNote nvarchar(2000) NULL;
IF COL_LENGTH('Payments', 'Eur') IS NULL
    ALTER TABLE Payments ADD Eur decimal(18,2) NULL, EurRate decimal(18,4) NULL;
IF COLUMNPROPERTY(OBJECT_ID('Payments'), 'Kind', 'AllowsNull') = 0
    ALTER TABLE Payments ALTER COLUMN Kind int NULL;
IF COL_LENGTH('Customers', 'PortalEnabled') IS NULL
    ALTER TABLE Customers ADD PasswordHash nvarchar(200) NULL,
        PortalEnabled bit NOT NULL CONSTRAINT DF_Customers_PortalEnabled DEFAULT 0,
        PortalRecords bit NOT NULL CONSTRAINT DF_Customers_PortalRecords DEFAULT 1,
        PortalMovements bit NOT NULL CONSTRAINT DF_Customers_PortalMovements DEFAULT 1,
        PortalStatement bit NOT NULL CONSTRAINT DF_Customers_PortalStatement DEFAULT 1,
        PortalLastLogin datetime2 NULL;
IF COL_LENGTH('Customers', 'PortalRecordsBasic') IS NULL
    ALTER TABLE Customers ADD PortalRecordsBasic bit NOT NULL CONSTRAINT DF_Customers_PortalRecordsBasic DEFAULT 0;
IF COL_LENGTH('Customers', 'PortalLimitUsd') IS NULL
    ALTER TABLE Customers ADD PortalLimitUsd decimal(18,2) NULL, PortalLimitGold decimal(18,3) NULL;
IF COL_LENGTH('Customers', 'PortalUserName') IS NULL
    ALTER TABLE Customers ADD PortalUserName nvarchar(60) NULL,
        PortalPrices bit NOT NULL CONSTRAINT DF_Customers_PortalPrices DEFAULT 1,
        PortalGold bit NOT NULL CONSTRAINT DF_Customers_PortalGold DEFAULT 1,
        PortalDownload bit NOT NULL CONSTRAINT DF_Customers_PortalDownload DEFAULT 1,
        PortalMail bit NOT NULL CONSTRAINT DF_Customers_PortalMail DEFAULT 1,
        PortalPasswordAt datetime2 NULL;
-- Müşteri Yönetimi: bakiye kutuları ayrı yetki, model fotosu büyütme, dosyaları görüntüleme.
-- Altın bilgisi seçeneği kaldırıldı: herkeste açık (bir kez)
IF COL_LENGTH('Customers', 'PortalBalance') IS NULL
BEGIN
    ALTER TABLE Customers ADD PortalBalance bit NOT NULL CONSTRAINT DF_Customers_PortalBalance DEFAULT 1,
        PortalNoZoom bit NOT NULL CONSTRAINT DF_Customers_PortalNoZoom DEFAULT 0,
        PortalFiles bit NOT NULL CONSTRAINT DF_Customers_PortalFiles DEFAULT 1;
    UPDATE Customers SET PortalGold = 1 WHERE PortalGold = 0;
    -- Bakiye kutuları eskiden sipariş geçmişi ya da ödemelerle birlikte görünürdü (yeni sütun aynı toplu işte EXEC ile)
    EXEC('UPDATE Customers SET PortalBalance = 0 WHERE PortalRecords = 0 AND PortalRecordsBasic = 0 AND PortalMovements = 0');
END
IF COL_LENGTH('Customers', 'PortalNotifyFiles') IS NULL
    ALTER TABLE Customers ADD PortalNotifyFiles bit NOT NULL CONSTRAINT DF_Customers_PortalNotifyFiles DEFAULT 0;
IF OBJECT_ID('ActivityLogs') IS NULL
BEGIN
    CREATE TABLE ActivityLogs (
        Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ActivityLogs PRIMARY KEY,
        At datetime2 NOT NULL,
        Who nvarchar(12) NOT NULL,
        UserName nvarchar(120) NULL,
        CustomerId int NULL,
        Category nvarchar(16) NOT NULL,
        Text nvarchar(500) NOT NULL,
        Bad bit NOT NULL);
    CREATE INDEX IX_ActivityLogs_At ON ActivityLogs(At);
    CREATE INDEX IX_ActivityLogs_CustomerId ON ActivityLogs(CustomerId);
END
IF COL_LENGTH('Settings', 'BackupMailTo') IS NULL
    ALTER TABLE Settings ADD BackupMailTo nvarchar(120) NULL,
        BackupMailAuto bit NOT NULL CONSTRAINT DF_Settings_BackupMailAuto DEFAULT 0,
        BackupMailTime nvarchar(5) NULL,
        BackupMailSince datetime2 NULL,
        BackupMailOkAt datetime2 NULL,
        BackupMailTryAt datetime2 NULL,
        BackupMailError nvarchar(500) NULL;
IF COL_LENGTH('Settings', 'ClosedYear') IS NULL
    ALTER TABLE Settings ADD ClosedYear int NULL, PrevClosedYear int NULL;
IF COL_LENGTH('Customers', 'LastModelNo') IS NULL
    ALTER TABLE Customers ADD LastModelNo int NULL;
-- Yıllı model kodlarının (KOD-27001) sayacı: müşteri + yıl başına verilen son sıra no
IF OBJECT_ID('ModelCounters') IS NULL
    CREATE TABLE ModelCounters (
        CustomerId int NOT NULL CONSTRAINT FK_ModelCounters_Customers_CustomerId REFERENCES Customers(Id) ON DELETE CASCADE,
        Year int NOT NULL,
        LastNo int NOT NULL,
        CONSTRAINT PK_ModelCounters PRIMARY KEY (CustomerId, Year));
-- Sipariş dosyaları (📎 kartı) ve siparişe özel link
IF OBJECT_ID('OrderFiles') IS NULL
BEGIN
    CREATE TABLE OrderFiles (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_OrderFiles PRIMARY KEY,
        OrderRecordId int NOT NULL CONSTRAINT FK_OrderFiles_OrderRecords_OrderRecordId REFERENCES OrderRecords(Id) ON DELETE CASCADE,
        FileName nvarchar(260) NOT NULL,
        StoredName nvarchar(260) NOT NULL,
        Size bigint NOT NULL,
        Is3D bit NOT NULL,
        CreatedAt datetime2 NOT NULL,
        CustomerSeenAt datetime2 NULL);
    CREATE INDEX IX_OrderFiles_OrderRecordId ON OrderFiles(OrderRecordId);
END
-- 3B dosyalar müşteri klasöründe durur: StoredName klasörlü yolu da tutar (COL_LENGTH bayt verir, 520 = 260 karakter)
IF COL_LENGTH('OrderFiles', 'StoredName') < 520
    ALTER TABLE OrderFiles ALTER COLUMN StoredName nvarchar(260) NOT NULL;
-- Yüklenen dosya müşteriye bildirilsin mi kararı bekliyor (eski dosyalar: karar beklemez)
IF COL_LENGTH('OrderFiles', 'NotifyPending') IS NULL
    ALTER TABLE OrderFiles ADD NotifyPending bit NOT NULL CONSTRAINT DF_OrderFiles_NotifyPending DEFAULT 0;
-- Harici linkler: eskiden sipariş başına tek linkti (OrderRecords.DownloadUrl). Tablo kurulurken eski linkler bir kez taşınır;
-- eski sütunlar kopya olarak durur, artık kullanılmaz
IF OBJECT_ID('OrderLinks') IS NULL
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRAN;
    CREATE TABLE OrderLinks (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_OrderLinks PRIMARY KEY,
        OrderRecordId int NOT NULL CONSTRAINT FK_OrderLinks_OrderRecords_OrderRecordId REFERENCES OrderRecords(Id) ON DELETE CASCADE,
        Url nvarchar(1000) NOT NULL,
        Name nvarchar(260) NULL,
        CreatedAt datetime2 NOT NULL);
    CREATE INDEX IX_OrderLinks_OrderRecordId ON OrderLinks(OrderRecordId);
    IF COL_LENGTH('OrderRecords', 'DownloadUrl') IS NOT NULL
    BEGIN
        EXEC('INSERT INTO OrderLinks (OrderRecordId, Url, CreatedAt) SELECT Id, DownloadUrl, COALESCE(UpdatedAt, CreatedAt) FROM OrderRecords WHERE DownloadUrl <> '''' ORDER BY Id');
        IF COL_LENGTH('OrderRecords', 'DownloadName') IS NOT NULL
            EXEC('UPDATE l SET Name = r.DownloadName FROM OrderLinks l JOIN OrderRecords r ON r.Id = l.OrderRecordId');
    END
    COMMIT;
END
IF COL_LENGTH('OrderLinks', 'NotifyPending') IS NULL
    ALTER TABLE OrderLinks ADD NotifyPending bit NOT NULL CONSTRAINT DF_OrderLinks_NotifyPending DEFAULT 0;
IF COL_LENGTH('OrderRecords', 'ShareToken') IS NULL
BEGIN
    ALTER TABLE OrderRecords ADD ShareToken nvarchar(32) NULL,
        ShareCreatedAt datetime2 NULL,
        SharePrice bit NOT NULL CONSTRAINT DF_OrderRecords_SharePrice DEFAULT 0,
        ShareDownload bit NOT NULL CONSTRAINT DF_OrderRecords_ShareDownload DEFAULT 1,
        ShareViews int NOT NULL CONSTRAINT DF_OrderRecords_ShareViews DEFAULT 0,
        ShareLastView datetime2 NULL;
    EXEC('CREATE UNIQUE INDEX IX_OrderRecords_ShareToken ON OrderRecords(ShareToken) WHERE ShareToken IS NOT NULL');
END
-- Siparişe özel linkin geçerlilik süresi (boş = süresiz)
IF COL_LENGTH('OrderRecords', 'ShareExpiresAt') IS NULL
    ALTER TABLE OrderRecords ADD ShareDays int NULL, ShareExpiresAt datetime2 NULL;
-- Altın kârı: siparişte satış milyemi (gerçek milyem + fire payı), Ayarlar'da fire payı
IF COL_LENGTH('OrderRecords', 'AltinSatisMilyem') IS NULL
    ALTER TABLE OrderRecords ADD AltinSatisMilyem decimal(18,0) NULL;
IF COL_LENGTH('Settings', 'AltinFirePayi') IS NULL
    ALTER TABLE Settings ADD AltinFirePayi decimal(18,0) NULL;
-- Altın kârı: siparişte işçilik payı (milyem)
IF COL_LENGTH('OrderRecords', 'AltinIscilikMilyem') IS NULL
    ALTER TABLE OrderRecords ADD AltinIscilikMilyem decimal(18,0) NULL;
-- Sipariş fotoğrafı: müşteri klasöründeki filigranlı kopya ve orijinal
IF COL_LENGTH('OrderRecords', 'PhotoFile') IS NULL
BEGIN
    ALTER TABLE OrderRecords ADD PhotoFile nvarchar(260) NULL, PhotoOriginal nvarchar(260) NULL;
    CREATE INDEX IX_OrderRecords_ImagePath ON OrderRecords(ImagePath);
END
-- Yıl Sonu Raporu: kapatılan yılın raporu, kapanış anındaki haliyle
IF OBJECT_ID('YearReports') IS NULL
    CREATE TABLE YearReports (
        Year int NOT NULL CONSTRAINT PK_YearReports PRIMARY KEY,
        Json nvarchar(max) NOT NULL,
        CreatedAt datetime2 NOT NULL);
-- Ekstre arşivi: indirilen / gönderilen hesap ekstreleri (dosyalar App_Data/HesapEkstreleri altında)
IF OBJECT_ID('StatementArchives') IS NULL
BEGIN
    CREATE TABLE StatementArchives (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_StatementArchives PRIMARY KEY,
        CustomerId int NOT NULL CONSTRAINT FK_StatementArchives_Customers_CustomerId REFERENCES Customers(Id) ON DELETE CASCADE,
        [File] nvarchar(400) NOT NULL,
        Actions nvarchar(60) NOT NULL,
        Size bigint NOT NULL,
        CreatedAt datetime2 NOT NULL);
    CREATE INDEX IX_StatementArchives_CustomerId ON StatementArchives(CustomerId);
END
-- Şifre deneme sınırı: 3 hatalı denemede hesap 15 dakika kilitlenir
IF COL_LENGTH('Users', 'LoginFails') IS NULL
    ALTER TABLE Users ADD LoginFails int NOT NULL CONSTRAINT DF_Users_LoginFails DEFAULT 0, LoginLockedUntil datetime2 NULL;
IF COL_LENGTH('Customers', 'LoginFails') IS NULL
    ALTER TABLE Customers ADD LoginFails int NOT NULL CONSTRAINT DF_Customers_LoginFails DEFAULT 0, LoginLockedUntil datetime2 NULL;");
    }
    // Müşteri klasörü düzeninden önce yüklenmiş 3B dosyalar yerlerine taşınır (bir kez; taşınamayan sonraki açılışta denenir)
    try { await scope.ServiceProvider.GetRequiredService<OrderFileService>().MoveOldAsync(); }
    catch (Exception ex) { app.Logger.LogError(ex, "3B dosyalar müşteri klasörlerine taşınamadı"); }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// Sayılar formdan nokta ile gelir (input type=number); ekranda Türkçe biçim Fmt sınıfıyla yapılır.
var invariant = CultureInfo.InvariantCulture;
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(invariant),
    SupportedCultures = new[] { invariant },
    SupportedUICultures = new[] { invariant }
});

// Geliştirmede kapalı: telefon yerel ağdan http://<bilgisayar-ip>:5180 ile girer, https sertifikası yalnızca localhost için geçerli
if (!app.Environment.IsDevelopment())
    app.UseHttpsRedirection();
app.UseResponseCompression();
// Adresinde sürüm (?v=, asp-append-version) olan dosyalar değişince adresi de değişir: tarayıcı her sayfa geçişinde yeniden sormasın.
// Elle verilen kısa sürümler (viewer3d.js "?v=3") hariç: artırılması unutulursa eski kopya kalıcı olmasın
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c =>
    {
        if (c.Context.Request.Query["v"].ToString().Length > 20) c.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
    }
});
// Sol menü sayfaları önceden hazırlar (site.js fmPrepare). Kayıt / silme sonrası bu kopyalar eskir: tarayıcıya attırılır,
// yoksa yönlendirmede güncel sayfa yerine eski kopya açılabiliyor (yeni kayıt ve bildirim balonu görünmüyordu).
app.Use((ctx, next) =>
{
    if (HttpMethods.IsPost(ctx.Request.Method))
        ctx.Response.Headers["Clear-Site-Data"] = "\"prefetchCache\", \"prerenderCache\"";
    return next();
});
// Bulunamayan sayfa boş kalmasın: yalnız tarayıcıda açılan sayfalarda (arka plan istekleri kendi hata mesajını gösterir)
app.UseWhen(ctx => HttpMethods.IsGet(ctx.Request.Method)
        && ctx.Request.Headers.Accept.ToString().Contains("text/html")
        && !ctx.Request.Headers.ContainsKey("X-Modal") && !ctx.Request.Headers.ContainsKey("X-Requested-With"),
    b => b.UseStatusCodePagesWithReExecute("/Home/Error", "?code={0}"));
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();