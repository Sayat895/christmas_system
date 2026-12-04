using Santa.Api;
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddSingleton<SecretSantaDrawService>();
builder.Services.AddScoped<SantaGroupService>();
builder.Services.AddHttpClient<INotificationClient, PythonNotificationClient>();
var connectionString = builder.Configuration.GetConnectionString("Santa") ?? "Server=localhost;Database=secret_santa;User=root;Password=";
builder.Services.AddDbContext<SantaDbContext>(options => options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 0, 36))));
builder.Services.AddHostedService<SantaScheduler>();

var app = builder.Build();
app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthorization();

app.MapControllers();

app.Run();

public partial class Program;

