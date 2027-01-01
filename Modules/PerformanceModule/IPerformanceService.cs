using presensi_kpu_batu_be.Modules.PerformanceModule.Dto;
using presensi_kpu_batu_be.Modules.StatisticModule.Dto;

namespace presensi_kpu_batu_be.Modules.PerformanceModule
{
    public interface IPerformanceService
    {
        Task<DailyPerformanceResponseDto> SaveAsync(Guid userId, SaveDailyPerformanceDto dto);
        Task<DailyPerformanceResponseDto> UpdateAsync(Guid userId, Guid guid, UpdateDailyPerformanceDto dto);
        Task<List<DailyPerformanceResponseDto>> GetMyRecordsAsync(Guid userId, string? startDate, string? endDate);
        Task<DailyPerformanceResponseDto> GetMyRecordByDateAsync(Guid userId, string date);
        Task SaveWithLeaveRecordsAsync(LeaveRequest leave, List<DateOnly> workingDates);
        Task<List<PerformanceMonitoringItemResponse>> GetMonitoringAsync(Guid currentUserId, PerformanceMonitoringQueryParams query);
        Task<List<PerformanceMonitoringItemResponse>> GetHistoryAsync(Guid currentUserId, Guid? userId, string? startDate, string? endDate);
        Task<PerformanceMonitoringItemResponse> GetMonitoringDetailAsync(Guid currentUserId, Guid userId, string date);
        Task<List<PerformanceEmployeeResponse>> GetMonitoringUsersAsync(Guid currentUserId, string? departmentName);
        Task<List<PerformanceRecapResponse>> GetRecapAsync(Guid currentUserId, PerformanceRecapQueryParams query);
        Task<BulkReportResponseDto> GenerateRecapReportAsync(Guid currentUserId, PerformanceRecapQueryParams query);
    }
}
