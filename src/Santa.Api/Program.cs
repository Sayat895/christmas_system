using Santa.Api;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddSingleton<SecretSantaDrawService>();
builder.Services.AddScoped<SantaGroupService>();
builder.Services.AddHttpClient<INotificationClient, PythonNotificationClient>(httpClient =>
    httpClient.Timeout = TimeSpan.FromSeconds(5));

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
app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseCors("frontend");
app.UseAuthorization();
app.MapControllers();
app.Run();

public partial class Program;
