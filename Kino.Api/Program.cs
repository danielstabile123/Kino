using System.Text;
using System.Text.Json.Serialization;
using Kino.Api;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

// Segredo do JWT NUNCA fica no repositório: use user-secrets (dev) ou variável de ambiente Jwt__Secret (produção)
var secret = cfg["Jwt:Secret"];
if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
    throw new InvalidOperationException(
        "Jwt:Secret não configurado (mínimo 32 caracteres). " +
        "Rode: dotnet user-secrets set \"Jwt:Secret\" \"<texto-aleatorio-longo>\"");

var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
builder.Services.AddSingleton(new JwtSettings(key, TimeSpan.FromHours(cfg.GetValue("Jwt:ExpiresHours", 8))));

var uploadDir = Path.GetFullPath(cfg["Uploads:Dir"] ?? "uploads");
Directory.CreateDirectory(uploadDir);
builder.Services.AddSingleton(new UploadSettings(uploadDir, 5 * 1024 * 1024));
builder.Services.AddSingleton(new Flags(cfg.GetValue("Dev:AllowFailureSimulation", false)));

var dbFile = Path.GetFullPath(cfg["Db:File"] ?? "data/kino.db");
Directory.CreateDirectory(Path.GetDirectoryName(dbFile)!);
builder.Services.AddDbContext<KinoDb>(o => o.UseSqlite($"Data Source={dbFile}"));

// Enums trafegam como texto ("Entrada", "Pago"...)
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        IssuerSigningKey = key,
        ValidateIssuerSigningKey = true,
        ValidateIssuer = false,
        ValidateAudience = false,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(1),
        NameClaimType = "name",
        RoleClaimType = "role",
    };
});
builder.Services.AddAuthorizationBuilder().AddPolicy("Admin", p => p.RequireRole("Admin"));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<KinoDb>();
    db.Database.EnsureCreated(); // cria o banco SQLite e as tabelas na primeira execução
    if (cfg.GetValue("Seed:Enabled", true)) Seed.Run(db, cfg);
}

app.UseExceptionHandler(b => b.Run(async ctx =>
{
    ctx.Response.StatusCode = 500;
    await ctx.Response.WriteAsJsonAsync(new { erro = "Erro interno." });
}));
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
AuthEndpoints.Map(app);
CadastrosEndpoints.Map(app);
MovimentacoesEndpoints.Map(app);
DividasEndpoints.Map(app);
SaldoEndpoints.Map(app);
ViagensEndpoints.Map(app);
FrotaEndpoints.Map(app);
DashboardEndpoints.Map(app);

app.Run();
public partial class Program { }
