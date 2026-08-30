using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using StayEasy.Core.Entities;
using StayEasy.Core.Interfaces;
using StayEasy.Infrastructure.Data;
using StayEasy.Infrastructure.Security;

var builder = WebApplication.CreateBuilder(args);

// --- Configuration ---
var connectionString = builder.Configuration.GetConnectionString("StayEasyDb");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("Connection string 'StayEasyDb' is not configured.");
}

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection("Jwt"));

var jwtSigningKey = builder.Configuration["Jwt:SigningKey"];
if (string.IsNullOrWhiteSpace(jwtSigningKey))
{
    throw new InvalidOperationException("Jwt:SigningKey is not configured.");
}
var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "StayEasy";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "StayEasyClient";

// --- Services ---
builder.Services.AddDbContext<StayEasyDbContext>(options =>
    options.UseSqlServer(connectionString));

builder.Services.AddScoped<IBookingService, StayEasy.Infrastructure.Services.BookingService>();
builder.Services.AddScoped<JwtTokenGenerator>();

builder.Services.AddControllers();
builder.Services.AddOpenApi();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtAudience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});

var app = builder.Build();

// --- Migrate + seed on startup ---
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<StayEasyDbContext>();
    db.Database.Migrate();

    if (!db.Rooms.Any())
    {
        db.Rooms.AddRange(
            new Room { RoomNumber = "101", RoomType = "Single", NightlyRate = 60m },
            new Room { RoomNumber = "102", RoomType = "Single", NightlyRate = 60m },
            new Room { RoomNumber = "201", RoomType = "Double", NightlyRate = 95m },
            new Room { RoomNumber = "202", RoomType = "Double", NightlyRate = 95m },
            new Room { RoomNumber = "301", RoomType = "Suite", NightlyRate = 180m }
        );
        db.SaveChanges();
    }
}

// --- Pipeline ---
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseCors();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

public partial class Program { }
