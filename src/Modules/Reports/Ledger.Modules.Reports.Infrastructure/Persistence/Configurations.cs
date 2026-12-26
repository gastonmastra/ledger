using Ledger.Modules.Reports.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ledger.Modules.Reports.Infrastructure.Persistence;

internal sealed class ReportFileConfiguration : IEntityTypeConfiguration<ReportFile>
{
    public void Configure(EntityTypeBuilder<ReportFile> builder)
    {
        builder.ToTable("report_files");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.OwnerId).IsRequired();
        builder.HasIndex(x => new { x.OwnerId, x.CreatedAt });

        builder.Property(x => x.Type).HasConversion<string>().IsRequired().HasMaxLength(30);
        builder.Property(x => x.From).IsRequired();
        builder.Property(x => x.To).IsRequired();
        builder.Property(x => x.TimeZone).IsRequired().HasMaxLength(ReportFile.TimeZoneMaxLength);
        builder.Property(x => x.Language).IsRequired().HasMaxLength(2);
        builder.Property(x => x.WalletIds).IsRequired();

        builder.Property(x => x.Status).HasConversion<string>().IsRequired().HasMaxLength(20);
        builder.HasIndex(x => x.Status);

        builder.Property(x => x.FailureReason).HasMaxLength(ReportFile.FailureReasonMaxLength);
        builder.Property(x => x.ObjectKey).HasMaxLength(200);
        builder.Property(x => x.FileName).IsRequired().HasMaxLength(200);
        builder.Property(x => x.SizeBytes);
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CompletedAt);
        builder.Property(x => x.ExpiresAt);
        builder.Property(x => x.DataPurgedAt);

        // A report can be deleted or given up while its file is being generated: only one of them wins.
        builder.Property<uint>("RowVersion").IsRowVersion();
    }
}
