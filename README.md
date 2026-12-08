# Multi-Agent Code Automation (.NET + Local LLMs)


> **Disclaimer:**  
> Този проект е замислен като тестова среда за идеи и развиване на концепция (POC), а не като реална, пълнофункционална система.
> This project is intended to be a test environment for ideas and proof of concept (POC), rather than as a real, fully functional system.

@GV 2026


# CodeAutomation

**100% Local, Air-Gapped Multi-Agent C# Software Engineering Orchestrator** built on **.NET 10**, **Microsoft Agent Framework**, **Ollama**, and **Docker**.

`CodeAutomation` automates C# planning, TDD unit test generation, code implementation, sandboxed verification, and dual-agent architectural/quality reviews without sending source code or telemetry to external cloud services.

> **Architecture & Technical Deep Dive:**  
> For detailed system architecture, Clean Architecture rules, workflow state graphs, and internal design patterns, see **[ARCHITECTURE.md](./ARCHITECTURE.md)**.

---

## Key Features

* **100% Local LLM Inference:** Powered by a local **Ollama** server (`qwen2.5-coder:7b` or larger) with hot-reloadable model configuration.
* **Zero-Trust Docker Sandbox:** Executes `dotnet build` and `dotnet test` inside ephemeral containers (`https://microsoft.com`) with **networking completely disabled (`NetworkMode = "none"`)** and a read-only mounted local NuGet cache.
* **TDD & Self-Correction Loop:** Dedicated `Planner`, `TestWriter`, `Coder`, `CodeReviewer`, and `ArchitectGuardian` agents collaborate in a deterministic state graph with automatic compiler/review feedback loops.
* **Human-in-the-Loop Git Workflow:** Isolates all AI changes on a dedicated feature branch (`ai/task-...`) and awaits explicit human approval before finalizing.

---

## Quick Start & Running on a New Machine

### Prerequisites

Ensure the following tools are installed and running on your machine:

1. **[.NET 10 SDK](https://microsoft.com)**
2. **[Docker Desktop](https://docker.com)** (running in Linux containers mode)
3. **[Ollama](https://ollama.com)** installed and running locally (`http://localhost:11434`)

---

### Step 1: Pull the Local LLM & Docker SDK Image

Open a terminal and download the required Ollama model and .NET SDK sandbox image:

```bash
ollama pull qwen2.5-coder:7b
docker pull mcr.microsoft.com/dotnet/sdk:10.0
```

---

### Step 2: Clone & Run Automated Tests

```bash
git clone <your-repository-url>
cd CodeAutomation

# Run all fast unit & architecture tests (no external dependencies required)
dotnet test --filter "Category!=LiveOllama"

# (Optional) Verify the live Ollama tool-calling pipeline
dotnet test --filter "Category=LiveOllama"
```

---

### Step 3: Prepare a Target Git Repository (Offline NuGet Cache)

Because `DockerSandboxRunner` executes builds with `NetworkMode = "none"`, the target C# repository must be a valid Git repository with its NuGet packages pre-restored on the host machine at least once:

```bash
cd /path/to/TargetRepo
git init
dotnet restore
git add .
git commit -m "Initial commit"
```

---

### Step 4: Configure & Start the Orchestrator API

Default settings in `src/Orchestrator.Api/appsettings.json` (supports hot-reload while running):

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

Start the API:

```bash
dotnet run --project src/Orchestrator.Api
```

Verify health status:

```bash
curl http://localhost:5000/health (Note: add the correct port instead of 5000; depending on settings might need to use curl.exe instead of curl)
```

---

### Step 5: Stream a Coding Task & Approve Changes

(Note: add the correct port below instead of 5000; depending on settings might need to use curl.exe instead of curl)
1. **Submit a task** (replace `repositoryPath` with your local target repository path):

   ```bash
   curl -N -X POST http://localhost:5000/api/tasks/stream \
     -H "Content-Type: application/json" \
     -d '{
       "repositoryPath": "C:\\Temp\\DemoTargetRepo",
       "requirement": "Add a StringHelper utility class with a Reverse method and unit tests.",
       "maxIterations": 3
     }'
   ```

2. **Review & Approve:** Once the stream reaches `AwaitingHumanApproval`, inspect the generated feature branch (`ai/task-...`) in your target repository and finalize the commit:

   ```bash
   curl -X POST http://localhost:5000/api/tasks/approve \
     -H "Content-Type: application/json" \
     -d '{
       "repositoryPath": "C:\\Temp\\DemoTargetRepo",
       "finalCommitMessage": "feat: add StringHelper.Reverse with unit tests"
     }'
   ```

---

## Documentation

* **[ARCHITECTURE.md](./ARCHITECTURE.md)** — Clean Architecture boundaries, Multi-Agent workflow graph, AI client decorator pipeline, status & roadmap.