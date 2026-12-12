//using System.Security.Claims;
//using System.Text;
//using System.Text.Json.Serialization;
//using KirubaGST.Api.Auth;
//using KirubaGST.Infrastructure;
//using KirubaGST.Infrastructure.Services;
//using Microsoft.AspNetCore.Authentication.JwtBearer;
//using Microsoft.AspNetCore.Identity;
//using Microsoft.EntityFrameworkCore;
//using Microsoft.IdentityModel.Tokens;

//var builder = WebApplication.CreateBuilder(args);

//var connectionString = builder.Configuration.GetConnectionString("Default")
//    ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");
//builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));

//builder.Services.AddIdentityCore<ApplicationUser>(o =>
//{
//    o.Password.RequiredLength = 10;
//    o.Password.RequireDigit = true;
//    o.Password.RequireUppercase = true;
//    o.Password.RequireLowercase = true;
//    o.Password.RequireNonAlphanumeric = false;
//    o.User.RequireUniqueEmail = false;
//    o.Lockout.AllowedForNewUsers = true;
//    o.Lockout.MaxFailedAccessAttempts = 5;
//    o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
//})
//    .AddRoles<IdentityRole>()
//    .AddEntityFrameworkStores<AppDbContext>()
//    .AddSignInManager();

//var jwt = builder.Configuration.GetSection("Jwt");
//var jwtKey = jwt["Key"];
//if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32)
//    throw new InvalidOperationException("Jwt:Key must be set and at least 32 characters long.");

//builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
//    .AddJwtBearer(o =>
//    {
//        o.TokenValidationParameters = new TokenValidationParameters
//        {
//            ValidateIssuer = true,
//            ValidIssuer = jwt["Issuer"],
//            ValidateAudience = true,
//            ValidAudience = jwt["Audience"],
//            ValidateLifetime = true,
//            ValidateIssuerSigningKey = true,
//            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
//            NameClaimType = ClaimTypes.Name,
//            RoleClaimType = ClaimTypes.Role,
//            ClockSkew = TimeSpan.FromMinutes(1)
//        };
//        o.Events = new JwtBearerEvents
//        {
//            // A disabled or deleted user loses access on the next request, even with an unexpired token.
//            OnTokenValidated = async ctx =>
//            {
//                var userId = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
//                var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
//                var active = userId is not null &&
//                    await db.Users.AnyAsync(u => u.Id == userId && u.IsActive);
//                if (!active) ctx.Fail("User is inactive or no longer exists.");
//            }
//        };
//    });
//builder.Services.AddAuthorization();

//builder.Services.AddControllers()
//    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
//builder.Services.AddOpenApi();
//builder.Services.AddHttpContextAccessor();
//builder.Services.AddScoped<AccessService>();
//builder.Services.AddScoped<AuditService>();
//builder.Services.AddScoped<BooksMonthService>();
//builder.Services.AddScoped<TokenService>();

//builder.Services.AddCors(o => o.AddPolicy("frontend-dev", p => p
//    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
//    .AllowAnyHeader()
//    .AllowAnyMethod()));

//var app = builder.Build();

//using (var scope = app.Services.CreateScope())
//{
//    await DbInitializer.InitializeAsync(scope.ServiceProvider, builder.Configuration);
//}

//if (app.Environment.IsDevelopment())
//{
//    app.MapOpenApi();
//    app.UseCors("frontend-dev");
//}

//app.UseAuthentication();
//app.UseAuthorization();
//app.MapControllers();

//app.Run();



using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
using KirubaGST.Api.Auth;
using KirubaGST.Infrastructure;
using KirubaGST.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Render PORT configuration
var port = Environment.GetEnvironmentVariable("PORT") ?? "10000";
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

// PostgreSQL connection
var connectionString = builder.Configuration
    .GetConnectionString("Default")
    ?? throw new InvalidOperationException(
        "ConnectionStrings:Default is not configured.");

builder.Services.AddDbContext<AppDbContext>(
    o => o.UseNpgsql(connectionString));

// Identity
builder.Services.AddIdentityCore<ApplicationUser>(o =>
{
    o.Password.RequiredLength = 10;
    o.Password.RequireDigit = true;
    o.Password.RequireUppercase = true;
    o.Password.RequireLowercase = true;
    o.Password.RequireNonAlphanumeric = false;

    o.User.RequireUniqueEmail = false;

    o.Lockout.AllowedForNewUsers = true;
    o.Lockout.MaxFailedAccessAttempts = 5;
    o.Lockout.DefaultLockoutTimeSpan =
        TimeSpan.FromMinutes(15);
})
.AddRoles<IdentityRole>()
.AddEntityFrameworkStores<AppDbContext>()
.AddSignInManager();

// JWT
var jwt = builder.Configuration.GetSection("Jwt");
var jwtKey = jwt["Key"];

if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32)
{
    throw new InvalidOperationException(
        "Jwt:Key must be set and at least 32 characters long.");
}

builder.Services.AddAuthentication(
    JwtBearerDefaults.AuthenticationScheme)
.AddJwtBearer(o =>
{
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = jwt["Issuer"],

        ValidateAudience = true,
        ValidAudience = jwt["Audience"],

        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,

        IssuerSigningKey = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(jwtKey)),

        NameClaimType = ClaimTypes.Name,
        RoleClaimType = ClaimTypes.Role,
        ClockSkew = TimeSpan.FromMinutes(1)
    };

    o.Events = new JwtBearerEvents
    {
        OnTokenValidated = async ctx =>
        {
            var userId = ctx.Principal?
                .FindFirstValue(ClaimTypes.NameIdentifier);

            var db = ctx.HttpContext.RequestServices
                .GetRequiredService<AppDbContext>();

            var active = userId is not null &&
                await db.Users.AnyAsync(
                    u => u.Id == userId && u.IsActive);

            if (!active)
                ctx.Fail("User is inactive or no longer exists.");
        }
    };
});

builder.Services.AddAuthorization();

// Controllers
builder.Services.AddControllers()
    .AddJsonOptions(o =>
        o.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter()));

builder.Services.AddOpenApi();
builder.Services.AddHttpContextAccessor();

// Services
builder.Services.AddScoped<AccessService>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<BooksMonthService>();
builder.Services.AddScoped<TokenService>();

// CORS - Development and Production
builder.Services.AddCors(o =>
{
    o.AddPolicy("frontend", p =>
    {
        var origins = builder.Configuration
            .GetSection("Cors:Origins")
            .Get<string[]>() ?? [];

        p.WithOrigins(origins)
         .AllowAnyHeader()
         .AllowAnyMethod();
    });
});

var app = builder.Build();

// Database initialization
using (var scope = app.Services.CreateScope())
{
    await DbInitializer.InitializeAsync(
        scope.ServiceProvider,
        builder.Configuration);
}

// OpenAPI only in development
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Health check
app.MapGet("/", () => Results.Ok(new
{
    status = "Running",
    message = "KirubaGST API is running"
}));

app.MapGet("/health", () => Results.Ok(new
{
    status = "Healthy"
}));

// Middleware
app.UseCors("frontend");

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
