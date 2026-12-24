using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using TodoApi.Auth;
using TodoApi.Data;
using TodoApi.Hubs;
using TodoApi.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
        options.JsonSerializerOptions.UnmappedMemberHandling =
            System.Text.Json.Serialization.JsonUnmappedMemberHandling.Skip;
    });

// Low-bandwidth clients: compress JSON responses and accept gzip/brotli
// request bodies (Content-Encoding). Clients learn they may compress uploads
// from the X-Accept-Request-Encoding response header added below.
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
    options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
});
builder.Services.AddRequestDecompression();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyHeader()
            .AllowAnyMethod()
            .AllowAnyOrigin()
            .WithExposedHeaders("ETag", "X-Accept-Request-Encoding"));
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Host=localhost;Port=5432;Database=apinet;Username=apinet;Password=apinet";
builder.Services.AddDbContext<TodoContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddIdentityCore<IdentityUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 8;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireDigit = false;
    })
    .AddEntityFrameworkStores<TodoContext>()
    .AddDefaultTokenProviders();

var jwtKey = builder.Configuration["Jwt:Key"] ?? "dev-only-change-me-please-use-32chars!!";
var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "apinet";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "solo-leveling";

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew = TimeSpan.FromMinutes(1),
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddScoped<JwtTokenService>();

builder.Services.AddSignalR()
    .AddMessagePackProtocol();

builder.Services.AddSingleton<RoomManager>();
// IRL Quest content packs: a git clone at Content:Root (see README).
builder.Services.AddSingleton<ContentPackStore>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new()
    {
        Title = "Todo & Game API",
        Version = "v1",
        Description = "A Todo List API and Board Game Platform built with ASP.NET Core, PostgreSQL, and SignalR"
    });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "JWT Authorization header using the Bearer scheme.",
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" },
            },
            Array.Empty<string>()
        },
    });
    // Controllers declare nested request DTOs with the same name (e.g. UpdateSharingRequest),
    // so prefix nested types with their declaring type to keep schema ids unique.
    c.CustomSchemaIds(SchemaId);

    static string SchemaId(Type t)
    {
        var name = t.IsGenericType
            ? $"{t.Name[..t.Name.IndexOf('`')]}Of{string.Join("And", t.GetGenericArguments().Select(SchemaId))}"
            : t.Name;
        return t.IsNested ? SchemaId(t.DeclaringType!) + name : name;
    }
});

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "Todo API v1");
    c.RoutePrefix = string.Empty;
});

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<TodoContext>();
    var dbLogger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    try
    {
        dbLogger.LogInformation("Applying database migrations...");
        db.Database.Migrate();
        dbLogger.LogInformation("Database ready!");
    }
    catch (Exception ex)
    {
        dbLogger.LogError(ex, "Failed to migrate database");
        throw;
    }

    if (app.Environment.IsDevelopment())
    {
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var email = app.Configuration["DevAccount:Email"] ?? "developer@solo.local";
        var password = app.Configuration["DevAccount:Password"] ?? "Developer123!";
        var existing = users.FindByEmailAsync(email).GetAwaiter().GetResult();
        if (existing == null)
        {
            var created = users.CreateAsync(new IdentityUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
            }, password).GetAwaiter().GetResult();
            if (created.Succeeded)
            {
                dbLogger.LogInformation("Seeded developer account {Email}", email);
            }
            else
            {
                dbLogger.LogWarning(
                    "Could not seed developer account: {Errors}",
                    string.Join("; ", created.Errors.Select(e => e.Description)));
            }
        }
    }
}

app.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow }));

app.UseResponseCompression();
app.UseRequestDecompression();
app.Use((context, next) =>
{
    context.Response.Headers["X-Accept-Request-Encoding"] = "gzip, br";
    return next();
});
app.UseCors();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<GameHub>("/game-hub");
app.MapGet("/u/{handle}", (string handle) => Results.File(
    Path.Combine(app.Environment.WebRootPath, "u.html"), "text/html"));
app.MapGet("/g/{code}", (string code) => Results.File(
    Path.Combine(app.Environment.WebRootPath, "g.html"), "text/html"));
app.MapGet("/f/{code}", (string code) => Results.File(
    Path.Combine(app.Environment.WebRootPath, "f.html"), "text/html"));

var logger = app.Services.GetRequiredService<ILogger<Program>>();
logger.LogInformation("Todo & Game API started successfully!");
logger.LogInformation("Swagger UI available at: /");
logger.LogInformation("Health check available at: /health");
logger.LogInformation("Game WebSocket hub available at: /game-hub");

app.Run();
