# CodeAutomation — Local Multi-Agent C# Software Engineering Orchestrator

> **Контекст за AI асистент (Project Handover Specification):**  
> Този документ описва архитектура, технологичен стек, имплементирани компоненти и правила за разработка на системата `CodeAutomation`. При бъдещи задачи да се спазват дефинираните Clean Architecture граници и използваните GA библиотеки.

---

## 1. Цел и ключови принципи на системата

`CodeAutomation` е локална, напълно изолирана Multi-Agent система за автоматизирано писане, тестване и ревюиране на C# код без изпращане на данни към външни облачни LLM услуги.

* **100% Local Execution:** Използва локален **Ollama** сървър за LLM инференс.
* **Zero-Trust Sandbox:** Всички компилации (`dotnet build`) и тестове (`dotnet test`) се изпълняват в ефимерни Docker контейнери (`://microsoft.com`) с **напълно спряна мрежа (`NetworkMode = "none"`)**, Read-Only монтиран локален NuGet кеш и лимити на CPU/RAM.
* **Clean Architecture + Automated Guardrails:** Границите между слоевете се валидират автоматично чрез `NetArchTest.Rules`.
* **TDD & Self-Correction Loop:** Агентите работят в детерминистичен граф на състоянията с цикъл за самокорекция и паралелно ревю от две гледни точки (Code Quality + Architecture/Security) преди човешко одобрение (Human-in-the-Loop).

---

## 2. Технологичен стек (.NET 9 / C# 13)

Използвани са **само стабилни (GA) NuGet пакети**:

| Слой | Пакет / Технология | Предназначение |
| :--- | :--- | :--- |
| **Core / AI** | `Microsoft.Extensions.AI` | Абстракция `IChatClient`, `AIFunctionFactory`, `UseFunctionInvocation` |
| **Agents** | `Microsoft.Agents.AI` (v1.28.0) | `ChatClientAgent` и Structured Outputs (`RunAsync<T>`) |
| **Workflows** | `Microsoft.Agents.AI.Workflows` (v1.28.0) | Граф и оркестрация на работния процес |
| **LLM Provider** | `OllamaSharp` | `OllamaApiClient` имплементиращ `IChatClient` към `http://localhost:11434` |
| **Sandbox** | `Docker.DotNet` | Управление на изолирани .NET SDK контейнери без мрежа |
| **Git** | `LibGit2Sharp` | Създаване на изолирани feature бранчове, генериране на `Patch` (diff) и commit |
| **Tests** | `xUnit`, `FluentAssertions`, `NetArchTest.Rules` | Архитектурни и функционални тестове |

---

## 3. Структура на решението (Solution Layout)

```text
CodeAutomation/
├── CodeAutomation.sln
├── ARCHITECTURE.md
├── src/
│   ├── Domain/                  # Чист домейн модел (0 външни зависимости)
│   │   ├── Enums/
│   │   │   └── WorkflowStage.cs
│   │   └── Models/
│   │       ├── ImplementationPlan.cs
│   │       ├── BuildTestResult.cs
│   │       ├── ReviewFeedback.cs
│   │       └── CodingTaskState.cs
│   │
│   ├── Application/             # Бизнес логика, портове, AI инструменти и оркестратор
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
│   ├── Infrastructure/          # Реализации за Файлова система, Git и Docker
│   │   ├── DependencyInjection.cs
│   │   ├── Configuration/
│   │   │   └── OllamaSettings.cs
│   │   ├── AI/
│   │   │   └── ReloadableOllamaChatClient.cs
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
    └── ArchitectureTests/       # Автоматична проверка на архитектурните правила
    │   └── LayerDependencyTests.cs
    │
    └── UnitTests/
        ├──Api
        │   └── EndpointTests.cs
        ├──Application
        │   ├── CodingAgentToolSetTests.cs
        │   └── CodingAutomationOrchestratorTests.cs
        └──Infrastructure
            ├── LibGit2RepositoryServiceTests.cs
            ├── OllamaConfigurationAndProxyTests.cs
            └── WorkspaceFileServiceTests.cs
```

### Архитектурни ограничения (Наложени от `LayerDependencyTests.cs`)
1. **`Domain`** НЕ може да реферира `Application`, `Infrastructure`, `Api`, `Microsoft.Extensions.AI`, `Microsoft.Agents.AI`, `Docker.DotNet` или `OllamaSharp`. Всички модели в `Domain.Models` са `sealed record`.
2. **`Application`** реферира само `Domain` и AI абстракциите (`Microsoft.Extensions.AI`, `Microsoft.Agents.AI`). НЕ може да реферира `Infrastructure`, `Docker.DotNet`, `OllamaSharp` или `LibGit2Sharp`.
3. **`Infrastructure`** реферира `Application` и `Domain`, но НЕ знае за `Orchestrator.Api`.

---

## 4. Multi-Agent Архитектура и Работен Граф

Оркестраторът (`CodingAutomationOrchestrator`) изпълнява детерминистичен граф на състоянията, като излъчва прогреса чрез `IAsyncEnumerable<CodingTaskState>`:

```text
[Initialized] 
      │ (Създава изолиран Git клон: ai/task-...)
      ▼
[Planning] ──► PlannerAgent (Reasoning Model, Read-Only Tools, Structured Output -> ImplementationPlan)
      │
      ▼
[TestGeneration] ──► TestWriterAgent (Coding Model, Developer Tools -> Пише xUnit тестове - TDD Red Phase)
      │
      ▼
┌──► [Coding] ──► CoderAgent (Coding Model, Developer Tools -> Редактира код чрез Search-and-Replace)
│         │
│         ▼
│    [Verification] ──► DockerSandboxRunner (dotnet build & test в контейнер без мрежа)
│         │
│         ├── (Fail) ──────────────────────────┐
│         ▼ (Pass)                             │
│    [Reviewing] (Fan-Out / Fan-In)            │
│         ├──► CodeReviewerAgent (Quality)     │ (Iteration < MaxIterations)
│         └──► ArchitectGuardianAgent (Arch)   │
│         │                                    │
│         ├── (Rejected) ──────────────────────┘
│         ▼ (Approved by both)
│    [AwaitingHumanApproval] (Git Commit на feature бранча + чака /api/tasks/approve)
│
└── (Iteration >= MaxIterations) ──► [Failed]
```

### Инструменти за агентите (`CodingAgentToolSet`)
Всички файлови операции преминават през `ResolveSafePath` за защита срещу **Path Traversal**. Редакцията на съществуващи файлове използва **Exact Search-and-Replace Block** (`EditFileBlockAsync`) с нормализация на `\r\n` / `\n` вместо чупливи Unified Diff пачове.

* **Read-Only Tools (за `Planner`, `CodeReviewer`, `ArchitectGuardian`):**
  * `GetRepositoryStructureAsync`
  * `ReadFileContentAsync`
  * `SearchCodebaseAsync`
* **Developer Tools (за `TestWriter`, `Coder`):**
  * Всички Read-Only инструменти +
  * `CreateOrOverwriteFileAsync`
  * `EditFileBlockAsync`
  * `RunBuildAndTestsAsync`

---

## 5. API Ендпойнти и Конфигурация

### `appsettings.json` (`CodeAutomation.Orchestrator.Api`)
```json
{
  "Ollama": {
    "Endpoint": "http://localhost:11434",
    "ReasoningModel": "qwen2.5-coder:7b",
    "CodingModel": "qwen2.5-coder:7b",
    "TimeoutMinutes": 10
  }
}
```

### Ендпойнти
* `GET /health` — Проверка на статуса и конфигурираните модели.
* `POST /api/tasks/stream` — Приема `{ "repositoryPath", "requirement", "branchName?", "maxIterations?" }` и връща **Server-Sent Events (`text/event-stream`)** с `CodingTaskProgressDto` при всяка смяна на етап/итерация.
* `POST /api/tasks/approve` — Приема `{ "repositoryPath", "finalCommitMessage?" }` за финализиране след преглед от човек.

---

## 6. Текущ статус и Roadmap за бъдещо развитие

### Завършено (MVP v1.0)
- [x] Структура на решението и Clean Architecture граници (`NetArchTest.Rules`).
- [x] Immutable Domain модели (`CodingTaskState`, `ImplementationPlan`, `BuildTestResult`, `ReviewFeedback`).
- [x] `WorkspaceFileService` с Path Traversal защита и Search-and-Replace.
- [x] `LibGit2RepositoryService` за управление на бранчове и diff-ове.
- [x] `DockerSandboxRunner` с пълна мрежова изолация (`NetworkMode = "none"`) и офлайн NuGet кеш.
- [x] 5 специализирани агента + `CodingAutomationOrchestrator` с TDD и паралелно ревю.
- [x] Minimal API с `.NET 9 TypedResults.ServerSentEvents`.
### Завършено (v1.1 - Refactoring & Hot-Reload)
- [x] Модулна DI регистрация по слоеве (`AddApplicationServices`, `AddInfrastructureServices`).
- [x] Силно типизирана конфигурация с Fail-Fast валидация при старт (`OllamaSettings` + `ValidateDataAnnotations().ValidateOnStart()`).
- [x] Динамично презареждане (Hot-Reload) на Ollama моделите без рестарт чрез `IOptionsMonitor` и Smart Proxy (`ReloadableOllamaChatClient`).
- [x] Модулна DI регистрация по слоеве (AddApplicationServices, AddInfrastructureServices).
- [x] Hot-Reload Smart Proxy (ReloadableOllamaChatClient) и Fail-Fast валидация на конфигурацията.
- [x] Изнесени Minimal API ендпойнти (`HealthEndpoints`, `TaskEndpoints`).
- [x] Пълен пакет от Unit и Integration тестове (tests/UnitTests) с чист xUnit и ръчни Fakes.
- [x] Модела qwen2.5-coder:7b не може да извика туловет, създаден workaround


