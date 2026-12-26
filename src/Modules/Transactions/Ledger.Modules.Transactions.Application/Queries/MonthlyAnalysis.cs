namespace Ledger.Modules.Transactions.Application.Queries;

/// <summary>Income and expenses of one account in one day of the user (current versions only, both positive).</summary>
internal sealed record DailyAmount(DateOnly Day, Guid AccountId, decimal Income, decimal Expenses);

/// <summary>Income and expenses of a month against the month before and the average of the last complete months.</summary>
internal sealed record MonthlyAnalysisResult(
    int ComparedDays,
    bool IsPartial,
    int AverageMonths,
    PeriodAmountsDto Current,
    PeriodAmountsDto Previous,
    PeriodAmountsDto? Average,
    decimal? AverageMonthlySavings,
    IReadOnlyList<DayPaceDto> Pace,
    IReadOnlyList<CategoryAmounts> Categories,
    IReadOnlyList<MonthAmountsDto> Months);

internal sealed record CategoryAmounts(Guid AccountId, decimal Current, decimal Previous, decimal? Average);

/// <summary>
/// The arithmetic of the monthly analysis, without a database. While the selected month is still running, the
/// other months count only up to the same day (or their last day, when they are shorter).
/// </summary>
internal static class MonthlyAnalysis
{
    /// <summary>The average uses at most this many months before the selected one.</summary>
    public const int MaxAverageMonths = 3;

    /// <summary>Months in the history, the selected one included.</summary>
    public const int HistoryMonths = 12;

    /// <summary>The accumulated line always has the days of the longest month; shorter ones keep their last value.</summary>
    private const int PaceDays = 31;

    /// <param name="month">First day of the selected month.</param>
    /// <param name="today">Today, in the user's time zone.</param>
    /// <param name="firstActivity">Day of the first income or expense in the currency; null when there is none.</param>
    /// <param name="amounts">What happened in the last <see cref="HistoryMonths"/> months.</param>
    public static MonthlyAnalysisResult Calculate(
        DateOnly month,
        DateOnly today,
        DateOnly? firstActivity,
        IReadOnlyCollection<DailyAmount> amounts)
    {
        var daysInMonth = DaysIn(month);
        var isRunning = today.Year == month.Year && today.Month == month.Month;
        var isPartial = isRunning && today.Day < daysInMonth;
        var comparedDays = isPartial ? today.Day : daysInMonth;
        // A complete month is compared with complete months, even when they are longer.
        var cutDay = isPartial ? comparedDays : PaceDays;

        var byMonth = amounts.ToLookup(a => FirstOfMonth(a.Day));

        // A month counts only when the user had already started by its first day.
        var averageMonths = Enumerable.Range(1, MaxAverageMonths)
            .Select(i => month.AddMonths(-i))
            .Where(m => firstActivity is { } first && first <= m)
            .ToList();

        var current = Sum(byMonth[month]);
        var previous = Sum(UpTo(byMonth[month.AddMonths(-1)], cutDay));

        PeriodAmountsDto? average = null;
        decimal? averageSavings = null;

        if (averageMonths.Count > 0)
        {
            var compared = averageMonths.Select(m => Sum(UpTo(byMonth[m], cutDay))).ToList();
            average = new PeriodAmountsDto(Mean(compared.Select(a => a.Income)), Mean(compared.Select(a => a.Expenses)));

            averageSavings = Mean(averageMonths.Select(m => Sum(byMonth[m])).Select(a => a.Income - a.Expenses));
        }

        var pace = Enumerable.Range(1, PaceDays)
            .Select(day => new DayPaceDto(
                day,
                isPartial && day > comparedDays ? null : UpTo(byMonth[month], day).Sum(a => a.Expenses),
                averageMonths.Count == 0 ? null : Mean(averageMonths.Select(m => UpTo(byMonth[m], day).Sum(a => a.Expenses)))))
            .ToList();

        var months = Enumerable.Range(0, HistoryMonths)
            .Select(i => month.AddMonths(i - HistoryMonths + 1))
            .Select(m =>
            {
                var total = Sum(byMonth[m]);
                return new MonthAmountsDto(Format(m), total.Income, total.Expenses);
            })
            .ToList();

        return new MonthlyAnalysisResult(
            comparedDays,
            isPartial,
            averageMonths.Count,
            current,
            previous,
            average,
            averageSavings,
            pace,
            Categories(month, cutDay, averageMonths, byMonth),
            months);
    }

    public static DateOnly FirstOfMonth(DateOnly day) => new(day.Year, day.Month, 1);

    public static string Format(DateOnly month) => month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    private static List<CategoryAmounts> Categories(
        DateOnly month,
        int cutDay,
        List<DateOnly> averageMonths,
        ILookup<DateOnly, DailyAmount> byMonth)
    {
        var current = ByAccount(byMonth[month]);
        var previous = ByAccount(UpTo(byMonth[month.AddMonths(-1)], cutDay));
        var compared = averageMonths.Select(m => ByAccount(UpTo(byMonth[m], cutDay))).ToList();

        return current.Keys
            .Concat(previous.Keys)
            .Concat(compared.SelectMany(c => c.Keys))
            .Distinct()
            .Select(id => new CategoryAmounts(
                id,
                current.GetValueOrDefault(id),
                previous.GetValueOrDefault(id),
                compared.Count == 0 ? null : Mean(compared.Select(c => c.GetValueOrDefault(id)))))
            .Where(c => c.Current != 0 || c.Previous != 0 || c.Average is not (null or 0))
            .OrderByDescending(c => c.Current)
            .ThenByDescending(c => c.Average ?? c.Previous)
            .ThenBy(c => c.AccountId)
            .ToList();
    }

    private static Dictionary<Guid, decimal> ByAccount(IEnumerable<DailyAmount> amounts)
        => amounts.GroupBy(a => a.AccountId).ToDictionary(g => g.Key, g => g.Sum(a => a.Expenses));

    private static IEnumerable<DailyAmount> UpTo(IEnumerable<DailyAmount> amounts, int day)
        => amounts.Where(a => a.Day.Day <= day);

    private static PeriodAmountsDto Sum(IEnumerable<DailyAmount> amounts)
    {
        decimal income = 0, expenses = 0;

        foreach (var amount in amounts)
        {
            income += amount.Income;
            expenses += amount.Expenses;
        }

        return new PeriodAmountsDto(income, expenses);
    }

    private static decimal Mean(IEnumerable<decimal> values)
        => Math.Round(values.Average(), 2, MidpointRounding.AwayFromZero);

    private static int DaysIn(DateOnly month) => DateTime.DaysInMonth(month.Year, month.Month);
}
