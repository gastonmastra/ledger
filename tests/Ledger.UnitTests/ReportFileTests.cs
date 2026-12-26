using Ledger.BuildingBlocks.Domain;
using Ledger.Modules.Reports.Domain;

namespace Ledger.UnitTests;

public class ReportFileTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset From = new(2025, 12, 31, 23, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = new(2026, 12, 31, 22, 59, 59, TimeSpan.Zero);
    private static readonly TimeZoneInfo Madrid = TimeZoneInfo.FindSystemTimeZoneById("Europe/Madrid");

    private static ReportFile Request(DateTimeOffset? from = null, DateTimeOffset? to = null, string language = "en", int pending = 0)
        => ReportFile.Request(
            Guid.NewGuid(), ReportType.LedgerAudit, from ?? From, to ?? To, Madrid, language, [], pending, Now);

    private static ReportFile Completed()
    {
        var report = Request();
        report.Complete("files/a.xlsx", 10, Now);
        return report;
    }

    [Fact]
    public void A_new_report_is_pending_and_named_after_the_local_dates()
    {
        var report = Request();

        Assert.Equal(ReportStatus.Pending, report.Status);
        Assert.Equal("ledger-audit-2026-01-01_2026-12-31.xlsx", report.FileName);
        Assert.Null(report.ExpiresAt);
    }

    [Fact]
    public void Completing_makes_it_downloadable_for_seven_days()
    {
        var report = Completed();

        Assert.Equal(ReportStatus.Completed, report.Status);
        Assert.Equal(Now.AddDays(7), report.ExpiresAt);
        Assert.Equal("files/a.xlsx", report.DownloadableKey(Now.AddDays(7).AddTicks(-1)));
    }

    [Fact]
    public void An_answer_that_arrives_late_changes_nothing()
    {
        var failed = Request();
        Assert.True(failed.Fail(ReportFailures.TimedOut, Now));

        Assert.False(failed.Complete("files/a.xlsx", 10, Now));
        Assert.Equal(ReportStatus.Failed, failed.Status);
        Assert.Null(failed.ObjectKey);

        var completed = Completed();

        Assert.False(completed.Fail(ReportFailures.TimedOut, Now));
        Assert.False(completed.Complete("files/b.xlsx", 20, Now.AddDays(1)));
        Assert.Equal("files/a.xlsx", completed.ObjectKey);
        Assert.Null(completed.FailureReason);
    }

    [Fact]
    public void It_expires_only_when_its_time_is_over()
    {
        var report = Completed();

        Assert.False(report.Expire(Now.AddDays(6)));
        Assert.Equal(ReportStatus.Completed, report.Status);

        Assert.True(report.Expire(Now.AddDays(7)));
        Assert.Equal(ReportStatus.Expired, report.Status);
        Assert.Null(report.ObjectKey);
        Assert.False(Request().Expire(Now.AddYears(1)));
    }

    [Fact]
    public void An_overdue_report_cannot_be_downloaded_even_before_the_clean_up()
    {
        var report = Completed();
        var later = Now.AddDays(7);

        Assert.Equal(ReportStatus.Completed, report.Status);
        Assert.Equal(ReportStatus.Expired, report.StatusAt(later));
        Assert.Equal("report.expired", Assert.Throws<DomainException>(() => report.DownloadableKey(later)).Code);
    }

    [Fact]
    public void Without_a_file_there_is_nothing_to_download()
    {
        var failed = Request();
        failed.Fail(ReportFailures.TimedOut, Now);

        Assert.Equal("report.not_ready", Assert.Throws<DomainException>(() => Request().DownloadableKey(Now)).Code);
        Assert.Equal("report.not_ready", Assert.Throws<DomainException>(() => failed.DownloadableKey(Now)).Code);
    }

    [Fact]
    public void At_most_three_reports_in_progress()
    {
        Request(pending: 2);

        Assert.Equal("report.too_many_pending", Assert.Throws<DomainException>(() => Request(pending: 3)).Code);
    }

    [Fact]
    public void The_period_is_at_most_three_years()
    {
        Request(from: To.AddDays(-3 * 366));

        Assert.Equal(
            "report.period_too_long",
            Assert.Throws<DomainException>(() => Request(from: To.AddDays(-3 * 366).AddTicks(-1))).Code);
        Assert.Equal("report.invalid_period", Assert.Throws<DomainException>(() => Request(from: To)).Code);
    }

    [Fact]
    public void Only_english_and_spanish()
        => Assert.Equal("report.unsupported_language", Assert.Throws<DomainException>(() => Request(language: "fr")).Code);
}
