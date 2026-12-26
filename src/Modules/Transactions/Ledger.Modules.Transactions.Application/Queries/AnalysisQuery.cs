using System.Globalization;
using FluentValidation;
using Ledger.BuildingBlocks.Application;
using Ledger.BuildingBlocks.Domain;
using Ledger.Modules.Transactions.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Transactions.Application.Queries;

public sealed record PeriodAmountsDto(decimal Income, decimal Expenses);

/// <summary>Accumulated spending at the end of a day of the month.</summary>
/// <param name="Current">Null for the days that have not arrived yet.</param>
/// <param name="Average">Null when there are no months to compare with.</param>
public sealed record DayPaceDto(int Day, decimal? Current, decimal? Average);

public sealed record CategoryComparisonDto(
    Guid AccountId,
    string Name,
    string Purpose,
    decimal Current,
    decimal Previous,
    decimal? Average);

/// <param name="Month">yyyy-MM.</param>
public sealed record MonthAmountsDto(string Month, decimal Income, decimal Expenses);

/// <param name="Month">The selected month, yyyy-MM.</param>
/// <param name="ComparedDays">Days of the month that are compared: up to today, or the whole month.</param>
/// <param name="IsPartial">The month is still running: the other months count only up to the same day.</param>
/// <param name="AverageMonths">Complete months in the average (0 to 3).</param>
/// <param name="AverageMonthlySavings">Income − expenses of those months, always complete.</param>
/// <param name="Pace">Accumulated spending, days 1 to 31.</param>
/// <param name="Categories">Those with spending in the month, the previous one or the average.</param>
/// <param name="Months">The 12 months up to the selected one.</param>
public sealed record AnalysisDto(
    string Currency,
    IReadOnlyList<string> Currencies,
    string Month,
    int ComparedDays,
    bool IsPartial,
    int AverageMonths,
    PeriodAmountsDto Current,
    PeriodAmountsDto Previous,
    PeriodAmountsDto? Average,
    decimal? AverageMonthlySavings,
    IReadOnlyList<DayPaceDto> Pace,
    IReadOnlyList<CategoryComparisonDto> Categories,
    IReadOnlyList<MonthAmountsDto> Months);

/// <param name="Month">yyyy-MM. Null: the current month in the user's time zone.</param>
/// <param name="Currency">Null: the currency with the most activity in the month.</param>
/// <param name="TimeZone">IANA time zone used to cut days and months (e.g. "Europe/Madrid").</param>
public sealed record GetAnalysisQuery(Guid UserId, string? Month, string? Currency, string? TimeZone) : IQuery<AnalysisDto>;

internal sealed class GetAnalysisValidator : AbstractValidator<GetAnalysisQuery>
{
    public GetAnalysisValidator()
    {
        RuleFor(x => x.Month)
            .Cascade(CascadeMode.Stop)
            .Must(m => AnalysisMonth.TryParse(m, out _)).WithMessage("The month must look like 2026-12.")
            .Must((query, m) => AnalysisMonth.TryParse(m, out var month)
                                && month <= AnalysisMonth.Today(ReportBuckets.FindZone(query.TimeZone)))
            .WithMessage("The month cannot be in the future.")
            .When(x => !string.IsNullOrEmpty(x.Month));
        RuleFor(x => x.Currency).Must(Currencies.IsSupported).When(x => x.Currency is not null)
            .WithMessage("Unsupported currency.");
    }
}

internal static class AnalysisMonth
{
    private const int MinYear = 1900;

    public static bool TryParse(string? value, out DateOnly month)
        => DateOnly.TryParseExact(value, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out month)
           && month.Year >= MinYear;

    public static DateOnly Today(TimeZoneInfo zone)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);

    /// <summary>The instant at which that day starts for the user, in UTC.</summary>
    public static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }
}

/// <summary>
/// Spending and savings of a month against the previous one and the recent average. Same rules as
/// <see cref="GetReportHandler"/>: only income and expense accounts, only current versions.
/// </summary>
internal sealed class GetAnalysisHandler(ITransactionsDbContext dbContext) : IQueryHandler<GetAnalysisQuery, AnalysisDto>
{
    public async Task<AnalysisDto> Handle(GetAnalysisQuery query, CancellationToken cancellationToken)
    {
        var zone = ReportBuckets.FindZone(query.TimeZone);
        // PostgreSQL only knows the IANA names.
        var zoneId = TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : zone.Id;

        var today = AnalysisMonth.Today(zone);
        var month = AnalysisMonth.TryParse(query.Month, out var selected) ? selected : MonthlyAnalysis.FirstOfMonth(today);
        var monthStart = AnalysisMonth.StartOf(month, zone);
        var monthEnd = AnalysisMonth.StartOf(month.AddMonths(1), zone);
        var historyStart = AnalysisMonth.StartOf(month.AddMonths(1 - MonthlyAnalysis.HistoryMonths), zone);

        var accounts = await dbContext.LedgerAccounts
            .AsNoTracking()
            .Where(a => a.OwnerId == query.UserId)
            .Select(a => new { a.Id, a.Name, a.Type, a.Purpose })
            .ToDictionaryAsync(a => a.Id, cancellationToken);
        var accountIds = accounts.Keys.ToList();
        var resultIds = accounts.Values
            .Where(a => a.Type is LedgerAccountType.Income or LedgerAccountType.Expense)
            .Select(a => a.Id)
            .ToList();

        var postings = dbContext.Postings.Where(p => accountIds.Contains(p.AccountId));
        var currencies = await ReportCurrency.UsedAsync(postings, cancellationToken);
        var currency = await ReportCurrency.ChooseAsync(
            dbContext, postings, query.Currency, currencies, monthStart, LastInstantBefore(monthEnd), cancellationToken);

        var results =
            from p in dbContext.Postings
            join t in dbContext.Transactions on p.TransactionId equals t.Id
            where resultIds.Contains(p.AccountId)
                  && p.Currency == currency
                  && t.ReversedById == null
                  && t.Kind != TransactionKind.Reversal
                  && t.Kind != TransactionKind.OpeningBalanceReversal
            select new { p.AccountId, p.Amount, t.OccurredAt };

        var firstActivity = await results.MinAsync(r => (DateTimeOffset?)r.OccurredAt, cancellationToken);

        var days = await results
            .Where(r => r.OccurredAt >= historyStart && r.OccurredAt < monthEnd)
            .GroupBy(r => new
            {
                r.AccountId,
                Day = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(r.OccurredAt.UtcDateTime, zoneId).Date
            })
            .Select(g => new { g.Key.AccountId, g.Key.Day, Amount = g.Sum(r => r.Amount) })
            .ToListAsync(cancellationToken);

        var amounts = days
            .Select(d => accounts[d.AccountId].Type == LedgerAccountType.Income
                ? new DailyAmount(DateOnly.FromDateTime(d.Day), d.AccountId.Value, -d.Amount, 0)
                : new DailyAmount(DateOnly.FromDateTime(d.Day), d.AccountId.Value, 0, d.Amount))
            .ToList();

        var firstDay = firstActivity is { } first
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(first, zone).DateTime)
            : (DateOnly?)null;

        var result = MonthlyAnalysis.Calculate(month, today, firstDay, amounts);
        var byId = accounts.Values.ToDictionary(a => a.Id.Value);

        return new AnalysisDto(
            currency.ToString(),
            currencies.Select(c => c.ToString()).ToList(),
            MonthlyAnalysis.Format(month),
            result.ComparedDays,
            result.IsPartial,
            result.AverageMonths,
            result.Current,
            result.Previous,
            result.Average,
            result.AverageMonthlySavings,
            result.Pace,
            result.Categories
                .Select(c => new CategoryComparisonDto(
                    c.AccountId, byId[c.AccountId].Name, byId[c.AccountId].Purpose.ToString(), c.Current, c.Previous, c.Average))
                .ToList(),
            result.Months);
    }

    /// <summary>PostgreSQL keeps microseconds: one tick less would round up to the next month.</summary>
    private static DateTimeOffset LastInstantBefore(DateTimeOffset end) => end.AddMicroseconds(-1);
}
