using System;
using System.Collections.Generic;
using System.Text;

namespace Domain.Enums {
    /// <summary>
    /// To keep track on which stage of the graph is currently in (important for Checkpointing and Logs).
    /// </summary>
    public enum WorkflowStage {
        Initialized,
        Planning,
        TestGeneration,
        Coding,
        Verification,
        Reviewing,
        AwaitingHumanApproval,
        Completed,
        Failed
    }
}
