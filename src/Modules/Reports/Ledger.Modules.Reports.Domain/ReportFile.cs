using Ledger.BuildingBlocks.Domain;

namespace Ledger.Modules.Reports.Domain;

public enum ReportType
{
    /// <summary>Every movement of the period and the history of what was changed.</summary>
    LedgerAudit
}

public enum ReportStatus
{
    /// <summary>Waiting for its data or being generated.</summary>
    Pending,
    /// <summary>The file can be downloaded until it expires.</summary>
    Completed,
    Failed,
    /// <summary>The file was deleted.</summary>
    Expired
}

public static class ReportLanguages
{
    public const string English = "en";
    public const string Spanish = "es";

    public static bool IsSupported(string? language) => language is English or Spanish;
}

/// <summary>Why a report failed: stable codes that the clients translate.</summary>
public static class ReportFailures
{
    /// <summary>Nobody answered in time.</summary>
    public const string TimedOut = "report.timed_out";
    /// <summary>The data has a format this version cannot read.</summary>
    public const string UnsupportedData = "report.unsupported_data";
}

/// <summary>A report requested by a user: it is generated in the background and its file kept for a few days.</summary>
public sealed class ReportFile
{
    /// <summary>Reports a user can have in progress at the same time.</summary>
    public const int MaxPending = 3;
    public const int FailureReasonMaxLength = 500;
    public const int TimeZoneMaxLength = 100;

    public static readonly TimeSpan MaxPeriod = TimeSpan.FromDays(3 * 366);
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>
    /// The messages of a report are retried for about three minutes and then dead-lettered: a report
    /// pending for longer than this will never be answered.
    /// </summary>
    public static readonly TimeSpan PendingTimeout = TimeSpan.FromMinutes(10);

    private ReportFile()
    {
        TimeZone = null!;
        Language = null!;
        WalletIds = null!;
        FileName = null!;
    }

    public Guid Id { get; private set; }
    public Guid OwnerId { get; private set; }
    public ReportType Type { get; private set; }

    /// <summary>First instant of the period.</summary>
    public DateTimeOffset From { get; private set; }

    /// <summary>Last instant of the period (included).</summary>
    public DateTimeOffset To { get; private set; }

    /// <summary>IANA time zone of the dates in the file.</summary>
    public string TimeZone { get; private set; }

    public string Language { get; private set; }

    /// <summary>Only these wallets; empty means everything.</summary>
    public List<Guid> WalletIds { get; private set; }

    public ReportStatus Status { get; private set; }
    public string? FailureReason { get; private set; }

    /// <summary>Where the file is stored; null while there is none.</summary>
    public string? ObjectKey { get; private set; }

    public string FileName { get; private set; }
    public long? SizeBytes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>When it was completed or failed.</summary>
    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    /// <summary>When the data the ledger prepared for it was deleted from the storage.</summary>
    public DateTimeOffset? DataPurgedAt { get; private set; }

    /// <summary>Key of the generated file. Deterministic: generating it again replaces it.</summary>
    public static string FileKeyOf(Guid reportId) => $"files/{reportId}.xlsx";

    public static ReportFile Request(
        Guid ownerId,
        ReportType type,
        DateTimeOffset from,
        DateTimeOffset to,
        TimeZoneInfo zone,
        string language,
        IEnumerable<Guid> walletIds,
        int pendingReports,
        DateTimeOffset now)
    {
        if (to <= from)
            throw new DomainException("report.invalid_period", "The end of the period must be after its start.");

        if (to - from > MaxPeriod)
            throw new DomainException("report.period_too_long", "The period can be at most three years.");

        if (!ReportLanguages.IsSupported(language))
            throw new DomainException("report.unsupported_language", $"The language '{language}' is not supported.");

        if (pendingReports >= MaxPending)
            throw new DomainException(
                "report.too_many_pending",
                $"You already have {MaxPending} reports in progress. Wait for one of them to finish.");

        return new ReportFile
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            Type = type,
            From = from,
            To = to,
            TimeZone = zone.Id,
            Language = language,
            WalletIds = walletIds.Distinct().ToList(),
            Status = ReportStatus.Pending,
            FileName = FormattableString.Invariant(
                $"ledger-audit-{TimeZoneInfo.ConvertTime(from, zone):yyyy-MM-dd}_{TimeZoneInfo.ConvertTime(to, zone):yyyy-MM-dd}.xlsx"),
            CreatedAt = now
        };
    }

    /// <summary>The file is stored. Returns false (and changes nothing) when the report is no longer pending.</summary>
    public bool Complete(string objectKey, long sizeBytes, DateTimeOffset now)
    {
        if (Status != ReportStatus.Pending)
            return false;

        Status = ReportStatus.Completed;
        ObjectKey = objectKey;
        SizeBytes = sizeBytes;
        CompletedAt = now;
        ExpiresAt = now + Lifetime;

        return true;
    }

    /// <summary>It will not be generated. Returns false (and changes nothing) when the report is no longer pending.</summary>
    public bool Fail(string reason, DateTimeOffset now)
    {
        if (Status != ReportStatus.Pending)
            return false;

        Status = ReportStatus.Failed;
        FailureReason = reason.Length > FailureReasonMaxLength ? reason[..FailureReasonMaxLength] : reason;
        CompletedAt = now;

        return true;
    }

    /// <summary>The file was deleted because its time was over.</summary>
    public bool Expire(DateTimeOffset now)
    {
        if (Status != ReportStatus.Completed || !IsOverdue(now))
            return false;

        Status = ReportStatus.Expired;
        ObjectKey = null;

        return true;
    }

    public void MarkDataPurged(DateTimeOffset now)
    {
        if (Status != ReportStatus.Pending)
            DataPurgedAt ??= now;
    }

    /// <summary>The status a user sees: a report expires on time even if its file has not been deleted yet.</summary>
    public ReportStatus StatusAt(DateTimeOffset now)
        => Status == ReportStatus.Completed && IsOverdue(now) ? ReportStatus.Expired : Status;

    /// <summary>Key of the file, when it can be downloaded.</summary>
    public string DownloadableKey(DateTimeOffset now)
        => StatusAt(now) switch
        {
            ReportStatus.Completed => ObjectKey!,
            ReportStatus.Expired => throw Expired(),
            _ => throw new DomainException("report.not_ready", "The report has no file to download.")
        };

    public static DomainException Expired()
        => new("report.expired", "The report has expired. Request it again.");

    private bool IsOverdue(DateTimeOffset now) => ExpiresAt <= now;
}
