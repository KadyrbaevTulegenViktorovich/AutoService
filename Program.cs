using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Security.Cryptography;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Text.Json;

Directory.SetCurrentDirectory(AppContext.BaseDirectory);
var data = Environment.GetEnvironmentVariable("AUTOSERVICE_DATA") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoServicePractice");
Directory.CreateDirectory(data);
var credentials = Path.Combine(data, "users.json");
string[] roles = ["Admin", "Analyst", "Operator"];
if (!File.Exists(credentials))
    File.WriteAllText(credentials, JsonSerializer.Serialize(roles.ToDictionary(r => r, r => Convert.ToHexString(RandomNumberGenerator.GetBytes(8))), new JsonSerializerOptions { WriteIndented = true }));
var users = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(credentials))!;
Console.WriteLine($"Учебные учётные записи: {credentials}");
var key = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5182");
builder.Services.AddDbContext<WorkshopDb>(o => o.UseSqlite(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(data, "workshop.db") }.ToString()));
builder.Services.AddScoped<EventRepository>();
builder.Services.AddScoped<Workshop>();
builder.Services.AddSingleton<JournalRevision>();
builder.Services.AddMemoryCache();
builder.Services.AddAuthorization();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o => {
    o.TokenValidationParameters = new() { ValidIssuer = "Workshop", ValidAudience = "Workshop.Local",
        IssuerSigningKey = key, ValidateIssuerSigningKey = true, ValidateLifetime = true };
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o => {
    o.SwaggerDoc("v1", new() { Title = "Автосервис · журнал работ", Version = "v1" });
    o.AddSecurityDefinition("Bearer", new() { Type = SecuritySchemeType.Http, Scheme = "bearer" });
    o.AddSecurityRequirement(new() { [new OpenApiSecurityScheme { Reference = new() { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = Array.Empty<string>() });
});
var app = builder.Build();
using (var scope = app.Services.CreateScope()) scope.ServiceProvider.GetRequiredService<WorkshopDb>().Database.Migrate();
app.UseSwagger();
app.UseSwaggerUI();
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/", () => Results.Stream(typeof(Workshop).Assembly.GetManifestResourceStream("AutoService.Desk.html")!, "text/html; charset=utf-8"));
app.MapPost("/api/auth/login", (Login input, ILogger<Program> log) => {
    if (input.User is null || !users.TryGetValue(input.User, out var pass) || pass != input.Password) return Results.Unauthorized();
    var token = new JwtSecurityToken("Workshop", "Workshop.Local", [new Claim(ClaimTypes.Name, input.User), new Claim(ClaimTypes.Role, input.User)],
        expires: DateTime.UtcNow.AddHours(2), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
    log.LogInformation("Вход: {User}", input.User);
    return Results.Ok(new { token = new JwtSecurityTokenHandler().WriteToken(token), role = input.User });
});
var events = app.MapGroup("/api/events").RequireAuthorization();
events.MapDelete("/{id:int}", async (int id, Workshop workshop) =>
    await workshop.Delete(id) ? Results.NoContent() : Results.NotFound())
    .RequireAuthorization(policy => policy.RequireRole("Admin"));
events.MapGet("", async (EventRepository repo, string? plate, string? stage, int? page) =>
    (page ?? 1) is < 1 or > 1000000 ? Results.BadRequest() : Results.Ok(await repo.Read(plate, stage).Skip(((page ?? 1)-1)*100).Take(100).ToListAsync()));
events.MapGet("/{id:int}", async (int id, EventRepository repo) =>
    await repo.Read().FirstOrDefaultAsync(e => e.Id == id) is {} e ? Results.Ok(e) : Results.NotFound());
events.MapPost("", async (EventInput input, Workshop workshop, ClaimsPrincipal user) => {
    if (!Workshop.Valid(input)) return Results.BadRequest(new { error = "Проверьте госномер, этап, название работы и стоимость (0–10 000 000 ₽)." });
    var row = Workshop.Create(input, user.Identity!.Name!);
    await workshop.Save([row]);
    return Results.Created($"/api/events/{row.Id}", row);
}).RequireAuthorization(p => p.RequireRole("Admin","Operator"));
app.MapPost("/api/generate/events", async (int count, Workshop workshop) => {
    if (count is < 1 or > 5000) return Results.BadRequest(new { error = "Допустимо от 1 до 5000 событий." });
    var rows = new List<ServiceEvent>();
    string[] services = ["Приём автомобиля", "Проверка подвески", "Замена колодок", "Выдача автомобиля"];
    int[] prices = [0, 900, 3200, 0];
    for (int i = 0; i < count; i++) {
        int stage = i % 4;
        rows.Add(Workshop.Create(new($"Т{(i / 4) % 1000:D3}СТ14", Workshop.Stages[stage], services[stage], prices[stage]), "Генератор"));
    }
    await workshop.Save(rows);
    return Results.Ok(new { created = count });
}).RequireAuthorization(p => p.RequireRole("Admin"));
var reports = app.MapGroup("/api").RequireAuthorization(p => p.RequireRole("Admin","Analyst"));
reports.MapGet("/analytics/summary", (Workshop workshop) => workshop.Summary());
reports.MapGet("/reports/events.csv", async (EventRepository repo, string? plate, string? stage, ILogger<Program> log) => {
    var csv = new StringBuilder("Номер;Время UTC;Госномер;Этап;Работа;Стоимость (руб.);Сотрудник\r\n");
    await foreach (var e in repo.Read(plate,stage).AsAsyncEnumerable())
        csv.AppendLine(string.Join(";", e.Id, e.Time.ToString("yyyy-MM-dd HH:mm:ss"), Cell(e.Plate), Cell(e.Stage), Cell(e.Service), e.Amount, Cell(e.Operator)));
    log.LogInformation("Сформирован отчёт CSV");
    return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(),"text/csv; charset=utf-8","events.csv");
});
app.Run();
static string Cell(string value) {
    if ("=+-@".Contains(value.TrimStart().FirstOrDefault())) value = "'" + value;
    return "\"" + value.Replace("\"", "\"\"") + "\"";
}
record Login(string User, string Password);
