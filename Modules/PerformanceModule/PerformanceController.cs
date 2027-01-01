using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using presensi_kpu_batu_be.Modules.PerformanceModule.Dto;
using System.Security.Claims;

namespace presensi_kpu_batu_be.Modules.PerformanceModule
{
    [ApiController]
    [Route("performance")]
    [Authorize]
    public class PerformanceController : ControllerBase
    {
        private readonly IPerformanceService _performanceService;

        public PerformanceController(IPerformanceService performanceService)
        {
            _performanceService = performanceService;
        }

        // POST /performance
        [HttpPost]
        public async Task<IActionResult> Save([FromBody] SaveDailyPerformanceDto dto)
        {
            var userId = GetUserGuid();
            var result = await _performanceService.SaveAsync(userId, dto);
            return Ok(result);
        }

        // PUT /performance/{guid}
        [HttpPut("{guid:guid}")]
        public async Task<IActionResult> Update(Guid guid, [FromBody] UpdateDailyPerformanceDto dto)
        {
            var userId = GetUserGuid();
            var result = await _performanceService.UpdateAsync(userId, guid, dto);
            return Ok(result);
        }

        // GET /performance/my-records?startDate=yyyy-MM-dd&endDate=yyyy-MM-dd
        [HttpGet("my-records")]
        public async Task<IActionResult> GetMyRecords([FromQuery] string? startDate, [FromQuery] string? endDate)
        {
            var userId = GetUserGuid();
            var result = await _performanceService.GetMyRecordsAsync(userId, startDate, endDate);
            return Ok(result);
        }

        // GET /performance/my-records/{date}
        [HttpGet("my-records/{date}")]
        public async Task<IActionResult> GetMyRecordByDate(string date)
        {
            var userId = GetUserGuid();
            var result = await _performanceService.GetMyRecordByDateAsync(userId, date);
            return Ok(result);
        }

        // GET /performance?startDate=yyyy-MM-dd&endDate=yyyy-MM-dd&userId=&departmentName=&status=
        [HttpGet]
        public async Task<IActionResult> GetMonitoring([FromQuery] PerformanceMonitoringQueryParams query)
        {
            var result = await _performanceService.GetMonitoringAsync(GetUserGuid(), query);
            return Ok(result);
        }

        // GET /performance/history?userId=&startDate=&endDate=
        [HttpGet("history")]
        public async Task<IActionResult> GetHistory(
            [FromQuery] Guid? userId, [FromQuery] string? startDate, [FromQuery] string? endDate)
        {
            var result = await _performanceService.GetHistoryAsync(GetUserGuid(), userId, startDate, endDate);
            return Ok(result);
        }

        // GET /performance/users?departmentName=
        [HttpGet("users")]
        public async Task<IActionResult> GetMonitoringUsers([FromQuery] string? departmentName)
        {
            var result = await _performanceService.GetMonitoringUsersAsync(GetUserGuid(), departmentName);
            return Ok(result);
        }

        // GET /performance/users/{userId}/{date}
        [HttpGet("users/{userId:guid}/{date}")]
        public async Task<IActionResult> GetMonitoringDetail(Guid userId, string date)
        {
            var result = await _performanceService.GetMonitoringDetailAsync(GetUserGuid(), userId, date);
            return Ok(result);
        }

        // GET /performance/recap?month=&year=&userId=&departmentName=
        [HttpGet("recap")]
        public async Task<IActionResult> GetRecap([FromQuery] PerformanceRecapQueryParams query)
        {
            var result = await _performanceService.GetRecapAsync(GetUserGuid(), query);
            return Ok(result);
        }

        // POST /performance/generate-bulk-report
        [HttpPost("generate-bulk-report")]
        public async Task<IActionResult> GenerateBulkReport([FromBody] PerformanceRecapQueryParams request)
        {
            var result = await _performanceService.GenerateRecapReportAsync(GetUserGuid(), request);

            return Ok(new
            {
                success = true,
                message = "Report generated",
                data = result
            });
        }

        private Guid GetUserGuid()
        {
            var sub = User.FindFirstValue(ClaimTypes.NameIdentifier)
                      ?? User.FindFirstValue("sub");

            if (string.IsNullOrEmpty(sub))
                throw new UnauthorizedAccessException("User ID (sub) not found in token");

            return Guid.Parse(sub);
        }
    }
}
