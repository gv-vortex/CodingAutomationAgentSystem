# CodeAutomation — Local Multi-Agent C# Software Engineering Orchestrator

> **AI Assistant Context (Project Handover Specification):**  
> This document describes the architecture, technology stack, implemented components, and engineering rules of the `CodeAutomation` system. All future changes must strictly adhere to the defined Clean Architecture boundaries and the General Availability (GA) libraries listed below.

---

## 1. System Purpose & Core Principles

`CodeAutomation` is a 100% local, air-gapped Multi-Agent system for automated C# code generation, testing, and architectural review without sending source code or telemetry to external cloud LLM providers.

* **100% Local Execution:** Uses a local **Ollama** server for LLM inference.
* **Zero-Trust Sandbox:** All builds (`dotnet build`) and test runs (`dotnet test`) execute inside ephemeral Docker containers (`https://microsoft.com`) with **networking completely disabled (`NetworkMode = "none"`)**, a read-only mounted local NuGet cache, and strict CPU/RAM limits.
* **Clean Architecture + Automated Guardrails:** Layer boundaries and test conventions are automatically enforced via `NetArchTest.Rules`.
* **TDD & Self-Correction Loop:** Agents operate in a deterministic state graph with an automated self-correction loop and parallel dual-perspective reviews (Code Quality + Architecture/Security) prior to human approval (Human-in-the-Loop).

---

## 2. Technology Stack (.NET 9 / C# 13)

Only **stable General Availability (GA)** NuGet packages are used:

| Layer | Package / Technology | Purpose |
| :--- | :--- | :--- |
| **Core / AI** | `Microsoft.Extensions.AI` | `IChatClient` abstraction, `AIFunctionFactory`, `UseFunctionInvocation` |
| **Agents** | `Microsoft.Agents.AI` | `ChatClientAgent` and Structured Outputs (`RunAsync<T>`) |
| **Workflows** | `Microsoft.Agents.AI.Workflows` | Deterministic workflow orchestration |
| **LLM Provider** | `OllamaSharp` | `OllamaApiClient` implementing `IChatClient` against `http://localhost:11434` |
| **Sandbox** | `Docker.DotNet` | Lifecycle management of isolated, network-disabled .NET SDK containers |
| **Git** | `LibGit2Sharp` | Isolated feature branch creation, `Patch` (diff) inspection, and commits |
| **Tests** | `xUnit`, `NetArchTest.Rules` | Unit, integration, and automated architectural boundary tests |

---

## 3. Solution Layout

```text
CodeAutomation/
├── CodeAutomation.sln
├── ARCHITECTURE.md
├── src/
│   ├── Domain/                  # Pure domain model (0 external dependencies)
│   │   ├── Enums/
│   │   │   └── WorkflowStage.cs
│   │   └── Models/
│   │       ├── ImplementationPlan.cs
│   │       ├── BuildTestResult.cs
│   │       ├── ReviewFeedback.cs
│   │       └── CodingTaskState.cs
│   │
│   ├── Application/             # Business logic, ports, AI tools, and orchestrator
│   │   ├── DependencyInjection.cs
│   │   ├── Interfaces/
│   │   │   ├── IWorkspaceFileService.cs
│   │   │   ├── ISandboxRunner.cs
│   │   │   └── IGitRepositoryService.cs
│   │   ├── Tools/
│   │   │   └── CodingAgentToolSet.cs
│   │   ├── Agents/
│   │   │   ├── AgentPromptTemplates.cs
│   │   │   └── CodingAgentFactory.cs
│   │   └── Workflows/
│   │       └── CodingAutomationOrchestrator.cs
│   │
│   ├── Infrastructure/          # File system, Git, Ollama pipeline, and Docker implementations
│   │   ├── DependencyInjection.cs
│   │   ├── Configuration/
│   │   │   ├── DockerSettings.cs
│   │   │   └── OllamaSettings.cs
│   │   ├── AI/
│   │   │   ├── ReloadableOllamaChatClient.cs
│   │   │   └── QwenTextToolCallParserClient.cs
│   │   ├── Files/
│   │   │   └── WorkspaceFileService.cs
│   │   ├── Git/
│   │   │   └── LibGit2RepositoryService.cs
│   │   └── Sandbox/
│   │       └── DockerSandboxRunner.cs
│   │
│   └── Orchestrator.Api/        # Minimal API + SSE Stream + DI Composition Root
│       ├── Endpoints/
│       │   ├── HealthEndpoints.cs
│       │   └── TaskEndpoints.cs
│       ├── appsettings.json
│       └── Program.cs
│
└── tests/
    ├── ArchitectureTests/       # Automated solution-wide architectural boundary checks
    │   └── LayerDependencyTests.cs
    │   └── TestArchitectureTests.cs
    │
    └── UnitTests/
        ├── Api/
        │   └── EndpointTests.cs
        ├── Application/
        │   ├── CodingAgentToolSetTests.cs
        │   └── CodingAutomationOrchestratorTests.cs
        ├── Infrastructure/
        │   ├── LibGit2RepositoryServiceTests.cs
        │   ├── DockerSandboxRunnerTests.cs
        │   ├── OllamaConfigurationAndProxyTests.cs
        │   ├── QwenTextToolCallParserClientTests.cs
        │   └── WorkspaceFileServiceTests.cs
        ├── Integration/
        │   └── OllamaToolCallingIntegrationTests.cs
        └── TestServices/
            ├── FakeChatClient.cs
            ├── FakeGitRepositoryService.cs
            ├── FakeSandboxRunner.cs
            ├── FakeWorkspaceFileService.cs
            └── FakeOptionsMonitor.cs
```

### Architectural Constraints (Enforced by `LayerDependencyTests` & `TestArchitectureTests`)
1. **`Domain`** MUST NOT reference `Application`, `Infrastructure`, `Api`, `Microsoft.Extensions.AI`, `Microsoft.Agents.AI`, `Docker.DotNet`, or `OllamaSharp`. All models in `Domain.Models` are `sealed record` types.
2. **`Application`** references only `Domain` and AI abstractions (`Microsoft.Extensions.AI`, `Microsoft.Agents.AI`). It MUST NOT reference `Infrastructure`, `Docker.DotNet`, `OllamaSharp`, or `LibGit2Sharp`.
3. **`Infrastructure`** references `Application` and `Domain`, and has zero knowledge of `Orchestrator.Api`.
4. **Test Isolation:** `UnitTests.Application` MUST NOT reference `Infrastructure`, ensuring orchestration and agent workflows are tested purely against `Application` abstractions and `UnitTests.TestServices`. All test doubles in `UnitTests.TestServices` must be `internal sealed`.

---

## 4. Multi-Agent Architecture & Workflow Graph

The orchestrator (`CodingAutomationOrchestrator`) executes a deterministic state graph and streams real-time progress via `IAsyncEnumerable<CodingTaskState>`:

```text
[Initialized] 
      │ (Creates isolated Git branch: ai/task-...)
      ▼
[Planning] ──► PlannerAgent (Reasoning Model, Read-Only Tools, Structured Output -> ImplementationPlan)
      │
      ▼
[TestGeneration] ──► TestWriterAgent (Coding Model, Developer Tools -> Writes xUnit tests - TDD Red Phase)
      │
      ▼
┌──► [Coding] ──► CoderAgent (Coding Model, Developer Tools -> Edits code via Search-and-Replace)
│         │
│         ▼
│    [Verification] ──► DockerSandboxRunner (dotnet build & test in network-isolated container)
│         │
│         ├── (Fail or Empty Git Diff) ────────┐
│         ▼ (Pass + Non-Empty Diff)            │
│    [Reviewing] (Fan-Out / Fan-In)            │
│         ├──► CodeReviewerAgent (Quality)     │ (Iteration < MaxIterations)
│         └──► ArchitectGuardianAgent (Arch)   │
│         │                                    │
│         ├── (Rejected) ──────────────────────┘
│         ▼ (Approved by both)
│    [AwaitingHumanApproval] (Git Commit on feature branch + awaits /api/tasks/approve)
│
└── (Iteration >= MaxIterations) ──► [Failed]
```

### Verification & Review Guardrails
* **Empty Diff Short-Circuit:** Before invoking `CodeReviewerAgent` and `ArchitectGuardianAgent`, the orchestrator verifies that the working tree contains actual file changes via `IGitRepositoryService.GetCurrentDiffAsync`. If a build succeeds without any modifications on disk, review agents are skipped and feedback is routed back to `CoderAgent` to ensure concrete code changes are produced.

### Agent Toolset (`CodingAgentToolSet`)
All file operations pass through `ResolveSafePath` to prevent **Path Traversal** attacks. Modifying existing files uses **Exact Search-and-Replace Blocks** (`EditFileBlockAsync`) with `\r\n` / `\n` line-ending normalization instead of fragile Unified Diff patches.

* **Read-Only Tools (for `Planner`, `CodeReviewer`, `ArchitectGuardian`):**
  * `GetRepositoryStructureAsync`
  * `ReadFileContentAsync`
  * `SearchCodebaseAsync`
* **Developer Tools (for `TestWriter`, `Coder`):**
  * All Read-Only tools +
  * `CreateOrOverwriteFileAsync`
  * `EditFileBlockAsync`
  * `RunBuildAndTestsAsync`

---

## 5. AI Client Pipeline & Local Model Resilience

To support local 7B-class models (such as `qwen2.5-coder:7b`) reliably alongside larger models without altering domain or orchestration logic, `IChatClient` instances are composed using the **Decorator** and **Chain of Responsibility** patterns via `Microsoft.Extensions.AI`:

```text
FunctionInvokingChatClient (Executes C# tools & handles multi-turn tool loops)
        │
        ▼
QwenTextToolCallParserClient (Fallback Decorator: recovers raw JSON tool calls emitted in assistant text)
        │
        ▼
ReloadableOllamaChatClient (Smart Proxy: hot-reloads Ollama endpoint/model configuration via IOptionsMonitor)
        │
        ▼
OllamaApiClient (HTTP transport to local Ollama server)
```

* **`QwenTextToolCallParserClient`:** Local 7B models occasionally omit `<tool_call>` XML wrapper tags under complex multi-tool system prompts and emit tool invocations as plain JSON objects in the assistant response text. This decorator inspects responses lacking native `FunctionCallContent`, extracts balanced JSON objects matching an explicit security allowlist of known agent tools (`GetRepositoryStructure`, `ReadFileContent`, `SearchCodebase`, `CreateOrOverwriteFile`, `EditFileBlock`, `RunBuildAndTests`), and converts them into native `FunctionCallContent` instances for `FunctionInvokingChatClient`.
* **Security Allowlist:** Only explicitly registered agent tool names are parsed from text; arbitrary JSON objects or hallucinated tool names are ignored.

## 6. Testing Strategy
* **Fast Unit & Architecture Suite:** Run via dotnet test --filter "Category!=LiveOllama". Uses hand-crafted in-memory test doubles (UnitTests.TestServices) and NetArchTest.Rules without external dependencies.
* **Categorized Live Integration Tests ([Trait("Category", "LiveOllama")]):** Live model tool-calling verification tests (OllamaToolCallingIntegrationTests) validate end-to-end tool invocation against a running Ollama instance and automatically skip if the server is unreachable.

## 7. API Endpoints & Configuration


appsettings.json (Orchestrator.Api)

json { "Ollama": { "Endpoint": "http://localhost:11434", "ReasoningModel": "qwen2.5-coder:7b", "CodingModel": "qwen2.5-coder:7b", "TimeoutMinutes": 10 } } 

Endpoints

* **GET /health** — Health check reporting service status and active configured models.
* **POST /api/tasks/stream** — Accepts { "repositoryPath", "requirement", "branchName?", "maxIterations?" } and streams Server-Sent Events (text/event-stream) with CodingTaskProgressDto on every workflow stage or iteration transition.
* **POST /api/tasks/approve** — Accepts { "repositoryPath", "finalCommitMessage?" } to finalize the task after human review.

---

## 8. Current Status

### v1.0
- [x] Solution layout and Clean Architecture boundaries (`NetArchTest.Rules`).
- [x] Immutable Domain models (`CodingTaskState`, `ImplementationPlan`, `BuildTestResult`, `ReviewFeedback`).
- [x] WorkspaceFileService with Path Traversal protection and Search-and-Replace editing.
- [x] LibGit2RepositoryService for feature branch isolation, diff inspection, and commits.
- [x] DockerSandboxRunner with full network isolation (NetworkMode = "none") and offline NuGet cache mounting.
- [x] 5 specialized agents + CodingAutomationOrchestrator with TDD loop and parallel dual-agent review.
- [x] Minimal API with .NET 9 TypedResults.ServerSentEvents.

### v1.1 — Refactoring, Hot-Reload & Local 7B Model Resilience

- [x] Modular layer-based DI registration (AddApplicationServices, AddInfrastructureServices).
- [x] Strongly typed configuration with Fail-Fast startup validation (OllamaSettings + ValidateDataAnnotations().ValidateOnStart()).
- [x] Dynamic Hot-Reload of Ollama endpoints and models without restart via IOptionsMonitor and Smart Proxy (ReloadableOllamaChatClient).
- [x] Modular Minimal API endpoints (HealthEndpoints, TaskEndpoints).
- [x] Comprehensive Unit, Architecture, and Integration test suite (tests/UnitTests, tests/ArchitectureTests) using pure xUnit, shared UnitTests.TestServices, and NetArchTest.Rules.
- [x] Fallback tool-call parser (QwenTextToolCallParserClient) resolving raw JSON text emission in qwen2.5-coder:7b, verified via categorized [Trait("Category", "LiveOllama")] integration tests.

## 8. Roadmap (Future Enhancements)

* **Persistent Task State & History:** Store task execution states, iteration logs, and generated diffs in SQLite/PostgreSQL so interrupted tasks can be inspected or resumed across API restarts.
* **Web UI / Dashboard:** Lightweight Blazor or React frontend subscribing to /api/tasks/stream (SSE) to visualize live agent transitions, compiler outputs, and side-by-side diffs before clicking Approve.
* **Multi-Task Concurrency & Workspace Locking:** Per-repository distributed/in-memory locking and Git worktree support to safely run parallel tasks on different branches simultaneously.
* **Context Window & Token Budget Management:** Automatic summarization/truncation of large build logs and file reads for smaller context-window local models.
* **AST-Aware Code Search (Roslyn):** Enhance CodingAgentToolSet with semantic symbol lookup (FindReferences, GetTypeDefinition) powered by Roslyn.

## Quick Start & Running
* **[README.md](./README.md)**