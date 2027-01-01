namespace presensi_kpu_batu_be.Modules.PerformanceModule.Dto
{
    public class PerformanceEmployeeResponse
    {
        public Guid UserId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Nip { get; set; }
        public string? ProfileImageUrl { get; set; }
        public Guid? DepartmentId { get; set; }
        public string? DepartmentName { get; set; }
    }
}
