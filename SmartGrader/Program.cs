using SmartGrader.Components;
using SmartGrader.Utils;

namespace SmartGrader;

public class CleanupService : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        Console.WriteLine("Starting up...");
        Console.WriteLine($"Looking for {Path.GetFullPath("Development")}");
        if (Directory.Exists("Development"))
        {
            Console.WriteLine($"Deleting {Path.GetFullPath("Development")}");
            Directory.Delete("Development", true);
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Console.WriteLine("Cleaning up...");
        Console.WriteLine($"Looking for {Path.GetFullPath("Development")}");
        if (Directory.Exists("Development"))
        {
            Console.WriteLine($"Deleting {Path.GetFullPath("Development")}");
            Directory.Delete("Development", true);
        }

        return Task.CompletedTask;
    }
}

public class Program
{
    public static String CANVAS_TOKEN { get; private set; } = String.Empty;
    public static String GITHUB_TOKEN { get; private set; } = String.Empty;
    
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Add services to the container.
        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();
        
        CANVAS_TOKEN = builder.Configuration["CanvasToken"]!;
        GITHUB_TOKEN = builder.Configuration["GitHubToken"]!;
        
        builder.Services.AddHostedService<CleanupService>();

        #region Custom Services
        builder.Services.AddScoped<AIArbitrator>();
        builder.Services.AddScoped<SQLParserHelper>();
        builder.Services.AddScoped<QueryChecker>();
        builder.Services.AddScoped<UploadHelper>();
        #endregion
        
        builder.Services.AddHttpClient();

        var app = builder.Build();

        // Configure the HTTP request pipeline.
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Error");
            // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
            app.UseHsts();
        }

        app.UseHttpsRedirection();

        app.UseStaticFiles();
        app.UseAntiforgery();

        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();

        app.Run();
    }
    
    public Task StartAsync(CancellationToken cancellationToken)
    {
        Console.WriteLine("Starting up...");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Console.WriteLine("Cleaning up...");
        Console.WriteLine($"Looking for {Path.GetFullPath("Development")}");
        if (Directory.Exists("Development"))
        {
            Console.WriteLine($"Deleting {Path.GetFullPath("Development")}");
            Directory.Delete("Development", true);
        }

        return Task.CompletedTask;
    }
}