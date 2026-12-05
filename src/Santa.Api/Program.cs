using Santa.Api;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddMemoryCache();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddSingleton<SecretSantaDrawService>();
builder.Services.AddScoped<SantaGroupService>();
builder.Services.AddScoped<AnonymousChatService>();
builder.Services.AddScoped<AppNotificationService>();
builder.Services.AddScoped<AccountDeletionService>();
builder.Services.AddScoped<EmailOutboxService>();
builder.Services.AddScoped<EmailTestService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddSingleton<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
builder.Services.AddHttpClient<INotificationClient, PythonNotificationClient>(httpClient =>
    httpClient.Timeout = TimeSpan.FromSeconds(5));

var jwtSigningKey = builder.Configuration["JWT_SIGNING_KEY"] ?? builder.Configuration["Jwt:SigningKey"];
if (string.IsNullOrWhiteSpace(jwtSigningKey) || Encoding.UTF8.GetByteCount(jwtSigningKey) < 32)
{
    throw new InvalidOperationException("Задайте JWT_SIGNING_KEY длиной не менее 32 байт.");
}

var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "Santa.Api";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "Santa.Web";
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSigningKey));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                if (!Guid.TryParse(
                    context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier),
                    out var userId))
                {
                    context.Fail("Токен не связан с аккаунтом.");
                    return;
                }

                var santaDbContext = context.HttpContext.RequestServices.GetRequiredService<SantaDbContext>();
                var accountExists = await santaDbContext.UserAccounts
                    .AnyAsync(account => account.Id == userId, context.HttpContext.RequestAborted);
                if (!accountExists)
                {
                    context.Fail("Аккаунт удалён.");
                }
            }
        };
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtAudience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddSingleton(new JwtTokenService(signingKey, jwtIssuer, jwtAudience));

var frontendOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddPolicy("frontend", policy =>
{
    if (frontendOrigins.Length > 0)
    {
        policy.WithOrigins(frontendOrigins);
    }

    policy.AllowAnyHeader().AllowAnyMethod();
}));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var connectionString = builder.Configuration.GetConnectionString("Santa");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("Укажите строку подключения к базе данных Santa в настройках.");
}

builder.Services.AddDbContext<SantaDbContext>(options =>
    options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 0, 36))));
builder.Services.AddHostedService<SantaScheduler>();

var app = builder.Build();
if (!app.Services.GetRequiredService<IEmailSender>().IsConfigured)
{
    app.Logger.LogWarning("SMTP is not configured; email notifications will remain queued.");
}

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<SantaDbContext>();
    dbContext.Database.Migrate();
}

app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseCors("frontend");
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();

public partial class Program;
