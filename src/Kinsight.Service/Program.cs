using Kinsight.Service;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = "Kinsight");
builder.Logging.AddEventLog(settings => settings.SourceName = "Kinsight");

builder.Services.AddSingleton<Database>();
builder.Services.AddSingleton<ConfigStore>();
builder.Services.AddSingleton<AuthManager>();
builder.Services.AddSingleton<QueryService>();
builder.Services.AddSingleton<IconService>();
builder.Services.AddSingleton<ApiHandler>();
builder.Services.AddHostedService<PipeServer>();
builder.Services.AddHostedService<AgentWatchdog>();
builder.Services.AddHostedService<Maintenance>();

builder.Build().Run();
