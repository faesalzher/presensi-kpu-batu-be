using Application.Common.Exceptions;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using presensi_kpu_batu_be.Domain.Entities;
using presensi_kpu_batu_be.Domain.Enums;
using presensi_kpu_batu_be.Modules.PerformanceModule.Dto;
using presensi_kpu_batu_be.Modules.StatisticModule.Dto;
using System.Globalization;

namespace presensi_kpu_batu_be.Modules.PerformanceModule
{
    public class PerformanceService : IPerformanceService
    {
        // Dipakai untuk record otomatis sekaligus penentuan statusnya di monitoring
        private const string LeavePlan = "Cuti";
        private const string SickPlan = "Sakit";
        private const string OfficialTravelPlan = "Dinas Luar";

        private readonly AppDbContext _context;
        private readonly ITimeProviderService _timeProviderService;

        public PerformanceService(AppDbContext context, ITimeProviderService timeProviderService)
        {
            _context = context;
            _timeProviderService = timeProviderService;
        }

        public async Task<DailyPerformanceResponseDto> SaveAsync(Guid userId, SaveDailyPerformanceDto dto)
        {
            var date = dto.Date!.Value;
            EnsureValidDate(date);

            var record = await FindByDateAsync(userId, date);

            if (record == null)
            {
                record = new DailyPerformance
                {
                    Guid = Guid.NewGuid(),
                    UserId = userId,
                    Date = date
                };
                ApplyContent(record, dto);
                _context.DailyPerformance.Add(record);

                try
                {
                    await _context.SaveChangesAsync();
                    return ToResponse(record);
                }
                catch (DbUpdateException ex) when (IsDuplicateDate(ex))
                {
                    // Request lain lebih dulu menyimpan tanggal yang sama: ubah record tersebut
                    _context.Entry(record).State = EntityState.Detached;

                    var existing = await FindByDateAsync(userId, date);
                    if (existing == null)
                        throw;

                    record = existing;
                }
            }

            ApplyContent(record, dto);
            await _context.SaveChangesAsync();

            return ToResponse(record);
        }

        public async Task<DailyPerformanceResponseDto> UpdateAsync(Guid userId, Guid guid, UpdateDailyPerformanceDto dto)
        {
            // Record milik pegawai lain diperlakukan sama dengan record yang tidak ada
            var record = await _context.DailyPerformance
                .FirstOrDefaultAsync(x => x.Guid == guid && x.UserId == userId)
                ?? throw new NotFoundException("Data kinerja tidak ditemukan");

            ApplyContent(record, dto);
            await _context.SaveChangesAsync();

            return ToResponse(record);
        }

        public async Task<List<DailyPerformanceResponseDto>> GetMyRecordsAsync(Guid userId, string? startDate, string? endDate)
        {
            DateOnly? start = string.IsNullOrWhiteSpace(startDate) ? null : ParseDate(startDate, nameof(startDate));
            DateOnly? end = string.IsNullOrWhiteSpace(endDate) ? null : ParseDate(endDate, nameof(endDate));

            if (start > end)
                throw new BadRequestException("endDate tidak boleh lebih kecil dari startDate");

            var query = _context.DailyPerformance
                .AsNoTracking()
                .Where(x => x.UserId == userId);

            if (start.HasValue)
                query = query.Where(x => x.Date >= start.Value);
            if (end.HasValue)
                query = query.Where(x => x.Date <= end.Value);

            var records = await query
                .OrderByDescending(x => x.Date)
                .ToListAsync();

            return records.Select(ToResponse).ToList();
        }

        public async Task<DailyPerformanceResponseDto> GetMyRecordByDateAsync(Guid userId, string date)
        {
            var parsed = ParseDate(date, nameof(date));

            var record = await _context.DailyPerformance
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserId == userId && x.Date == parsed);

            return record == null
                ? new DailyPerformanceResponseDto { Date = parsed }
                : ToResponse(record);
        }

        public async Task<List<PerformanceMonitoringItemResponse>> GetMonitoringAsync(Guid currentUserId, PerformanceMonitoringQueryParams query)
        {
            if (string.IsNullOrWhiteSpace(query.StartDate) || string.IsNullOrWhiteSpace(query.EndDate))
                throw new BadRequestException("startDate dan endDate wajib diisi");

            var start = ParseDate(query.StartDate, "startDate");
            var end = ParseDate(query.EndDate, "endDate");

            if (end < start)
                throw new BadRequestException("endDate tidak boleh lebih kecil dari startDate");
            if (end.DayNumber - start.DayNumber > 366)
                throw new BadRequestException("Rentang tanggal maksimal 1 tahun");

            // Filter hanya mempersempit cakupan role, tidak pernah memperluasnya
            var usersQuery = FilterByDepartmentName(await GetScopedUsersAsync(currentUserId), query.DepartmentName);
            if (query.UserId.HasValue)
                usersQuery = usersQuery.Where(u => u.Guid == query.UserId.Value);

            var users = await ToEmployeeListAsync(usersQuery);
            if (users.Count == 0)
                return new List<PerformanceMonitoringItemResponse>();

            var userIds = users.Select(u => u.UserId).ToList();
            var records = await _context.DailyPerformance
                .AsNoTracking()
                .Where(x => userIds.Contains(x.UserId) && x.Date >= start && x.Date <= end)
                .ToDictionaryAsync(x => (x.UserId, x.Date));

            var results = new List<PerformanceMonitoringItemResponse>();

            for (var date = start; date <= end; date = date.AddDays(1))
            {
                if (!await _timeProviderService.IsWorkingDayAsync(date))
                    continue;

                foreach (var user in users)
                {
                    records.TryGetValue((user.UserId, date), out var record);
                    var item = ToMonitoringItem(user, date, record);

                    if (query.Status == null || item.Status == query.Status)
                        results.Add(item);
                }
            }

            return results;
        }

        public async Task<List<PerformanceMonitoringItemResponse>> GetHistoryAsync(Guid currentUserId, Guid? userId, string? startDate, string? endDate)
        {
            const int lookbackDays = 10;
            const int maxRecords = 7;

            // Default endDate mengikuti tanggal lokal aplikasi, bukan UTC server
            var end = ParseDate(
                string.IsNullOrWhiteSpace(endDate)
                    ? (await _timeProviderService.GetTodayWorkingInfoAsync()).Date
                    : endDate,
                nameof(endDate));
            var start = string.IsNullOrWhiteSpace(startDate)
                ? end.AddDays(-lookbackDays)
                : ParseDate(startDate, nameof(startDate));

            if (start > end)
                throw new BadRequestException("endDate tidak boleh lebih kecil dari startDate");

            var targetId = userId ?? currentUserId;
            var usersQuery = (await GetScopedUsersAsync(currentUserId)).Where(u => u.Guid == targetId);
            var user = (await ToEmployeeListAsync(usersQuery)).FirstOrDefault();
            if (user == null)
                return new List<PerformanceMonitoringItemResponse>();

            var records = await _context.DailyPerformance
                .AsNoTracking()
                .Where(x => x.UserId == targetId && x.Date >= start && x.Date <= end)
                .OrderByDescending(x => x.Date)
                .Take(maxRecords)
                .ToListAsync();

            return records.Select(r => ToMonitoringItem(user, r.Date, r)).ToList();
        }

        public async Task<PerformanceMonitoringItemResponse> GetMonitoringDetailAsync(Guid currentUserId, Guid userId, string date)
        {
            var parsed = ParseDate(date, nameof(date));

            var usersQuery = (await GetScopedUsersAsync(currentUserId)).Where(u => u.Guid == userId);
            var user = (await ToEmployeeListAsync(usersQuery)).FirstOrDefault()
                ?? throw new NotFoundException("Pegawai tidak ditemukan");

            var record = await _context.DailyPerformance
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserId == userId && x.Date == parsed);

            if (record == null && !await _timeProviderService.IsWorkingDayAsync(parsed))
                throw new NotFoundException("Tanggal tersebut bukan hari kerja dan tidak memiliki data kinerja");

            return ToMonitoringItem(user, parsed, record);
        }

        public async Task<List<PerformanceEmployeeResponse>> GetMonitoringUsersAsync(Guid currentUserId, string? departmentName)
        {
            var usersQuery = FilterByDepartmentName(await GetScopedUsersAsync(currentUserId), departmentName);

            return await ToEmployeeListAsync(usersQuery);
        }

        public async Task<List<PerformanceRecapResponse>> GetRecapAsync(Guid currentUserId, PerformanceRecapQueryParams query)
        {
            var (start, end) = GetMonthRange(query);
            var rows = await GetMonthlyRowsAsync(currentUserId, query, start, end);

            return ToRecap(rows);
        }

        public async Task<BulkReportResponseDto> GenerateRecapReportAsync(Guid currentUserId, PerformanceRecapQueryParams query)
        {
            var (start, end) = GetMonthRange(query);
            var rows = await GetMonthlyRowsAsync(currentUserId, query, start, end);

            if (rows.Count == 0)
                throw new BadRequestException("Tidak ada data pegawai untuk kriteria tersebut");

            using var workbook = new XLWorkbook();
            CreateRecapSheet(workbook, ToRecap(rows), query, start, end);
            CreateDetailSheet(workbook, rows);

            var uploadsDir = Path.Combine(Directory.GetCurrentDirectory(), "uploads", "reports");
            Directory.CreateDirectory(uploadsDir);

            // /uploads dapat diakses tanpa login, sehingga nama file dibuat tidak bisa ditebak
            var timestamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            var fileName = $"performance_report_{start:yyyy-MM}_{timestamp}_{Guid.NewGuid():N}.xlsx";

            workbook.SaveAs(Path.Combine(uploadsDir, fileName));

            return new BulkReportResponseDto
            {
                FileName = fileName,
                DownloadUrl = $"uploads/reports/{fileName}"
            };
        }

        private static (DateOnly start, DateOnly end) GetMonthRange(PerformanceRecapQueryParams query)
        {
            if (query.Month < 1 || query.Month > 12)
                throw new BadRequestException("month wajib diisi (1-12)");
            if (query.Year < 2000 || query.Year > 2100)
                throw new BadRequestException("year wajib diisi (2000-2100)");

            var start = new DateOnly(query.Year, query.Month, 1);
            return (start, start.AddMonths(1).AddDays(-1));
        }

        // Memakai data monitoring agar cakupan hak akses dan perhitungan status selalu sama
        private Task<List<PerformanceMonitoringItemResponse>> GetMonthlyRowsAsync(
            Guid currentUserId, PerformanceRecapQueryParams query, DateOnly start, DateOnly end)
        {
            return GetMonitoringAsync(currentUserId, new PerformanceMonitoringQueryParams
            {
                StartDate = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                EndDate = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                UserId = query.UserId,
                DepartmentName = query.DepartmentName
            });
        }

        private static List<PerformanceRecapResponse> ToRecap(List<PerformanceMonitoringItemResponse> rows)
        {
            return rows
                .GroupBy(x => x.UserId)
                .Select(g =>
                {
                    var user = g.First();
                    var recap = new PerformanceRecapResponse
                    {
                        UserId = user.UserId,
                        Name = user.Name,
                        Nip = user.Nip,
                        ProfileImageUrl = user.ProfileImageUrl,
                        DepartmentName = user.DepartmentName,
                        TotalWorkingDays = g.Count(),
                        Complete = g.Count(x => x.Status == PerformanceStatus.COMPLETE),
                        Incomplete = g.Count(x => x.Status == PerformanceStatus.INCOMPLETE),
                        NotFilled = g.Count(x => x.Status == PerformanceStatus.NOT_FILLED),
                        Leave = g.Count(x => x.Status == PerformanceStatus.LEAVE),
                        Sick = g.Count(x => x.Status == PerformanceStatus.SICK),
                        OfficialTravel = g.Count(x => x.Status == PerformanceStatus.OFFICIAL_TRAVEL)
                    };

                    var requiredDays = recap.Complete + recap.Incomplete + recap.NotFilled;
                    recap.CompletionRate = requiredDays > 0
                        ? Math.Round((double)recap.Complete / requiredDays * 100d, 2)
                        : 100d;

                    return recap;
                })
                .ToList();
        }

        private static void CreateRecapSheet(
            XLWorkbook workbook,
            List<PerformanceRecapResponse> recap,
            PerformanceRecapQueryParams query,
            DateOnly start,
            DateOnly end)
        {
            var ws = workbook.Worksheets.Add("Rekap Kinerja");

            var scope = query.UserId.HasValue ? recap[0].Name
                : !string.IsNullOrWhiteSpace(query.DepartmentName) ? recap[0].DepartmentName
                : "Sesuai hak akses";

            var culture = new CultureInfo("id-ID");
            var titles = new[]
            {
                "Rekap Kinerja Pegawai",
                $"Periode: {start.ToString("dd MMM yyyy", culture)} - {end.ToString("dd MMM yyyy", culture)}",
                $"Cakupan: {scope}"
            };

            var headers = new[]
            {
                "Nama Pegawai",
                "NIP",
                "Sub Bagian",
                "Hari Kerja Wajib",
                "Lengkap",
                "Tidak Lengkap",
                "Belum Diisi",
                "Cuti",
                "Sakit",
                "Dinas Luar",
                "Persentase Kelengkapan"
            };

            const int headerRow = 5;
            WriteHeader(ws, headerRow, headers);

            var row = headerRow + 1;
            foreach (var item in recap)
            {
                ws.Cell(row, 1).Value = item.Name;
                ws.Cell(row, 2).Value = item.Nip ?? string.Empty;
                ws.Cell(row, 3).Value = item.DepartmentName ?? "-";
                ws.Cell(row, 4).Value = item.TotalWorkingDays;
                ws.Cell(row, 5).Value = item.Complete;
                ws.Cell(row, 6).Value = item.Incomplete;
                ws.Cell(row, 7).Value = item.NotFilled;
                ws.Cell(row, 8).Value = item.Leave;
                ws.Cell(row, 9).Value = item.Sick;
                ws.Cell(row, 10).Value = item.OfficialTravel;
                ws.Cell(row, 11).Value = item.CompletionRate.ToString("0.00", CultureInfo.InvariantCulture) + "%";
                row++;
            }

            // Lebar kolom dihitung sebelum judul ditulis agar judul tidak melebarkan kolom pertama
            ws.Columns().AdjustToContents();

            for (var i = 0; i < titles.Length; i++)
            {
                ws.Cell(i + 1, 1).Value = titles[i];
                ws.Range(i + 1, 1, i + 1, headers.Length).Merge();
                ws.Cell(i + 1, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }

            ws.Cell(1, 1).Style.Font.Bold = true;
            ws.Cell(1, 1).Style.Font.FontSize = 16;
        }

        private static void CreateDetailSheet(XLWorkbook workbook, List<PerformanceMonitoringItemResponse> rows)
        {
            var ws = workbook.Worksheets.Add("Detail Kinerja");

            WriteHeader(ws, 1, "Tanggal", "Nama Pegawai", "NIP", "Sub Bagian", "Rencana Kinerja", "Output Kinerja", "Status");

            var row = 2;
            foreach (var item in rows)
            {
                ws.Cell(row, 1).Value = item.Date.ToDateTime(TimeOnly.MinValue);
                ws.Cell(row, 1).Style.DateFormat.Format = "dd/MM/yyyy";
                ws.Cell(row, 2).Value = item.Name;
                ws.Cell(row, 3).Value = item.Nip ?? string.Empty;
                ws.Cell(row, 4).Value = item.DepartmentName ?? "-";
                ws.Cell(row, 5).Value = ToCellText(item.WorkPlan);
                ws.Cell(row, 6).Value = ToCellText(item.WorkOutput);
                ws.Cell(row, 7).Value = GetStatusLabel(item.Status);
                row++;
            }

            ws.Columns().AdjustToContents();
            ws.Columns(5, 6).Width = 60;
            ws.Columns(5, 6).Style.Alignment.WrapText = true;
            ws.Range(2, 1, row - 1, 7).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            ws.SheetView.FreezeRows(1);
        }

        private static void WriteHeader(IXLWorksheet ws, int row, params string[] headers)
        {
            for (var i = 0; i < headers.Length; i++)
            {
                var cell = ws.Cell(row, i + 1);
                cell.Value = headers[i];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromArgb(0xE0, 0xE0, 0xE0);
            }
        }

        private static string ToCellText(string? value)
        {
            // Batas karakter satu sel Excel
            const int maxLength = 32767;

            if (value == null)
                return string.Empty;

            return value.Length > maxLength ? value[..maxLength] : value;
        }

        private static string GetStatusLabel(PerformanceStatus status)
        {
            return status switch
            {
                PerformanceStatus.COMPLETE => "Lengkap",
                PerformanceStatus.INCOMPLETE => "Tidak Lengkap",
                PerformanceStatus.LEAVE => LeavePlan,
                PerformanceStatus.SICK => SickPlan,
                PerformanceStatus.OFFICIAL_TRAVEL => OfficialTravelPlan,
                _ => "Belum Diisi"
            };
        }

        private async Task<IQueryable<User>> GetScopedUsersAsync(Guid currentUserId)
        {
            var currentUser = await _context.Users
                .AsNoTracking()
                .Where(u => u.Guid == currentUserId)
                .Select(u => new { u.Role, u.DepartmentId })
                .FirstOrDefaultAsync()
                ?? throw new NotFoundException("User tidak ditemukan");

            var users = _context.Users.AsNoTracking().Where(u => u.IsActive);
            var role = (currentUser.Role ?? string.Empty).Trim().ToLowerInvariant();

            return role switch
            {
                "admin" or "sekretaris" or "staf_sdm" or "kasubag_sdm" => users,
                "kasubag" when currentUser.DepartmentId != null =>
                    users.Where(u => u.DepartmentId == currentUser.DepartmentId),
                _ => users.Where(u => u.Guid == currentUserId)
            };
        }

        private IQueryable<User> FilterByDepartmentName(IQueryable<User> users, string? departmentName)
        {
            if (string.IsNullOrWhiteSpace(departmentName))
                return users;

            var normalized = departmentName.Trim().ToLower();
            var departmentIds = _context.Department
                .Where(d => d.Name.ToLower() == normalized)
                .Select(d => (Guid?)d.Guid);

            return users.Where(u => departmentIds.Contains(u.DepartmentId));
        }

        private async Task<List<PerformanceEmployeeResponse>> ToEmployeeListAsync(IQueryable<User> usersQuery)
        {
            var users = await usersQuery
                .OrderBy(u => u.Duk == null)
                .ThenBy(u => u.Duk)
                .ThenBy(u => u.FullName)
                .ToListAsync();

            var departmentNames = await _context.Department
                .AsNoTracking()
                .Select(d => new { d.Guid, d.Name })
                .ToDictionaryAsync(d => d.Guid, d => d.Name);

            return users.Select(u => new PerformanceEmployeeResponse
            {
                UserId = u.Guid,
                Name = u.FullName ?? string.Empty,
                Nip = u.Nip,
                ProfileImageUrl = u.ProfileImageUrl,
                DepartmentId = u.DepartmentId,
                DepartmentName = u.DepartmentId is { } id ? departmentNames.GetValueOrDefault(id) : null
            }).ToList();
        }

        private static PerformanceMonitoringItemResponse ToMonitoringItem(
            PerformanceEmployeeResponse user, DateOnly date, DailyPerformance? record)
        {
            return new PerformanceMonitoringItemResponse
            {
                Guid = record?.Guid,
                UserId = user.UserId,
                Name = user.Name,
                Nip = user.Nip,
                ProfileImageUrl = user.ProfileImageUrl,
                DepartmentName = user.DepartmentName,
                Date = date,
                WorkPlan = record?.WorkPlan,
                WorkOutput = record?.WorkOutput,
                Status = GetStatus(record?.WorkPlan, record?.WorkOutput)
            };
        }

        private static PerformanceStatus GetStatus(string? workPlan, string? workOutput)
        {
            var hasPlan = !string.IsNullOrWhiteSpace(workPlan);
            var hasOutput = !string.IsNullOrWhiteSpace(workOutput);

            return workPlan switch
            {
                LeavePlan => PerformanceStatus.LEAVE,
                SickPlan => PerformanceStatus.SICK,
                OfficialTravelPlan => PerformanceStatus.OFFICIAL_TRAVEL,
                _ when hasPlan && hasOutput => PerformanceStatus.COMPLETE,
                _ when hasPlan || hasOutput => PerformanceStatus.INCOMPLETE,
                _ => PerformanceStatus.NOT_FILLED
            };
        }

        // Menyimpan seluruh perubahan pending pada context (termasuk persetujuan pengajuan) dalam satu transaksi
        public async Task SaveWithLeaveRecordsAsync(LeaveRequest leave, List<DateOnly> workingDates)
        {
            var workPlan = leave.Type switch
            {
                LeaveRequestType.LEAVE => LeavePlan,
                LeaveRequestType.SICK => SickPlan,
                LeaveRequestType.DL => OfficialTravelPlan,
                _ => null
            };

            var records = new List<DailyPerformance>();

            if (workPlan != null && leave.Status == LeaveRequestStatus.APPROVED)
            {
                var filledDates = await GetFilledDatesAsync(leave.UserId, workingDates);

                records = workingDates
                    .Except(filledDates)
                    .Select(date => new DailyPerformance
                    {
                        Guid = Guid.NewGuid(),
                        UserId = leave.UserId,
                        Date = date,
                        WorkPlan = workPlan,
                        WorkOutput = Normalize(leave.Reason)
                    })
                    .ToList();

                _context.DailyPerformance.AddRange(records);
            }

            while (true)
            {
                try
                {
                    await _context.SaveChangesAsync();
                    return;
                }
                catch (DbUpdateException ex) when (IsDuplicateDate(ex))
                {
                    // Pegawai menyimpan Kinerja bersamaan dengan persetujuan: data pegawai dipertahankan
                    var filledDates = await GetFilledDatesAsync(leave.UserId, workingDates);
                    var duplicates = records
                        .Where(r => filledDates.Contains(r.Date) && _context.Entry(r).State == EntityState.Added)
                        .ToList();

                    if (duplicates.Count == 0)
                        throw;

                    foreach (var duplicate in duplicates)
                        _context.Entry(duplicate).State = EntityState.Detached;
                }
            }
        }

        private Task<List<DateOnly>> GetFilledDatesAsync(Guid userId, List<DateOnly> dates)
        {
            return _context.DailyPerformance
                .Where(x => x.UserId == userId && dates.Contains(x.Date))
                .Select(x => x.Date)
                .ToListAsync();
        }

        private Task<DailyPerformance?> FindByDateAsync(Guid userId, DateOnly date)
        {
            return _context.DailyPerformance
                .FirstOrDefaultAsync(x => x.UserId == userId && x.Date == date);
        }

        private static void ApplyContent(DailyPerformance record, UpdateDailyPerformanceDto dto)
        {
            if (dto.WorkPlan != null)
                record.WorkPlan = Normalize(dto.WorkPlan);
            if (dto.WorkOutput != null)
                record.WorkOutput = Normalize(dto.WorkOutput);

            var nothingSent = dto.WorkPlan == null && dto.WorkOutput == null;
            var nothingLeft = record.WorkPlan == null && record.WorkOutput == null;

            if (nothingSent || nothingLeft)
                throw new BadRequestException("work_plan atau work_output wajib diisi");
        }

        private static string? Normalize(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private static DateOnly ParseDate(string value, string name)
        {
            if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                throw new BadRequestException($"{name} tidak valid, gunakan format yyyy-MM-dd");

            EnsureValidDate(date);
            return date;
        }

        private static void EnsureValidDate(DateOnly date)
        {
            // Npgsql menyimpan MinValue/MaxValue sebagai -infinity/infinity
            if (date == DateOnly.MinValue || date == DateOnly.MaxValue)
                throw new BadRequestException("Tanggal tidak valid");
        }

        private static bool IsDuplicateDate(DbUpdateException ex)
        {
            return ex.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: "uq_daily_performance_user_id_date"
            };
        }

        private static DailyPerformanceResponseDto ToResponse(DailyPerformance record)
        {
            return new DailyPerformanceResponseDto
            {
                Guid = record.Guid,
                Date = record.Date,
                WorkPlan = record.WorkPlan,
                WorkOutput = record.WorkOutput,
                CreatedAt = record.CreatedAt,
                UpdatedAt = record.UpdatedAt
            };
        }
    }
}
