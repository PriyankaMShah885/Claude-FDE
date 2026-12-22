var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

var app = builder.Build();

app.MapGet("/", () => "Lab.Api is running. Endpoints are added lab by lab.");

app.Run();
