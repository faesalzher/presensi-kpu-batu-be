using Application.Common.Exceptions;
using Microsoft.EntityFrameworkCore;
using presensi_kpu_batu_be.Domain.Entities;
using presensi_kpu_batu_be.Domain.Enums;
using presensi_kpu_batu_be.Modules.GoogleDriveModule;
using presensi_kpu_batu_be.Modules.LeaveRequestModule.Dto;
using presensi_kpu_batu_be.Modules.FileMoudle.Dto;
using presensi_kpu_batu_be.Modules.PerformanceModule;

public class LeaveRequestService : ILeaveRequestService
{
    private readonly AppDbContext _context;
    private readonly IConfiguration _config;
    private readonly ITimeProviderService _timeProviderService;
    private readonly IPerformanceService _performanceService;

    public LeaveRequestService(AppDbContext context, ITimeProviderService timeProviderService,
        IConfiguration config, IPerformanceService performanceService)
    {
        _performanceService = performanceService;
        _config = config;
        _timeProviderService = timeProviderService; 
        _context = context;
    }

    public async Task<LeaveStatusResult> CheckUserLeaveStatusAsync(Guid userId, DateOnly date)
    {
        var leave = await _context.LeaveRequest
            .AsNoTracking().Where(l => l.UserId == userId &&
                l.Status == LeaveRequestStatus.APPROVED &&
                l.StartDate <= date &&
                l.EndDate >= date)
            .Select(l => new
            {
                l.Type
            })
            .FirstOrDefaultAsync();

        if (leave == null)
        {
            return new LeaveStatusResult
            {
                IsOnLeave = false
            };
        }

        return new LeaveStatusResult
        {
            IsOnLeave = true,
            LeaveType = leave.Type
        };
    }

    public async Task<List<Guid>> GetUserIdsOnLeaveAsync(DateOnly date)
    {
        return await _context.LeaveRequest
            .AsNoTracking()
            .Where(l =>
                l.Status == LeaveRequestStatus.APPROVED &&
                l.StartDate <= date &&
                l.EndDate >= date)
            .Select(l => l.UserId)
            .Distinct()
            .ToListAsync();
    }

    public async Task<LeaveRequest> CreateAsync(
     Guid userId,
     CreateLeaveRequestDto dto)
    {
        // =====================
        // Validasi tanggal
        // =====================
        if (dto.StartDate > dto.EndDate)
            throw new BadRequestException(
                "Start date cannot be after end date");

        // =====================
        // Validasi duplikasi pengajuan (PENDING/APPROVED) di range tanggal
        // =====================
        var hasActiveOverlap = await _context.LeaveRequest
            .AsNoTracking()
            .AnyAsync(l =>
                l.UserId == userId &&
                (l.Status == LeaveRequestStatus.PENDING || l.Status == LeaveRequestStatus.APPROVED) &&
                l.StartDate <= dto.EndDate &&
                l.EndDate >= dto.StartDate);

        if (hasActiveOverlap)
            throw new BadRequestException(
                "Anda sudah memiliki pengajuan cuti PENDING/APPROVED pada rentang tanggal yang dipilih");

        // =====================
        // Validasi hari libur
        // =====================
        var start = dto.StartDate;
        var end = dto.EndDate;

        var workingDates = new List<DateOnly>();

        for (var date = start; date <= end; date = date.AddDays(1))
        {
            if (await _timeProviderService.IsWorkingDayAsync(date))
                workingDates.Add(date);
        }

        if (!workingDates.Any())
            throw new BadRequestException(
                $"Tanggal {start:yyyy-MM-dd} s.d {end:yyyy-MM-dd} tidak memiliki hari kerja");


        // =====================
        // Validasi absen sudah lengkap
        // =====================
        var completedAttendances = await _context.Attendance
            .Where(x =>
                x.UserId == userId &&
                x.Status == WorkingStatus.PRESENT &&
                workingDates.Contains(x.Date)
            )
            .Select(x => x.Date)
            .ToListAsync();

        if (completedAttendances.Any())
            throw new BadRequestException(
                "Pengajuan izin tidak boleh mencakup hari yang sudah presensi lengkap. " +
                "Silakan ajukan izin hanya untuk tanggal yang bermasalah.");

        // =====================
        // Validasi attachment
        // =====================
        if (dto.Attachment == null)
            throw new BadRequestException("Attachment is required");

        if (dto.Attachment.Length > 2_000_000)
            throw new BadRequestException("Max file size is 2MB");

        var allowedTypes = new[]
        {
        "application/pdf",
        "image/jpeg",
        "image/jpg",
        "image/png"
    };

        if (!allowedTypes.Contains(dto.Attachment.ContentType))
            throw new BadRequestException("Invalid file type");

        // =====================
        // Buat LeaveRequest
        // =====================
        var leave = new LeaveRequest
        {
            Guid = Guid.NewGuid(),
            UserId = userId,
            DepartmentId = dto.DepartmentId,
            Type = dto.Type,
            Status = LeaveRequestStatus.PENDING,
            StartDate = dto.StartDate,
            EndDate = dto.EndDate,
            Reason = dto.Reason,
            CreatedAt = DateTime.UtcNow,
            UsrCrt = userId.ToString()
        };

        _context.LeaveRequest.Add(leave);

        // =====================
        // Upload file
        // =====================
        var (storedFileName, filePath) =
            await SaveLeaveAttachmentAsync(dto.Attachment);

        // =====================
        // Simpan file_metadata
        // =====================
        var fileMetadata = new FileMetadata
        {
            Guid = Guid.NewGuid(),
            FileName = storedFileName,
            OriginalName = dto.Attachment.FileName,
            MimeType = dto.Attachment.ContentType,
            Size = dto.Attachment.Length,
            Path = filePath,
            Category = FileCategory.PERMISSION,
            UserId = userId,
            RelatedId = leave.Guid,
            IsTemporary = false,
            CreatedAt = DateTime.UtcNow,
            UsrCrt = userId.ToString()
        };

        _context.FileMetadata.Add(fileMetadata);

        // NOTE: attendance adjustments moved to ReviewAsync when status becomes APPROVED

        await _context.SaveChangesAsync();

        return leave;
    }



    private async Task<(string fileName, string fileUrl)> SaveLeaveAttachmentAsync(
    IFormFile file)
    {
        var rootPath = Path.Combine(
            Directory.GetCurrentDirectory(),
            "uploads",
            "leave",
            DateTime.UtcNow.Year.ToString(),
            DateTime.UtcNow.Month.ToString("D2")
        );

        if (!Directory.Exists(rootPath))
            Directory.CreateDirectory(rootPath);

        var extension = Path.GetExtension(file.FileName);
        var safeFileName = $"leave_{Guid.NewGuid()}{extension}";
        var fullPath = Path.Combine(rootPath, safeFileName);

        await using var stream = new FileStream(fullPath, FileMode.Create);
        await file.CopyToAsync(stream);

        // URL publik (sesuaikan domain kamu)
        var fileUrl = $"{_config["App:BaseUrl"]}/uploads/leave/{DateTime.UtcNow.Year}/{DateTime.UtcNow.Month:D2}/{safeFileName}";

        return (safeFileName, fileUrl);
    }



    public async Task<List<LeaveRequestResponseDto>> GetMyLeaveRequests(Guid userId)
    {
            var data = await _context.LeaveRequest
                .Where(x => x.UserId == userId)
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync();

            return data.Select(x => new LeaveRequestResponseDto
            {
                Guid = x.Guid,
                UserId = x.UserId,
                DepartmentId = x.DepartmentId,
                Type = x.Type.ToString(),
                Status = x.Status.ToString(),

                StartDate = x.StartDate.ToDateTime(TimeOnly.MinValue),
                EndDate = x.EndDate.ToDateTime(TimeOnly.MinValue),

                Reason = x.Reason,
                Comments = x.Comments,

                // populate attachment from file_metadata (latest non-temporary PERMISSION)
                Attachment = _context.FileMetadata
                    .Where(f => f.RelatedId == x.Guid && f.Category == FileCategory.PERMISSION && !f.IsTemporary)
                    .OrderByDescending(f => f.CreatedAt)
                    .Select(f => new FileMetadataDto
                    {
                        Guid = f.Guid,
                        FileName = f.FileName,
                        OriginalName = f.OriginalName,
                        MimeType = f.MimeType,
                        Size = f.Size,
                        Path = f.Path,
                        Category = f.Category
                    })
                    .FirstOrDefault()
            }).ToList();
        }

        // New: get single leave request by guid
        public async Task<LeaveRequestResponseDto?> GetByGuidAsync(Guid guid)
        {
            var row = await _context.LeaveRequest
                .AsNoTracking()
                .Where(l => l.Guid == guid)
                .GroupJoin(
                    _context.Users.AsNoTracking(),
                    l => l.UserId,
                    u => u.Guid,
                    (l, users) => new { l, users }
                )
                .SelectMany(
                    x => x.users.DefaultIfEmpty(),
                    (x, u) => new { Leave = x.l, User = u }
                )
                .Select(x => new LeaveRequestResponseDto
                {
                    Guid = x.Leave.Guid,
                    UserId = x.Leave.UserId,
                    DepartmentId = x.Leave.DepartmentId,
                    UserName = x.User != null ? x.User.FullName : null,
                    Nip = x.User != null ? x.User.Nip : null,
                    ProfileImageUrl = x.User != null ? x.User.ProfileImageUrl : null,
                    Type = x.Leave.Type.ToString(),
                    Status = x.Leave.Status.ToString(),
                    StartDate = x.Leave.StartDate.ToDateTime(TimeOnly.MinValue),
                    EndDate = x.Leave.EndDate.ToDateTime(TimeOnly.MinValue),
                    Reason = x.Leave.Reason,
                    Attachment = _context.FileMetadata
                        .Where(f => f.RelatedId == x.Leave.Guid && f.Category == FileCategory.PERMISSION && !f.IsTemporary)
                        .OrderByDescending(f => f.CreatedAt)
                        .Select(f => new FileMetadataDto
                        {
                            Guid = f.Guid,
                            FileName = f.FileName,
                            OriginalName = f.OriginalName,
                            MimeType = f.MimeType,
                            Size = f.Size,
                            Path = f.Path,
                            Category = f.Category
                        })
                        .FirstOrDefault()
                })
                .FirstOrDefaultAsync();

            return row;
        }

    public async Task<List<LeaveRequestResponseDto>> GetPendingLeaveRequestsAsync(Guid? departmentId)
    {
        var q = _context.LeaveRequest.AsNoTracking()
            .Where(l => l.Status == LeaveRequestStatus.PENDING);

        if (departmentId.HasValue)
            q = q.Where(l => l.DepartmentId == departmentId.Value);

        var data = await q.OrderByDescending(l => l.CreatedAt).ToListAsync();

        return data.Select(x => new LeaveRequestResponseDto
        {
            Guid = x.Guid,
            UserId = x.UserId,
            DepartmentId = x.DepartmentId,
            Type = x.Type.ToString(),
            Status = x.Status.ToString(),
            StartDate = x.StartDate.ToDateTime(TimeOnly.MinValue),
            EndDate = x.EndDate.ToDateTime(TimeOnly.MinValue),
            Reason = x.Reason,
            Attachment = _context.FileMetadata
                .Where(f => f.RelatedId == x.Guid && f.Category == FileCategory.PERMISSION && !f.IsTemporary)
                .OrderByDescending(f => f.CreatedAt)
                .Select(f => new FileMetadataDto
                {
                    Guid = f.Guid,
                    FileName = f.FileName,
                    OriginalName = f.OriginalName,
                    MimeType = f.MimeType,
                    Size = f.Size,
                    Path = f.Path,
                    Category = f.Category
                })
                .FirstOrDefault()
        }).ToList();
    }

    public async Task<List<LeaveRequestResponseDto>> QueryLeaveRequestsAsync(QueryLeaveRequestsDto? query)
    {
        var q = _context.LeaveRequest.AsNoTracking().AsQueryable();

        if (query?.UserId is { } userId)
            q = q.Where(l => l.UserId == userId);

        if (query?.DepartmentId is { } deptId)
            q = q.Where(l => l.DepartmentId == deptId);

        if (query?.Type is { Count: > 0 } types)
        {
            var parsedTypes = new HashSet<LeaveRequestType>();
            foreach (var t in types.Where(x => !string.IsNullOrWhiteSpace(x)))
                if (Enum.TryParse<LeaveRequestType>(t, true, out var parsed))
                    parsedTypes.Add(parsed);

            if (parsedTypes.Count > 0)
                q = q.Where(l => parsedTypes.Contains(l.Type));
            else
                q = q.Where(_ => false);
        }

        if (query?.Status is { Count: > 0 } statuses)
        {
            var parsedStatuses = new HashSet<LeaveRequestStatus>();
            foreach (var s in statuses.Where(x => !string.IsNullOrWhiteSpace(x)))
                if (Enum.TryParse<LeaveRequestStatus>(s, true, out var parsed))
                    parsedStatuses.Add(parsed);

            if (parsedStatuses.Count > 0)
                q = q.Where(l => parsedStatuses.Contains(l.Status));
            else
                q = q.Where(_ => false);
        }

        DateOnly? startFrom = query?.StartDateFrom is { } sdf ? DateOnly.FromDateTime(sdf.ToUniversalTime()) : null;
        DateOnly? startTo = query?.StartDateTo is { } sdt ? DateOnly.FromDateTime(sdt.ToUniversalTime()) : null;
        DateOnly? endFrom = query?.EndDateFrom is { } edf ? DateOnly.FromDateTime(edf.ToUniversalTime()) : null;
        DateOnly? endTo = query?.EndDateTo is { } edt ? DateOnly.FromDateTime(edt.ToUniversalTime()) : null;

        if (startFrom.HasValue)
            q = q.Where(l => l.StartDate >= startFrom.Value);
        if (startTo.HasValue)
            q = q.Where(l => l.StartDate <= startTo.Value);

        if (endFrom.HasValue)
            q = q.Where(l => l.EndDate >= endFrom.Value);
        if (endTo.HasValue)
            q = q.Where(l => l.EndDate <= endTo.Value);

        var rows = await q
            .OrderByDescending(l => l.CreatedAt)
            .GroupJoin( 
                _context.Users.AsNoTracking(),
                l => l.UserId,
                u => u.Guid,
                (l, users) => new { l, users }
            )
            .SelectMany(
                x => x.users.DefaultIfEmpty(),
                (x, u) => new { Leave = x.l, User = u }
            )
            .ToListAsync();

        return rows.Select(x => new LeaveRequestResponseDto
        {
            Guid = x.Leave.Guid,
            UserId = x.Leave.UserId,
            DepartmentId = x.Leave.DepartmentId,
            UserName = x.User != null ? x.User.FullName : null,
            Nip = x.User != null ? x.User.Nip : null,
            ProfileImageUrl = x.User != null ? x.User.ProfileImageUrl : null,
            Type = x.Leave.Type.ToString(),
            Status = x.Leave.Status.ToString(),
            StartDate = x.Leave.StartDate.ToDateTime(TimeOnly.MinValue),
            EndDate = x.Leave.EndDate.ToDateTime(TimeOnly.MinValue),
            Reason = x.Leave.Reason,
            Attachment = _context.FileMetadata
                .Where(f => f.RelatedId == x.Leave.Guid && f.Category == FileCategory.PERMISSION && !f.IsTemporary)
                .OrderByDescending(f => f.CreatedAt)
                .Select(f => new FileMetadataDto
                {
                    Guid = f.Guid,
                    FileName = f.FileName,
                    OriginalName = f.OriginalName,
                    MimeType = f.MimeType,
                    Size = f.Size,
                    Path = f.Path,
                    Category = f.Category
                })
                .FirstOrDefault()
        }).ToList();
    }

    public async Task<LeaveRequest> ReviewAsync(Guid guid, ReviewLeaveRequestDto dto, Guid reviewerUserId)
    {
        var leave = await _context.LeaveRequest
            .FirstOrDefaultAsync(l => l.Guid == guid);

        if (leave == null)
            throw new NotFoundException("Leave request not found");

        if (leave.Status != LeaveRequestStatus.PENDING)
            throw new BadRequestException("Leave request has already been reviewed");

        leave.Status = dto.Status;
        leave.ReviewedAt = DateTime.UtcNow;
        leave.Comments = dto.Comments;
        leave.UsrUpd = reviewerUserId.ToString();

        if (dto.Status == LeaveRequestStatus.REJECTED)
        {
            await _context.SaveChangesAsync();
            return leave;
        }

        if (dto.Status == LeaveRequestStatus.APPROVED)
        {
            var start = leave.StartDate;
            var end = leave.EndDate;

            var workingDates = new List<DateOnly>();
            for (var date = start; date <= end; date = date.AddDays(1))
            {
                if (await _timeProviderService.IsWorkingDayAsync(date))
                    workingDates.Add(date);
            }

            if (!workingDates.Any())
                throw new BadRequestException(
                    $"Tanggal {start:yyyy-MM-dd} s.d {end:yyyy-MM-dd} tidak memiliki hari kerja");

            static WorkingStatus MapLeaveTypeToWorkingStatus(LeaveRequestType t) => t switch
            {
                LeaveRequestType.SICK => WorkingStatus.SICK,
                LeaveRequestType.LEAVE => WorkingStatus.ON_LEAVE,
                LeaveRequestType.DL => WorkingStatus.OFFICIAL_TRAVEL,
                _ => WorkingStatus.ON_LEAVE
            };

            var mappedStatus = MapLeaveTypeToWorkingStatus(leave.Type);

            foreach (var date in workingDates)
            {
                var attendance = await _context.Attendance
                    .FirstOrDefaultAsync(a => a.UserId == leave.UserId && a.Date == date);

                if (attendance == null)
                {
                    attendance = new Attendance
                    {
                        Guid = Guid.NewGuid(),
                        UserId = leave.UserId,
                        DepartmentId = leave.DepartmentId,
                        Date = date,
                        Status = mappedStatus,
                        CheckInTime = null,
                        CheckOutTime = null,
                        WorkHours = 0m,
                        LateMinutes = null
                    };

                    _context.Attendance.Add(attendance);

                    var orphanViolations = await _context.AttendanceViolation
                        .Where(v => v.AttendanceId == attendance.Guid)
                        .ToListAsync();

                    if (orphanViolations.Any())
                        _context.AttendanceViolation.RemoveRange(orphanViolations);
                }
                else
                {
                    var existingViolations = await _context.AttendanceViolation
                        .Where(v => v.AttendanceId == attendance.Guid)
                        .ToListAsync();

                    if (existingViolations.Any())
                        _context.AttendanceViolation.RemoveRange(existingViolations);

                    attendance.Status = mappedStatus;
                    attendance.WorkHours = 0m;
                    attendance.LateMinutes = null;
                    attendance.CheckInNotes = null;
                    attendance.CheckOutNotes = null;
                    attendance.CheckInPhotoId = null;
                    attendance.CheckOutPhotoId = null;
                }
            }

            await _performanceService.SaveWithLeaveRecordsAsync(leave, workingDates);
            return leave;
        }

        await _context.SaveChangesAsync();
        return leave;
    }
}
