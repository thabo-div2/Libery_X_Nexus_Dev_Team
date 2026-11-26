using frontend.Components;
using frontend.Services;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;

public partial class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Add services to the container.
        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents(options =>
            {
                options.DetailedErrors = builder.Environment.IsDevelopment();
            });

        // Add services for protected session storage and token management
        builder.Services.AddScoped<ProtectedSessionStorage>();
        builder.Services.AddScoped<TokenStorageService>();
        builder.Services.AddScoped<ProtectedLocalStorage>();

        builder.Services.AddScoped<JwtAuthenticationHandler>();

        var apiUrl = builder.Configuration["ApiSettings:BaseUrl"];

        if (string.IsNullOrWhiteSpace(apiUrl))
        {
            throw new InvalidOperationException(
                "ApiSettings:BaseUrl is missing from appsettings.json.");
        }

        // Configure HttpClient with JwtAuthenticationHandler
        builder.Services.AddScoped(sp =>
        {
            var jwtHandler = sp.GetRequiredService<JwtAuthenticationHandler>();

            jwtHandler.InnerHandler = new HttpClientHandler();

            var httpClient = new HttpClient(jwtHandler)
            {
                BaseAddress = new Uri(apiUrl!)
            };

            return httpClient;
        });

        // Register application services
        builder.Services.AddScoped<AuthService>();
        builder.Services.AddScoped<CurrentUserService>();
        builder.Services.AddScoped<AdvisorService>();
        builder.Services.AddScoped<InvitationService>();
        builder.Services.AddScoped<ClientService>();
        builder.Services.AddScoped<MessageService>();
        builder.Services.AddScoped<MeetingService>();
        builder.Services.AddScoped<DocumentService>();
        builder.Services.AddScoped<PolicyService>();
        builder.Services.AddScoped<CaseService>();
        builder.Services.AddScoped<NotificationService>();
        builder.Services.AddScoped<FaqService>();
        builder.Services.AddScoped<MarketInformationService>();
        builder.Services.AddScoped<MathService>();
        builder.Services.AddScoped<AvailabilityService>();
        builder.Services.AddScoped<DocumentRequestService>();
        builder.Services.AddScoped<ClientNoteService>();
        builder.Services.AddScoped<ActivityService>();
        builder.Services.AddScoped<WorkflowService>();
        builder.Services.AddScoped<InsightsService>();
        builder.Services.AddScoped<RealtimeService>();

        builder.Services.AddSingleton<MessageNotifier>();

        var app = builder.Build();

        // Configure the HTTP request pipeline.
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Error", createScopeForErrors: true);

            app.UseHsts();
        }
        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
        app.UseHttpsRedirection();

        app.Use(async (context, next) =>
        {
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            await next(context);
        });

        app.UseAntiforgery();

        app.MapStaticAssets();
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();

        app.Run();
    }
}

//-----------------------------------------------------------------------------0o0o0o End of File 0o0o0o0o0o-------------------------------------------------------------------------------------------------//
