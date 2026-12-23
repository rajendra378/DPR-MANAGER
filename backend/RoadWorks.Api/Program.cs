using Microsoft.EntityFrameworkCore;
using RoadWorks.Api.Infrastructure;
using Npgsql;
using RoadWorks.Api.Services;
using RoadWorks.Api.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("RoadWorks")!));
builder.Services.AddScoped<IOperationsService, OperationsService>();
builder.Services.AddScoped<IReportsService, ReportsService>();
builder.Services.AddScoped<IExpensesService, ExpensesService>();
builder.Services.AddScoped<IVehicleRecordsService, VehicleRecordsService>();
builder.Services.AddDbContext<RoadWorksDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("RoadWorks")));
builder.Services.AddCors(options => options.AddPolicy("frontend", policy =>
    policy.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseExceptionHandler();
if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.UseCors("frontend");
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "roadworks-api" }));
app.MapControllers();

app.Run();

