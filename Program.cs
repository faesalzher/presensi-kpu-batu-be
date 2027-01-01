using Application.Common.Exceptions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using presensi_kpu_batu_be.Modules.AttendanceModule;
using presensi_kpu_batu_be.Modules.GoogleDriveModule;
using presensi_kpu_batu_be.Modules.StatisticModule;
using presensi_kpu_batu_be.Modules.SystemSettingModule.GeneralSetting;
using presensi_kpu_batu_be.Modules.UserModule;
using presensi_kpu_batu_be.Modules.TunjanganModule;
using System.Text;
using presensi_kpu_batu_be.Modules.SystemSettingModule;
using presensi_kpu_batu_be.Modules.PushNotificationModule;
using presensi_kpu_batu_be.Modules.PerformanceModule;
using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;

// === FIX WAJIB UNTUK SUPABASE POOLER ===
// Matikan prepared statements di Npgsql (ini penyebab API lambat panggilan kedua)
AppContext.SetSwitch("Npgsql.DisableBackendStatementPreparation", true);
// =========================================

var builder = WebApplication.CreateBuilder(args);

// Konfigurasi file
builder.Configuration
       .SetBasePath(Directory.GetCurrentDirectory())
       .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
       .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true)
       .AddEnvironmentVariables();


// ======================================================
// 🔥 FIREBASE ADMIN SDK (FINAL & AMAN)
// ======================================================
var firebaseCredPath = Environment.GetEnvironmentVariable("GOOGLE_APPLICATION_CREDENTIALS");

if (string.IsNullOrWhiteSpace(firebaseCredPath))
{
    throw new InvalidOperationException(
        "GOOGLE_APPLICATION_CREDENTIALS belum diset. Firebase tidak bisa jalan."
    );
}

if (!File.Exists(firebaseCredPath))
{
    throw new FileNotFoundException(
        $"Firebase service account file tidak ditemukan: {firebaseCredPath}"
    );
}

FirebaseApp.Create(new AppOptions
{
    Credential = GoogleCredential.FromFile(firebaseCredPath)
});

Console.WriteLine($"[Firebase] Initialized using {firebaseCredPath}");

// Ambil connection string
var connectionString = Environment.GetEnvironmentVariable("DB_CONNECTION")
                       ?? builder.Configuration.GetConnectionString("DefaultConnection");

var port = Environment.GetEnvironmentVariable("PORT") ?? "10000";
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

// Controller + Swagger
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Description = "Masukkan JWT Supabase. Format: Bearer {token}",
        Name = "Authorization",
        In = Microsoft.OpenApi.Models.ParameterLocation.Header,
        Type = Microsoft.OpenApi.Models.SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
    });

    c.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
    {
        {
            new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Reference = new Microsoft.OpenApi.Models.OpenApiReference
                {
                    Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            new string[] {}
        }
    });
});

// CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFE", policy =>
    {
        policy
            //.WithOrigins(
            //"http://localhost:5173",
            //"https://localhost:5173",
            //"https://absensi-test-one-fe.vercel.app",
            //"https://presensi-kpu-batu.vercel.app",
            //"http://160.19.166.186",
            //"https://presensi-kpu-kota-batu.online"
            //)
            .AllowAnyOrigin()
            .AllowAnyHeader()
            .AllowAnyMethod();
            //.AllowCredentials();

    });
});

// === DATABASE (DIPERBAIKI UNTUK SUPABASE POOLER) ===
builder.Services.AddDbContext<AppDbContext>(options =>
{
    options.UseNpgsql(
        connectionString,
        npgsqlOptions =>
        {
            npgsqlOptions.EnableRetryOnFailure(
                maxRetryCount: 5,
                maxRetryDelay: TimeSpan.FromSeconds(10),
                errorCodesToAdd: null
            );
            npgsqlOptions.CommandTimeout(30);
            npgsqlOptions.SetPostgresVersion(new Version(15, 1));
        }
    );

    options.EnableServiceProviderCaching(true);
    options.EnableThreadSafetyChecks(false);

    //// Default: NoTracking supaya query ringan dan cepat
    //options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
});

// === JWT AUTH ===
var jwtSecret = builder.Configuration["Supabase:JwtSecret"];
if (string.IsNullOrEmpty(jwtSecret))
{
    Console.WriteLine("WARNING: Supabase:JwtSecret is missing in configuration!");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false; // biar 'sub' tetap sub

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret ?? string.Empty))
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                var auth = ctx.Request.Headers["Authorization"].ToString();
                Console.WriteLine("[Jwt] OnMessageReceived: " +
                                  (string.IsNullOrEmpty(auth) ? "<none>" :
                                  auth.Length > 200 ? auth[..200] + "..." : auth));
                return Task.CompletedTask;
            },
            OnAuthenticationFailed = ctx =>
            {
                Console.WriteLine("[Jwt] AuthenticationFailed: " + ctx.Exception?.Message);
                return Task.CompletedTask;
            },
            OnTokenValidated = ctx =>
            {
                Console.WriteLine("[Jwt] Token validated.");
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddHttpContextAccessor();
//daftarkan interface dan service
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IAttendanceService, AttendanceService>();
builder.Services.AddScoped<IDepartmentService, DepartmentService>();
builder.Services.AddScoped<ILeaveRequestService, LeaveRequestService>();
builder.Services.AddScoped<IGeneralSettingService, GeneralSettingService>();
builder.Services.AddScoped<ITimeProviderService, TimeProviderService>();
builder.Services.AddScoped<IDeviceAnalyticsService, DeviceAnalyticsService>();
builder.Services.AddScoped<IDeviceAnalyticsQueryService, DeviceAnalyticsQueryService>();
builder.Services.AddScoped<IStatisticService, StatisticService>();
builder.Services.AddScoped<IGoogleDriveService, GoogleDriveService>();
builder.Services.AddScoped<ITunjanganService, TunjanganService>();
builder.Services.AddScoped<ISchedulerService, SchedulerService>();
builder.Services.AddScoped<IPushNotificationService, PushNotificationService>();
builder.Services.AddScoped<IPerformanceService, PerformanceService>();
builder.Services.AddScoped<presensi_kpu_batu_be.Modules.RevisionModule.IRevisionService, presensi_kpu_batu_be.Modules.RevisionModule.RevisionService>();
builder.Services.AddScoped<PushSenderService>();

var app = builder.Build();

//catch exception globally
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exception =
            context.Features.Get<IExceptionHandlerFeature>()?.Error;

        context.Response.ContentType = "application/json";

        context.Response.StatusCode = exception switch
        {
            BadRequestException => StatusCodes.Status400BadRequest,
            NotFoundException => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status500InternalServerError
        };

        await context.Response.WriteAsJsonAsync(new
        {
            message = exception?.Message
        });
    });
});

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(
        Path.Combine(Directory.GetCurrentDirectory(), "uploads")),
    RequestPath = "/uploads"
});

// Swagger dev only
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseCors("AllowFE");

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
