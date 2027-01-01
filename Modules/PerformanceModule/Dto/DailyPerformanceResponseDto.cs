using System.Text.Json.Serialization;

namespace presensi_kpu_batu_be.Modules.PerformanceModule.Dto
{
    public class DailyPerformanceResponseDto
    {
        public Guid? Guid { get; set; }   // null jika belum ada record pada tanggal tersebut

        public DateOnly Date { get; set; }

        [JsonPropertyName("work_plan")]
        public string? WorkPlan { get; set; }

        [JsonPropertyName("work_output")]
        public string? WorkOutput { get; set; }

        public DateTime? CreatedAt { get; set; }

        public DateTime? UpdatedAt { get; set; }
    }
}
