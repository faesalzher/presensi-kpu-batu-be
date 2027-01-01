using presensi_kpu_batu_be.Domain.Enums;
using System.Text.Json.Serialization;

namespace presensi_kpu_batu_be.Modules.PerformanceModule.Dto
{
    public class PerformanceMonitoringItemResponse
    {
        public Guid? Guid { get; set; }
        public Guid UserId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Nip { get; set; }
        public string? ProfileImageUrl { get; set; }
        public string? DepartmentName { get; set; }

        public DateOnly Date { get; set; }

        [JsonPropertyName("work_plan")]
        public string? WorkPlan { get; set; }

        [JsonPropertyName("work_output")]
        public string? WorkOutput { get; set; }

        public PerformanceStatus Status { get; set; }
    }
}
