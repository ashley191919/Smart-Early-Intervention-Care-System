using MySqlConnector;

namespace EarlyInterventionCare.Api.Options;

internal static class SharedStagingOptions
{
    public const string EnvironmentName = "SharedStaging";
    public const int HttpPort = 5188;
    private const string LoopbackUrl = "http://127.0.0.1:5188";
    private const string DatabaseName = "earlycare_shared_staging_synthetic";
    private const string ApiUser = "earlycare_shared_staging_app";

    public static void UseQuestionnaireIsolation(IApplicationBuilder app)
    {
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path.Value?.TrimEnd('/');
            if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) &&
                string.Equals(path, "/api/questionnaires", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next(context);
        });
    }

    public static void ValidateListenerConfiguration(IConfiguration configuration)
    {
        var urls = configuration["urls"];
        if (configuration.GetSection("Kestrel:Endpoints").GetChildren().Any() ||
            (!string.IsNullOrWhiteSpace(urls) && !string.Equals(urls, LoopbackUrl, StringComparison.Ordinal)) ||
            !string.IsNullOrWhiteSpace(configuration["http_ports"]) ||
            !string.IsNullOrWhiteSpace(configuration["https_ports"]))
        {
            throw new InvalidOperationException("SharedStaging requires only the HTTP loopback listener at 127.0.0.1:5188.");
        }
    }

    public static string ValidateConnectionString(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("SharedStaging requires a database connection setting.");

        MySqlConnectionStringBuilder settings;
        try
        {
            settings = new MySqlConnectionStringBuilder(connectionString);
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
        {
            throw new InvalidOperationException("SharedStaging database connection settings are invalid.");
        }

        if (settings.Server != "127.0.0.1" || settings.Port != 33326 || settings.Database != DatabaseName ||
            settings.ConnectionProtocol != MySqlConnectionProtocol.Sockets ||
            settings.ServerRedirectionMode != MySqlServerRedirectionMode.Disabled ||
            !string.Equals(settings.UserID, ApiUser, StringComparison.Ordinal) ||
            string.IsNullOrEmpty(settings.Password))
        {
            throw new InvalidOperationException(
                "SharedStaging requires TCP 127.0.0.1:33326, earlycare_shared_staging_synthetic, the dedicated API account with a password, and disabled server redirection.");
        }

        settings.DateTimeKind = MySqlDateTimeKind.Utc;
        return settings.ConnectionString;
    }
}
