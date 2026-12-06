using System.ComponentModel.DataAnnotations;

namespace Infrastructure.Configuration {

    public sealed class DockerSettings {
        public const string SectionName = "Docker";

        [Required(AllowEmptyStrings = false, ErrorMessage = "Docker SdkImage is required.")]
        public string SdkImage { get; set; } = "mcr.microsoft.com/dotnet/sdk:10.0";

        [Range(256, 32768, ErrorMessage = "MemoryLimitMb must be between 256 MB and 32768 MB.")]
        public long MemoryLimitMb { get; set; } = 2048; // 2 GB

        [Range(0.25, 16.0, ErrorMessage = "CpuLimit must be between 0.25 and 16 vCPUs.")]
        public double CpuLimit { get; set; } = 2.0; // 2 vCPU

        [Range(1, 30, ErrorMessage = "ExecutionTimeoutMinutes must be between 1 and 30 minutes.")]
        public int ExecutionTimeoutMinutes { get; set; } = 3;
    }
}
