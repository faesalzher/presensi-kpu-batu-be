using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace presensi_kpu_batu_be.Domain.Entities
{
    [Table("daily_performance")]
    [Index(nameof(UserId), nameof(Date), IsUnique = true, Name = "uq_daily_performance_user_id_date")]
    public class DailyPerformance : BaseEntity
    {
        [Key]
        [Column("guid")]
        public Guid Guid { get; set; }

        [Required]
        [Column("user_id")]
        public Guid UserId { get; set; }

        [Required]
        [Column("date")]
        public DateOnly Date { get; set; }

        [Column("work_plan")]
        public string? WorkPlan { get; set; }

        [Column("work_output")]
        public string? WorkOutput { get; set; }

        [ForeignKey(nameof(UserId))]
        public User? User { get; set; }
    }
}
