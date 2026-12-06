using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Santa.Api;

const string CorsPolicyName = "frontend";
const int MinimumJwtKeyBytes = 32;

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
builder.Services.AddSingleton<TelegramBotRuntime>();
builder.Services.AddSingleton<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
builder.Services.AddHttpClient<INotificationClient, WebhookNotificationClient>(httpClient =>
    httpClient.Timeout = TimeSpan.FromSeconds(5));

ConfigureJwtAuthentication(builder);

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
if (allowedOrigins.Length > 0)
{
    builder.Services.AddCors(options => options.AddPolicy(CorsPolicyName, policy =>
        policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod()));
}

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
builder.Services.AddHostedService<TelegramBotHostedService>();

var app = builder.Build();
if (!app.Services.GetRequiredService<IEmailSender>().IsConfigured)
{
    app.Logger.LogWarning("SMTP is not configured; email notifications will remain queued.");
}

using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<SantaDbContext>().Database.Migrate();
}

app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.Use((context, next) =>
{
    if (context.Request.Host.HasValue)
    {
        var scheme = context.Request.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? context.Request.Scheme;
        if (scheme is "http" or "https")
        {
            context.RequestServices.GetRequiredService<TelegramBotRuntime>()
                .RecordPublicOrigin($"{scheme}://{context.Request.Host.Value}");
        }
    }

    return next();
});
if (allowedOrigins.Length > 0)
{
    app.UseCors(CorsPolicyName);
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();

static void ConfigureJwtAuthentication(WebApplicationBuilder builder)
{
    var rawSigningKey = builder.Configuration["JWT_SIGNING_KEY"] ?? builder.Configuration["Jwt:SigningKey"];
    if (string.IsNullOrWhiteSpace(rawSigningKey) || Encoding.UTF8.GetByteCount(rawSigningKey) < MinimumJwtKeyBytes)
    {
        throw new InvalidOperationException("Задайте JWT_SIGNING_KEY длиной не менее 32 байт.");
    }

    var issuer = builder.Configuration["Jwt:Issuer"] ?? "Santa.Api";
    var audience = builder.Configuration["Jwt:Audience"] ?? "Santa.Web";
    var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(rawSigningKey));

    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.Events = new JwtBearerEvents
            {
                // Отзываем доступ сразу после удаления аккаунта, не дожидаясь истечения срока жизни JWT.
                OnTokenValidated = async context =>
                {
                    if (!Guid.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                    {
                        context.Fail("Токен не связан с аккаунтом.");
                        return;
                    }

                    var dbContext = context.HttpContext.RequestServices.GetRequiredService<SantaDbContext>();
                    var accountExists = await dbContext.UserAccounts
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
                ValidIssuer = issuer,
                ValidateAudience = true,
                ValidAudience = audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = signingKey,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30)
            };
        });

    builder.Services.AddAuthorization();
    builder.Services.AddSingleton(new JwtTokenService(signingKey, issuer, audience));
}

public partial class Program;
