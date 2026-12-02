using CommerceManager.Web.Auth;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();

builder.Services.AddHttpContextAccessor();
builder.Services.AddTransient<ApiBearerTokenHandler>();

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";

        options.Cookie.Name = "CommerceManager.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
    });

// Web:RequireLogin=true olunca (ortam değişkeni Web__RequireLogin) giriş yapmamış kullanıcılar tüm
// sayfalarda giriş sayfasına yönlendirilir. [AllowAnonymous] işaretli sayfalar (giriş sayfası,
// müşteri takip sayfası /takip/...) ve statik dosyalar açık kalır. Varsayılan KAPALI: mevcut davranış.
builder.Services.AddAuthorization(options =>
{
    if (string.Equals(builder.Configuration["Web:RequireLogin"], "true", StringComparison.OrdinalIgnoreCase))
        options.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();
});

builder.Services
    .AddHttpClient("api", client =>
    {
        client.BaseAddress = new Uri(
            builder.Configuration["Api:BaseUrl"] ??
            ("http" + "://localhost:5100/"));

        var apiKey = builder.Configuration["InternalApi:ApiKey"];

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        }
    })
    .AddHttpMessageHandler<ApiBearerTokenHandler>();

var app = builder.Build();

app.UseStaticFiles();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    "default",
    "{controller=Home}/{action=Index}/{id?}");

app.Run();
