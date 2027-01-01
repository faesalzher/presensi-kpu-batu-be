using presensi_kpu_batu_be.Domain.Enums;

namespace presensi_kpu_batu_be.Modules.PerformanceModule.Dto
{
    public class PerformanceMonitoringQueryParams
    {
        public string? StartDate { get; set; }   // yyyy-MM-dd
        public string? EndDate { get; set; }
        public Guid? UserId { get; set; }
        public string? DepartmentName { get; set; }
        public PerformanceStatus? Status { get; set; }
    }
}
