using PokerApp.Components;
using PokerApp.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PokerApp.Data;
using PokerApp.Models;
using Microsoft.AspNetCore.ResponseCompression;
using PokerApp.Hubs;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddSingleton<PokerLogic>();
builder.Services.AddSingleton<PokerTableService>();
builder.Services.AddRazorPages();
builder.Services.AddCascadingAuthenticationState();
var connectionString = builder.Configuration
    .GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("DefaultConnection is not configured.");

builder.Services.AddDbContextFactory<AppDbContext>(options =>
    options.UseSqlite(connectionString));

builder.Services
    .AddDefaultIdentity<IdentityUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.User.RequireUniqueEmail = false;
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
    })
    .AddEntityFrameworkStores<AppDbContext>();

builder.Services.AddSignalR();

builder.Services.AddResponseCompression(opts =>
{
   opts.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
       [ "application/octet-stream" ]);
});

var app = builder.Build();

app.UseResponseCompression();
app.MapHub<ChatHub>("/chathub");
app.MapHub<PokerHub>("/pokerhub");

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapRazorPages();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapPost("/auth/login", async (
    HttpContext context,
    SignInManager<IdentityUser> signInManager) =>
{
    var form = await context.Request.ReadFormAsync(context.RequestAborted);
    var username = form["Username"].ToString().Trim();
    var password = form["Password"].ToString();

    if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        return Results.Redirect("/login?error=invalid");

    var result = await signInManager.PasswordSignInAsync(
        username,
        password,
        isPersistent: false,
        lockoutOnFailure: true);

    return result.Succeeded
        ? Results.LocalRedirect("/home")
        : Results.Redirect("/login?error=invalid");
});

app.MapPost("/auth/register", async (
    HttpContext context,
    UserManager<IdentityUser> userManager) =>
{
    var form = await context.Request.ReadFormAsync(context.RequestAborted);
    var username = form["Username"].ToString().Trim();
    var password = form["Password"].ToString();
    var confirmation = form["ConfirmPassword"].ToString();

    if (string.IsNullOrWhiteSpace(username)
        || string.IsNullOrEmpty(password)
        || password != confirmation)
    {
        return Results.Redirect("/register?error=invalid");
    }

    var user = new IdentityUser { UserName = username };
    var result = await userManager.CreateAsync(user, password);

    if (result.Succeeded)
        return Results.Redirect("/login?registered=1");

    var error = result.Errors.Any(error => error.Code == "DuplicateUserName")
        ? "username-taken"
        : result.Errors.Any(error => error.Code == "InvalidUserName")
            ? "username-invalid"
            : result.Errors.Any(error => error.Code.StartsWith("Password", StringComparison.Ordinal))
                ? "password"
                : "failed";

    return Results.Redirect($"/register?error={error}");
});

app.MapGet("/", () => Results.Redirect("/login"));

app.Run();
