using System.Text.Json.Serialization;

namespace presensi_kpu_batu_be.Modules.PerformanceModule.Dto
{
    // null / tidak dikirim = nilai lama dipertahankan, string kosong = field dikosongkan
    public class UpdateDailyPerformanceDto
    {
        [JsonPropertyName("work_plan")]
        public string? WorkPlan { get; set; }

        [JsonPropertyName("work_output")]
        public string? WorkOutput { get; set; }
    }
}
