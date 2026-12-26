using System.Globalization;
using Ledger.Console.Api;
using SystemConsole = System.Console;

namespace Ledger.Console.Menus;

/// <summary>Text version of the web's analysis page: spending, savings (with the calculator) and net worth of a month.</summary>
public sealed partial class ReportsMenu
{
    private const int MaxGoalMonths = 1200;

    private async Task ShowAnalysisAsync(CancellationToken ct)
    {
        var month = ReadAnalysisMonth();
        var key = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var analysis = await api.AnalysisAsync(key, null, ct);

        if (analysis.Currencies.Count > 1)
        {
            var currency = ConsoleUi.Choose($"Currency (default {analysis.Currency})", analysis.Currencies, c => c)!;
            if (currency != analysis.Currency)
                analysis = await api.AnalysisAsync(key, currency, ct);
        }

        var (from, to, title) = MonthRange(month);
        var report = await api.ReportAsync(from, to, analysis.Currency, ct);
        var investments = await api.InvestmentsReportAsync(from, to, analysis.Currency, ct);

        ConsoleUi.Header($"ANALYSIS · {title} · {analysis.Currency}");
        WriteSpending(analysis);
        WriteSavings(analysis);
        WriteNetWorth(analysis, report, investments);

        SystemConsole.WriteLine();
        if (ConsoleUi.Confirm("Calculate when you reach a savings goal?"))
            CalculateGoal(analysis);

        ConsoleUi.Pause();
    }

    private static void WriteSpending(Analysis analysis)
    {
        string Money(decimal amount) => ConsoleUi.Money(amount, analysis.Currency);

        Section("Spending");
        SystemConsole.WriteLine($"{"This month",-20} {Money(analysis.Current.Expenses)}");

        if (analysis.Average is { } average)
        {
            SystemConsole.WriteLine($"{"Previous month",-20} {Money(analysis.Previous.Expenses)} ({Difference(analysis.Current.Expenses, analysis.Previous.Expenses, analysis.Currency)})");
            SystemConsole.WriteLine($"{$"Average, {Months(analysis.AverageMonths)}",-20} {Money(average.Expenses)} ({Difference(analysis.Current.Expenses, average.Expenses, analysis.Currency)})");

            if (analysis.IsPartial)
                SystemConsole.WriteLine($"The month is not over: the others count only up to day {analysis.ComparedDays}.");
        }
        else
        {
            SystemConsole.WriteLine("There is no history to compare with yet.");
        }

        // Without complete months there is nothing to compare: only what was spent.
        var categories = analysis.Categories.Where(c => c.Average is not null || c.Current != 0).ToList();
        if (categories.Count == 0) return;

        var max = categories.Max(c => c.Current);
        SystemConsole.WriteLine();

        foreach (var category in categories)
        {
            var comparison = category.Average is { } usual ? $" ({Difference(category.Current, usual, analysis.Currency)} vs average)" : "";
            SystemConsole.WriteLine($"{Truncate(category.Name, 20),-20} {Bar(category.Current, max),-BarWidth} {Money(category.Current)}{comparison}");
        }
    }

    private static void WriteSavings(Analysis analysis)
    {
        string Money(decimal amount) => Signed(amount, analysis.Currency);

        var savings = analysis.Current.Income - analysis.Current.Expenses;
        var rate = analysis.Current.Income > 0 ? Percent(savings / analysis.Current.Income) : "—";

        Section("Savings (income − expenses; buying investments counts as saving)");
        SystemConsole.WriteLine($"{"This month",-20} {Money(savings)}   Savings rate {rate}");

        if (analysis.AverageMonthlySavings is { } average)
            SystemConsole.WriteLine($"{"Average per month",-20} {Money(average)}");

        var active = analysis.Months.SkipWhile(m => m is { Income: 0, Expenses: 0 }).ToList();
        if (active.Count == 0) return;

        var max = active.Max(m => Math.Abs(m.Income - m.Expenses));
        SystemConsole.WriteLine();

        foreach (var month in active)
            SystemConsole.WriteLine($"{month.Month,-10} {Bar(Math.Abs(month.Income - month.Expenses), max),-BarWidth} {Money(month.Income - month.Expenses)}");
    }

    private static void WriteNetWorth(Analysis analysis, Report report, InvestmentsReport investments)
    {
        var start = report.OpeningNetWorth + investments.OpeningValue;
        var end = report.Buckets[^1].NetWorth + investments.Buckets[^1].Value;
        var savings = report.TotalIncome - report.TotalExpenses;
        var gains = investments.Buckets[^1].Value - investments.OpeningValue
                    - (investments.Buckets[^1].Cost - investments.OpeningCost)
                    + investments.RealizedGain;
        var other = end - start - savings - gains;

        Section("Net worth");
        SystemConsole.WriteLine($"{"At the start",-20} {Money(start, report)}");
        SystemConsole.WriteLine($"{(analysis.IsPartial ? "Now" : "At the end"),-20} {Money(end, report)} ({Signed(end - start, report.Currency)})");
        SystemConsole.WriteLine($"{"  Savings",-20} {Signed(savings, report.Currency)}");
        SystemConsole.WriteLine($"{"  Investments",-20} {Signed(gains, report.Currency)}");

        if (Math.Round(other, 2) != 0)
            SystemConsole.WriteLine($"{"  Other",-20} {Signed(other, report.Currency)} (opening balances, debts from before, adjustments, currency exchange, assets you already had)");
    }

    /// <summary>Nothing is saved: it is only a calculation.</summary>
    private static void CalculateGoal(Analysis analysis)
    {
        var target = ConsoleUi.ReadDecimal($"How much do you need ({analysis.Currency})? ");
        var saved = ConsoleUi.ReadOptionalDecimal("Already saved (ENTER = 0): ") ?? 0;
        var monthly = analysis.AverageMonthlySavings is { } average
            ? ConsoleUi.ReadDecimalOrKeep("Saved each month", average)
            : ConsoleUi.ReadDecimal("Saved each month: ");

        SystemConsole.WriteLine();

        if (target - saved <= 0)
            SystemConsole.WriteLine("You already have it.");
        else if (monthly <= 0 || (target - saved) / monthly > MaxGoalMonths)
            SystemConsole.WriteLine("You will not get there at this pace.");
        else
        {
            var months = (int)Math.Ceiling((target - saved) / monthly);
            SystemConsole.WriteLine($"In {Months(months)}: {DateTime.Now.AddMonths(months).ToString("MMMM yyyy", CultureInfo.InvariantCulture)}.");
        }
    }

    private static DateTime ReadAnalysisMonth()
    {
        while (true)
        {
            var input = ConsoleUi.ReadText("Month (yyyy-MM, ENTER = this month): ", optional: true);
            if (input.Length == 0) return DateTime.Now;

            if (!DateTime.TryParseExact(input, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
                ConsoleUi.Error("Use the format yyyy-MM, e.g. 2026-08.");
            else if (month > DateTime.Now)
                ConsoleUi.Error("The month cannot be in the future.");
            else
                return month;
        }
    }

    private static string Difference(decimal current, decimal reference, string currency)
        => Signed(current - reference, currency)
           + (reference > 0 ? $", {((current - reference) / reference).ToString("+0%;-0%;0%", CultureInfo.InvariantCulture)}" : "");

    private static string Signed(decimal amount, string currency)
        => (Math.Round(amount, 2) > 0 ? "+" : "") + ConsoleUi.Money(amount, currency);

    private static string Percent(decimal ratio) => ratio.ToString("0%", CultureInfo.InvariantCulture);

    private static string Months(int count) => count == 1 ? "1 month" : $"{count} months";
}
