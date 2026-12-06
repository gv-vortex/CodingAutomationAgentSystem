using Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace OrchestratorApi.Endpoints {
    /// <summary>
    /// Health Check Endpoint (checks whether the API is working)
    /// </summary>
    public static class HealthEndpoints {
        public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app) {
            app.MapGet("/health", GetHealth)
                .WithName("HealthCheck")
                .WithTags("Health");

            return app;
        }

        public static IResult GetHealth(IOptionsMonitor<OllamaSettings> ollamaMonitor) {
            var settings = ollamaMonitor.CurrentValue;

            return Results.Ok(new HealthResponse(
                Status: "Healthy",
                ReasoningModel: settings.ReasoningModel,
                CodingModel: settings.CodingModel));
        }

        public sealed record HealthResponse(string Status, string ReasoningModel, string CodingModel);
    }
}
