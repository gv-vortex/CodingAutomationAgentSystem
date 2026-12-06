using Application.Interfaces;
using Infrastructure.Files;
using Infrastructure.Git;
using Infrastructure.Sandbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.Text;
using OllamaSharp;
using Infrastructure.Configuration;
using Microsoft.Extensions.Options;
using Infrastructure.AI;
using Application.Agents;
using Microsoft.Extensions.AI;

namespace Infrastructure {
    public static class DependencyInjection {
        public static IHostApplicationBuilder AddInfrastructureServices(this IHostApplicationBuilder builder) {

            //Register settings with Fail-Fast validation
            // Configuration of the local Ollama server
            //builder.Services.Configure<OllamaSettings>(builder.Configuration.GetSection(OllamaSettings.SectionName)); //Without settings validation
            builder.Services.AddOptions<OllamaSettings>()
                        .BindConfiguration(OllamaSettings.SectionName)
                        .ValidateDataAnnotations()
                        .ValidateOnStart();
            builder.Services.AddOptions<DockerSettings>()
                        .BindConfiguration(DockerSettings.SectionName)
                        .ValidateDataAnnotations()
                        .ValidateOnStart();

            // Register settings in the DI container
            builder.Services.AddSingleton(sp =>
            {
                var optionsMonitor = sp.GetRequiredService<IOptionsMonitor<OllamaSettings>>();

                // ** Uncomment this in case better models are used **
                //IChatClient reasoningClient = new ReloadableOllamaChatClient(optionsMonitor, s => s.ReasoningModel)
                //    .AsBuilder()
                //    .UseFunctionInvocation(configure: opt => opt.MaximumIterationsPerRequest = 15)
                //    .Build();
                //IChatClient codingClient = new ReloadableOllamaChatClient(optionsMonitor, s => s.CodingModel)
                //    .AsBuilder()
                //    .UseFunctionInvocation(configure: opt => opt.MaximumIterationsPerRequest = 15)
                //    .Build();

                // ** Comment following in case better models are used ** 
                IChatClient reasoningClient = new QwenTextToolCallParserClient(
                    new ReloadableOllamaChatClient(optionsMonitor, s => s.ReasoningModel))
                        .AsBuilder()
                        .UseFunctionInvocation(configure: opt => opt.MaximumIterationsPerRequest = 15)
                        .Build();

                IChatClient codingClient = new QwenTextToolCallParserClient(
                    new ReloadableOllamaChatClient(optionsMonitor, s => s.CodingModel))
                        .AsBuilder()
                        .UseFunctionInvocation(configure: opt => opt.MaximumIterationsPerRequest = 15)
                        .Build();
                return new CodingAgentFactory(reasoningClient, codingClient);
            });

            // Add other services to the container.
            builder.Services.AddSingleton<IWorkspaceFileService, WorkspaceFileService>();
            builder.Services.AddSingleton<IGitRepositoryService, LibGit2RepositoryService>();
            builder.Services.AddSingleton<ISandboxRunner, DockerSandboxRunner>();

            return builder;
        }
    }
}
