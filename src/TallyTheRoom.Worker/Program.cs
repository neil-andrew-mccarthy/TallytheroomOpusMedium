using TallyTheRoom.Core.Data;
using TallyTheRoom.Core.Email;
using TallyTheRoom.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton<ICurrentOrg, NoCurrentOrg>();
builder.Services.AddAppDatabase(builder.Configuration);
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Smtp"));
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<OutboxProcessor>();
builder.Services.AddHostedService<OutboxWorker>();
builder.Build().Run();
