using Microsoft.EntityFrameworkCore;
using TodoApi.Data;
using TodoApi.Hubs;
using TodoApi.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllers();

// Configure PostgreSQL connection
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Host=localhost;Port=5432;Database=apinet;Username=apinet;Password=apinet";
builder.Services.AddDbContext<TodoContext>(options =>
    options.UseNpgsql(connectionString));

// Configure SignalR with MessagePack protocol
builder.Services.AddSignalR()
    .AddMessagePackProtocol();

// Register game services
builder.Services.AddSingleton<RoomManager>();

// Configure Swagger/OpenAPI
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new()
    {
        Title = "Todo & Game API",
        Version = "v1",
        Description = "A Todo List API and Board Game Platform built with ASP.NET Core, PostgreSQL, and SignalR"
    });
});

var app = builder.Build();

// Configure Swagger for all environments
app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "Todo API v1");
    c.RoutePrefix = string.Empty; // Set Swagger UI at the app's root
});

// Apply database migrations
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
}

// Add health check endpoint
app.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow }));

app.UseAuthorization();
app.MapControllers();

// Map SignalR hub
app.MapHub<GameHub>("/game-hub");

var logger = app.Services.GetRequiredService<ILogger<Program>>();
logger.LogInformation("Todo & Game API started successfully!");
logger.LogInformation("Swagger UI available at: /");
logger.LogInformation("Health check available at: /health");
logger.LogInformation("Game WebSocket hub available at: /game-hub");

app.Run();
