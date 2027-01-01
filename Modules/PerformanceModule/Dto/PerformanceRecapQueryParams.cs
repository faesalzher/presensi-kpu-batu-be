namespace presensi_kpu_batu_be.Modules.PerformanceModule.Dto
{
    public class PerformanceRecapQueryParams
    {
        public int Month { get; set; }
        public int Year { get; set; }
        public Guid? UserId { get; set; }
        public string? DepartmentName { get; set; }
    }
}
