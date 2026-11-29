using Community.API.Hubs;
using Community.API.RealTime;
using Community.Application;
using Community.Application.Interfaces;
using Community.Infrastructure;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddOpenApi();
builder.Services.AddControllers();

// swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// SignalR realtime cho bài viết/bình luận (hub tại /hubs/community)
builder.Services.AddSignalR();

// CORS — origin đọc từ cấu hình (Cors__AllowedOrigins); SignalR cần AllowCredentials
const string CorsPolicy = "DevRadarCors";
// Đọc danh sách origin từ cấu hình: Cors__AllowedOrigins="https://a.com,https://b.com"
// (hoặc dạng mảng Cors__AllowedOrigins__0, __1...). Mặc định giữ origin dev cũ.
var corsRaw = builder.Configuration["Cors:AllowedOrigins"];
var corsOrigins = !string.IsNullOrWhiteSpace(corsRaw)
    ? corsRaw.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    : builder.Configuration.GetSection("Cors:AllowedOrigins").GetChildren()
        .Select(c => c.Value?.Trim())
        .Where(v => !string.IsNullOrEmpty(v))
        .Select(v => v!)
        .ToArray();
if (corsOrigins.Length == 0)
{
    corsOrigins = new[] { "http://localhost:3000", "http://localhost:5173" };
}
builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsPolicy, policy => policy
        .WithOrigins(corsOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials());
});

// Đăng ký Clean Architecture Layers
builder.Services.AddApplicationServices();
builder.Services.AddInfrastructureServices(builder.Configuration);

// Cầu realtime: Application gọi IRealTimeNotifier → SignalR (IHubContext là singleton)
builder.Services.AddSingleton<IRealTimeNotifier, SignalRNotifier>();

// Chạy HTTP nội bộ sau Nginx / Cloudflare Tunnel: tin X-Forwarded-* (chỉ trong mạng Docker nội bộ)
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
#pragma warning disable ASPDEPR005 // KnownNetworks bị đánh dấu obsolete từ .NET 10 nhưng vẫn hoạt động
    options.KnownNetworks.Clear();
#pragma warning restore ASPDEPR005
    options.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();

// Request logging: đặt ĐẦU pipeline để log mọi request kèm thời gian phản hồi
app.UseMiddleware<Community.API.Middleware.RequestLoggingMiddleware>();

app.UseMiddleware<Community.API.Middleware.ExceptionHandlingMiddleware>();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled"))
{
    app.UseSwagger();
    app.UseSwaggerUI();
    app.MapOpenApi();
}

app.UseCors(CorsPolicy);

// TLS được terminate ở Cloudflare/Nginx → mặc định KHÔNG redirect HTTPS trong container.
// Bật lại bằng HttpsRedirection__Enabled=true nếu service tự phục vụ HTTPS.
if (app.Configuration.GetValue("HttpsRedirection:Enabled", false))
{
    app.UseHttpsRedirection();
}

// Thứ tự bắt buộc: Authentication trước Authorization
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Auto-migrate database on startup
app.Services.MigrateDatabase();

// Hub realtime: /hubs/community (JWT qua ?access_token=... cho WebSocket)
app.MapHub<CommunityHub>("/hubs/community");
app.MapGet("/healthz", () => Results.Ok(new { status = "Healthy", service = "CommunityService", timestamp = DateTime.UtcNow }));

app.Run();
