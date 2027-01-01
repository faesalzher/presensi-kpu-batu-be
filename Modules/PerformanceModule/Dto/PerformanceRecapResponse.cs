namespace presensi_kpu_batu_be.Modules.PerformanceModule.Dto
{
    public class PerformanceRecapResponse
    {
        public Guid UserId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Nip { get; set; }
        public string? ProfileImageUrl { get; set; }
        public string? DepartmentName { get; set; }

        public int TotalWorkingDays { get; set; }
        public int Complete { get; set; }
        public int Incomplete { get; set; }
        public int NotFilled { get; set; }
        public int Leave { get; set; }
        public int Sick { get; set; }
        public int OfficialTravel { get; set; }

        // Hari lengkap dibanding hari kerja di luar cuti, sakit, dan DL (persen)
        public double CompletionRate { get; set; }
    }
}
