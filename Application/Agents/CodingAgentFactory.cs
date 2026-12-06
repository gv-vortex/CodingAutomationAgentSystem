using Application.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using System;
using System.Collections.Generic;
using System.Text;

namespace Application.Agents {
    /// <summary>
    /// Create ChatClientAgent(Microsoft.Agents.AI) for each role, with specific subset of tools(GetReadOnlyTools() or GetDeveloperTools()) and the corresponding IChatClient (reasoningChatClient or codingChatClient) - (wrapped in a FunctionInvokingChatClient to automatically execute tool calls in a loop until the agent completes its task).
    /// </summary>
    public sealed class CodingAgentFactory(IChatClient reasoningChatClient, IChatClient codingChatClient) {
        public ChatClientAgent CreatePlannerAgent(CodingAgentToolSet tools) =>
            new(
                chatClient: reasoningChatClient,
                instructions: AgentPromptTemplates.PlannerInstructions,
                name: "PlannerAgent",
                tools: tools.GetReadOnlyTools());

        public ChatClientAgent CreateTestWriterAgent(CodingAgentToolSet tools) =>
            new(
                chatClient: codingChatClient,
                instructions: AgentPromptTemplates.TestWriterInstructions,
                name: "TestWriterAgent",
                tools: tools.GetDeveloperTools());

        public ChatClientAgent CreateCoderAgent(CodingAgentToolSet tools) =>
            new(
                chatClient: codingChatClient,
                instructions: AgentPromptTemplates.CoderInstructions,
                name: "CoderAgent",
                tools: tools.GetDeveloperTools());

        public ChatClientAgent CreateCodeReviewerAgent(CodingAgentToolSet tools) =>
            new(
                chatClient: reasoningChatClient,
                instructions: AgentPromptTemplates.CodeReviewerInstructions,
                name: "CodeReviewerAgent",
                tools: tools.GetReadOnlyTools());

        public ChatClientAgent CreateArchitectGuardianAgent(CodingAgentToolSet tools) =>
            new(
                chatClient: reasoningChatClient,
                instructions: AgentPromptTemplates.ArchitectGuardianInstructions,
                name: "ArchitectGuardianAgent",
                tools: tools.GetReadOnlyTools());

        // Moved to dependency injection
        //private static IChatClient WrapWithToolInvocation(IChatClient innerClient) =>
        //    new ChatClientBuilder(innerClient)
        //        .UseFunctionInvocation(configure: options => {
        //            // Protection from endless loops
        //            options.MaximumIterationsPerRequest = 15;
        //        })
        //        .Build();
    }
}
