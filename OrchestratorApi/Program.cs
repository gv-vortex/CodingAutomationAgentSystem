
using Application;
using Infrastructure;
using System.Text.Json.Serialization;
using OrchestratorApi.Endpoints;

namespace OrchestratorApi {
    public class Program {
        public static void Main(string[] args) {
            var builder = WebApplication.CreateBuilder(args);

            // Registration of Infrastructure and Application services (Internal layers)
            builder.Services.AddApplicationServices();
            builder.AddInfrastructureServices();
            
            // API / HTTP specific
            // JSON serialization (enums as readable strings in the SSE stream)
            builder.Services.ConfigureHttpJsonOptions(options => {
                options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
            });

            //builder.Services.AddControllers();
            builder.Services.AddOpenApi();

            var app = builder.Build();

            // Configure the HTTP request pipeline.
            if (app.Environment.IsDevelopment()) {
                app.MapOpenApi();
            }
            app.UseHttpsRedirection();
            //app.UseAuthorization();

            //app.MapControllers();
            // Health Check Endpoint (checks whether the API is working)
            app.MapHealthEndpoints();
            // Base Endpoint: Initiates a Multi-Agent Workflow and streams states via SSE (.NET 9 TypedResults.ServerSentEvents) and Human-in-the-Loop
            app.MapTaskEndpoints();
            
            app.Run();
        }
    }
}
