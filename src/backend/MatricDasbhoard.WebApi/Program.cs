using System.Text.Json.Serialization;
using FluentValidation;
using FluentValidation.AspNetCore;
using Microsoft.AspNetCore.Authorization;
using MatricDasbhoard.Infrastructure.Caching.Extensions;
using MatricDasbhoard.Infrastructure.Cookies.Extensions;
using MatricDasbhoard.Infrastructure.Identity.Extensions;
using MatricDasbhoard.Infrastructure.Features.Admin.Extensions;
using MatricDasbhoard.Infrastructure.Features.Audit.Extensions;
using MatricDasbhoard.Infrastructure.Features.Dashboard.Extensions;
using MatricDasbhoard.Infrastructure.Features.SchoolSpatial.Extensions;
using MatricDasbhoard.Infrastructure.Features.SearchIndex.Extensions;
using MatricDasbhoard.Infrastructure.Features.Meilisearch.Extensions;
using MatricDasbhoard.Infrastructure.Features.Avatar.Extensions;
using MatricDasbhoard.Infrastructure.Features.Captcha.Extensions;
using MatricDasbhoard.Infrastructure.Features.Chat.Extensions;
using MatricDasbhoard.Infrastructure.Features.FileStorage.Extensions;
using MatricDasbhoard.Infrastructure.Features.Email.Extensions;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Extensions;
using MatricDasbhoard.Infrastructure.Features.Jobs.Extensions;
using MatricDasbhoard.Infrastructure.Persistence.Extensions;
using MatricDasbhoard.WebApi.Authorization;
using MatricDasbhoard.WebApi.Extensions;
using MatricDasbhoard.WebApi.Features.OpenApi.Extensions;
using MatricDasbhoard.WebApi.Middlewares;
using MatricDasbhoard.WebApi.Routing;
using Serilog;
using LoggerConfigurationExtensions = MatricDasbhoard.Infrastructure.Logging.Extensions.LoggerConfigurationExtensions;

var environmentName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? Environments.Production;

Log.Logger = LoggerConfigurationExtensions.ConfigureMinimalLogging(environmentName);

try
{
    Log.Information("Starting web host");
    var builder = WebApplication.CreateBuilder(args);

    Log.Debug("Use Serilog");
    builder.Host.UseSerilog((context, _, loggerConfiguration) =>
    {
        LoggerConfigurationExtensions.SetupLogger(context.Configuration, loggerConfiguration);
    }, preserveStaticLogger: true, writeToProviders: true);

    Log.Debug("Adding Aspire service defaults (OpenTelemetry, service discovery, resilience)");
    builder.AddServiceDefaults();

    try
    {
        Log.Debug("Adding TimeProvider");
        builder.Services.AddSingleton(TimeProvider.System);

        Log.Debug("Adding persistence services");
        builder.Services.AddPersistence(builder.Configuration);

        Log.Debug("Adding identity services");
        builder.Services.AddIdentityServices(builder.Configuration);

        Log.Debug("Adding user context");
        builder.Services.AddUserContext();

        Log.Debug("Adding caching");
        builder.Services.AddCaching(builder.Configuration);

        Log.Debug("Adding cookie services");
        builder.Services.AddCookieServices();

        Log.Debug("Adding admin services");
        builder.Services.AddAdminServices();

        Log.Debug("Adding dashboard services");
        builder.Services.AddDashboardServices();
        builder.Services.AddSchoolSpatialServices();

        Log.Debug("Adding Meilisearch services");
        builder.Services.AddMeilisearchServices();
        builder.Services.AddSchoolSearchIndexServices();

        Log.Debug("Adding audit services");
        builder.Services.AddAuditServices();

        Log.Debug("Adding email services");
        builder.Services.AddEmailServices(builder.Configuration);

        Log.Debug("Adding file storage services");
        builder.Services.AddFileStorageServices(builder.Configuration);

        Log.Debug("Adding chat completion services");
        builder.Services.AddChatCompletionServices();

        Log.Debug("Adding past paper services");
        builder.Services.AddPastPaperServices();

        Log.Debug("Adding avatar services");
        builder.Services.AddAvatarServices();

        Log.Debug("Adding captcha services");
        builder.Services.AddCaptchaServices();

        Log.Debug("Adding job scheduling");
        builder.Services.AddJobScheduling(builder.Configuration);

        Log.Debug("Adding permission-based authorization");
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, ProblemDetailsAuthorizationHandler>();
    }
    catch (Exception ex)
    {
        Log.Fatal(ex, "Failed to configure essential services or dependencies.");
        throw;
    }

    Log.Debug("Adding Cors Feature");
    builder.Services.AddCors(builder.Configuration, builder.Environment);

    Log.Debug("Adding Routing => LowercaseUrls, Custom Constraints");
    builder.Services.AddRouting(options =>
    {
        options.LowercaseUrls = true;
        options.ConstraintMap.Add("roleName", typeof(RoleNameRouteConstraint));
        options.ConstraintMap.Add("jobId", typeof(JobIdRouteConstraint));
        options.ConstraintMap.Add("providerName", typeof(ProviderNameRouteConstraint));
    });

    Log.Debug("Adding ProblemDetails");
    builder.Services.AddProblemDetails(options =>
    {
        options.CustomizeProblemDetails = context =>
        {
            context.ProblemDetails.Instance = context.HttpContext.Request.Path;
        };
    });

    Log.Debug("Adding Controllers");
    builder.Services.AddControllers()
        .AddJsonOptions(options =>
        {
            options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

    Log.Debug("Adding FluentValidation");
    builder.Services.AddFluentValidationAutoValidation();
    builder.Services.AddValidatorsFromAssemblyContaining<Program>();

    Log.Debug("Adding hosting options");
    builder.Services.AddHostingOptions(builder.Configuration);

    Log.Debug("Adding GeoServer proxy");
    builder.Services.AddGeoServer(builder.Configuration);

    Log.Debug("Adding rate limiting");
    builder.Services.AddRateLimiting(builder.Configuration);

    Log.Debug("ConfigureServices => Setting AddHealthChecks");
    builder.Services.AddApplicationHealthChecks(builder.Configuration);

    Log.Debug("ConfigureServices => Setting AddApiDefinition");
    builder.AddOpenApiSpecification();

    var app = builder.Build();

    Log.Debug("Setting hosting middleware (forwarded headers, HTTPS)");
    app.UseHostingMiddleware();

    if (!app.Environment.IsProduction())
    {
        Log.Debug("Setting Scalar OpenApi Documentation");
        app.UseOpenApiDocumentation();
    }

    Log.Debug("Setting security headers");
    app.UseSecurityHeaders();

    if (!app.Environment.IsDevelopment())
    {
        Log.Debug("Setting HSTS");
        app.UseHsts();
    }

    Log.Debug("Initializing database");
    await app.InitializeDatabaseAsync();

    Log.Debug("Setting UseCors");
    CorsExtensions.UseCors(app);

    Log.Debug("Setting UseMiddleware => OriginValidationMiddleware");
    app.UseMiddleware<OriginValidationMiddleware>();

    Log.Debug("Setting UseSerilogRequestLogging");
    app.UseSerilogRequestLogging();

    Log.Debug("Setting UseMiddleware => ExceptionHandlingMiddleware");
    app.UseMiddleware<ExceptionHandlingMiddleware>();

    Log.Debug("Setting UseStatusCodePages");
    app.UseStatusCodePages();

    if (!app.Environment.IsDevelopment())
    {
        Log.Debug("Setting UseHttpsRedirection");
        app.UseHttpsRedirection();
    }

    Log.Debug("Setting UseRouting");
    app.UseRouting();

    Log.Debug("Setting UseAuthentication");
    app.UseAuthentication();

    Log.Debug("Setting UseRateLimiter");
    app.UseRateLimiter();

    Log.Debug("Setting UseAuthorization");
    app.UseAuthorization();

    Log.Debug("Setting GeoServer proxy");
    app.UseGeoServerProxy();

    Log.Debug("Setting up job scheduling");
    app.UseJobScheduling();

    Log.Debug("Setting \"security\" measure => Redirect to YouTube video to confuse enemies");
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.Value is "/")
        {
            context.Response.Redirect("https://www.youtube.com/watch?v=dQw4w9WgXcQ", permanent: false);
            return;
        }

        await next();
    });

    Log.Debug("Setting endpoints => MapControllers");
    app.MapControllers();

    Log.Debug("Setting endpoints => MapHealthChecks");
    app.MapHealthCheckEndpoints();

    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "Host terminated unexpectedly");
}
finally
{
    Log.Information("Shutting down application");
    await Log.CloseAndFlushAsync();
}
