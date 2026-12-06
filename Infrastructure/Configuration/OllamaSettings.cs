using System.ComponentModel.DataAnnotations;

namespace Infrastructure.Configuration {
    public sealed class OllamaSettings {
        public const string SectionName = "Ollama";

        [Required(ErrorMessage = "Ollama Endpoint is required.")]
        [Url(ErrorMessage = "Ollama Endpoint must be a valid URL (e.g., http://localhost:11434).")]
        public string Endpoint { get; set; } = "http://localhost:11434";
        [Required(AllowEmptyStrings = false, ErrorMessage = "ReasoningModel cannot be empty.")]
        public string ReasoningModel { get; set; } = "qwen2.5-coder:7b";
        [Required(AllowEmptyStrings = false, ErrorMessage = "CodingModel cannot be empty.")]
        public string CodingModel { get; set; } = "qwen2.5-coder:7b";
        [Range(1, 120, ErrorMessage = "TimeoutMinutes must be between 1 and 120 minutes.")]
        public int TimeoutMinutes { get; set; } = 10;
    }
}
