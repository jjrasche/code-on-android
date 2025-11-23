using AutomateTimeoutMonitor;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "AutomateTimeoutMonitor";
});
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
