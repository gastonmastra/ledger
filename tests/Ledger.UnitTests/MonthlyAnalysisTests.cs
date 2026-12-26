using Ledger.Modules.Transactions.Application.Queries;

namespace Ledger.UnitTests;

public class MonthlyAnalysisTests
{
    private static readonly Guid Food = Guid.NewGuid();
    private static readonly Guid Rent = Guid.NewGuid();
    private static readonly Guid Salary = Guid.NewGuid();
    private static readonly DateOnly LongAgo = new(2020, 1, 1);

    [Fact]
    public void A_running_month_is_compared_up_to_the_same_day()
    {
        var result = Calculate("2026-12", "2026-12-10",
            Spend("2026-12-10", 30), Spend("2026-11-10", 20), Spend("2026-11-11", 500));

        Assert.True(result.IsPartial);
        Assert.Equal(10, result.ComparedDays);
        Assert.Equal(30, result.Current.Expenses);
        Assert.Equal(20, result.Previous.Expenses);
        Assert.Equal(6.67m, result.Average!.Expenses); // 20 / 3: October and September had no spending
        Assert.Equal(30, result.Pace[9].Current);
        Assert.Null(result.Pace[10].Current);
        Assert.NotNull(result.Pace[10].Average);
    }

    [Fact]
    public void Day_30_against_february_counts_the_whole_of_february()
    {
        var result = Calculate("2026-03", "2026-03-30", Spend("2026-02-28", 70), Spend("2026-01-31", 11));

        Assert.True(result.IsPartial);
        Assert.Equal(70, result.Previous.Expenses);
        Assert.Equal(23.33m, result.Average!.Expenses); // 31 January is after day 30
    }

    [Theory]
    [InlineData("2026-12", "2026-12-31", 31)] // day 31 against a month of 30
    [InlineData("2026-02", "2026-02-28", 28)] // last day of February: January counts complete
    [InlineData("2026-09", "2026-12-05", 30)] // closed month
    public void The_last_day_and_closed_months_compare_complete_months(string month, string today, int days)
    {
        var previous = DateOnly.Parse($"{month}-01").AddDays(-1);
        var result = Calculate(month, today, new DailyAmount(previous, Food, 0, 90));

        Assert.False(result.IsPartial);
        Assert.Equal(days, result.ComparedDays);
        Assert.Equal(90, result.Previous.Expenses);
        Assert.Equal(30, result.Average!.Expenses);
        Assert.All(result.Pace, p => Assert.NotNull(p.Current));
    }

    [Fact]
    public void Without_history_there_is_no_average()
    {
        var result = CalculateFrom(new DateOnly(2026, 12, 3), "2026-12", "2026-12-10", Spend("2026-12-03", 5));

        Assert.Equal(0, result.AverageMonths);
        Assert.Null(result.Average);
        Assert.Null(result.AverageMonthlySavings);
        Assert.All(result.Pace, p => Assert.Null(p.Average));
        Assert.Null(Assert.Single(result.Categories).Average);

        var empty = CalculateFrom(null, "2026-12", "2026-12-10");
        Assert.Equal(0, empty.AverageMonths);
        Assert.Empty(empty.Categories);
        Assert.Equal(0, empty.Pace[0].Current);
    }

    [Theory]
    [InlineData("2026-11-02", 0)] // started on the 2nd: November is incomplete
    [InlineData("2026-11-01", 1)]
    [InlineData("2026-10-15", 1)]
    [InlineData("2026-09-01", 3)]
    [InlineData("2025-01-01", 3)]
    public void Only_complete_months_since_the_start_count(string start, int months)
        => Assert.Equal(months, CalculateFrom(DateOnly.Parse(start), "2026-12", "2026-12-10").AverageMonths);

    [Fact]
    public void A_month_without_spending_after_the_start_counts_as_zero()
    {
        var result = CalculateFrom(new DateOnly(2026, 9, 1), "2026-12", "2026-12-31",
            Spend("2026-09-01", 60), Spend("2026-11-20", 30));

        Assert.Equal(3, result.AverageMonths);
        Assert.Equal(30, result.Average!.Expenses);
    }

    [Fact]
    public void Savings_use_complete_months_even_when_the_comparison_is_partial()
    {
        var result = CalculateFrom(new DateOnly(2026, 11, 1), "2026-12", "2026-12-05",
            new DailyAmount(new DateOnly(2026, 11, 1), Salary, 1000, 0), Spend("2026-11-25", 400));

        Assert.Equal(new PeriodAmountsDto(1000, 0), result.Average);
        Assert.Equal(600, result.AverageMonthlySavings);
    }

    [Fact]
    public void Short_months_keep_their_last_value_in_the_accumulated_line()
    {
        var result = CalculateFrom(new DateOnly(2026, 2, 1), "2026-03", "2026-04-15",
            Spend("2026-02-10", 40), Spend("2026-02-28", 10), Spend("2026-03-31", 7));

        Assert.Equal(31, result.Pace.Count);
        Assert.Equal(40, result.Pace[26].Average);
        Assert.Equal(50, result.Pace[27].Average);
        Assert.Equal(50, result.Pace[30].Average);
        Assert.Equal(0, result.Pace[29].Current);
        Assert.Equal(result.Current.Expenses, result.Pace[30].Current);
    }

    [Fact]
    public void Categories_include_what_is_no_longer_spent_and_leave_income_out()
    {
        var result = Calculate("2026-12", "2026-12-31",
            Spend("2026-12-02", 20), new DailyAmount(new DateOnly(2026, 9, 4), Rent, 0, 300),
            new DailyAmount(new DateOnly(2026, 12, 1), Salary, 900, 0));

        Assert.Equal(
            [new CategoryAmounts(Food, 20, 0, 0), new CategoryAmounts(Rent, 0, 0, 100)],
            result.Categories);
    }

    [Fact]
    public void The_history_has_twelve_months_up_to_the_selected_one()
    {
        var result = Calculate("2026-03", "2026-12-10", Spend("2025-04-30", 9), Spend("2026-03-01", 4));

        Assert.Equal(12, result.Months.Count);
        Assert.Equal(new MonthAmountsDto("2025-04", 0, 9), result.Months[0]);
        Assert.Equal(new MonthAmountsDto("2026-03", 0, 4), result.Months[^1]);
    }

    private static DailyAmount Spend(string day, decimal amount) => new(DateOnly.Parse(day), Food, 0, amount);

    private static MonthlyAnalysisResult Calculate(string month, string today, params DailyAmount[] amounts)
        => CalculateFrom(LongAgo, month, today, amounts);

    private static MonthlyAnalysisResult CalculateFrom(DateOnly? start, string month, string today, params DailyAmount[] amounts)
        => MonthlyAnalysis.Calculate(DateOnly.Parse($"{month}-01"), DateOnly.Parse(today), start, amounts);
}
