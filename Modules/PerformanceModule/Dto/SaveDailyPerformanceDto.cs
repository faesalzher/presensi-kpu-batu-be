using System.ComponentModel.DataAnnotations;

namespace presensi_kpu_batu_be.Modules.PerformanceModule.Dto
{
    public class SaveDailyPerformanceDto : UpdateDailyPerformanceDto
    {
        [Required]
        public DateOnly? Date { get; set; }   // yyyy-MM-dd
    }
}
