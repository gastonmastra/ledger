using ClosedXML.Excel;
using Ledger.Modules.Reports.Application;
using Ledger.Modules.Reports.Domain;
using Ledger.Modules.Transactions.Contracts;

namespace Ledger.Modules.Reports.Infrastructure.Excel;

/// <summary>
/// The audit as a workbook: a summary per wallet, the current movements and the history of changes. Dates
/// (in the time zone of the report) and amounts are Excel values; texts are never formulas.
/// </summary>
internal sealed class ExcelReportRenderer : IReportRenderer
{
    private const string DateFormat = "yyyy-mm-dd hh:mm";
    private const string AmountFormat = "#,##0.00";

    /// <summary>The first year Excel can show as a date.</summary>
    private const int FirstExcelYear = 1900;

    public string ContentType => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public void Render(ReportFile report, LedgerAuditData data, DateTimeOffset generatedAt, Stream output)
    {
        var labels = ReportLabels.For(report.Language);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(report.TimeZone);

        using var workbook = new XLWorkbook();

        AddSummary(workbook.AddWorksheet(labels.SummarySheet), report, data, generatedAt, labels, zone);
        AddMovements(workbook.AddWorksheet(labels.MovementsSheet), data, labels, zone);
        AddHistory(workbook.AddWorksheet(labels.HistorySheet), data, labels, zone);

        workbook.SaveAs(output);
    }

    private static void AddSummary(
        IXLWorksheet sheet, ReportFile report, LedgerAuditData data, DateTimeOffset generatedAt, ReportLabels labels, TimeZoneInfo zone)
    {
        SetWidths(sheet, 28, 20, 18, 18, 18, 18);

        SetText(sheet.Cell(1, 1), labels.Title);
        sheet.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);

        SetText(sheet.Cell(2, 1), labels.From);
        SetDate(sheet.Cell(2, 2), report.From, zone);
        SetText(sheet.Cell(3, 1), labels.To);
        SetDate(sheet.Cell(3, 2), report.To, zone);
        SetText(sheet.Cell(4, 1), labels.TimeZone);
        SetText(sheet.Cell(4, 2), report.TimeZone);
        SetText(sheet.Cell(5, 1), labels.GeneratedAt);
        SetDate(sheet.Cell(5, 2), generatedAt, zone);
        sheet.Range(2, 2, 5, 2).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Left);

        var row = 7;
        SetHeader(
            sheet, row, labels.Wallet, labels.Currency, labels.OpeningBalance, labels.Inflow, labels.Outflow, labels.ClosingBalance);

        foreach (var wallet in data.Wallets)
        {
            row++;
            SetText(sheet.Cell(row, 1), wallet.Name);
            SetBalances(sheet, row, wallet.Currency, wallet.OpeningBalance, wallet.Inflow, wallet.Outflow, wallet.ClosingBalance);
        }

        // One line per currency, never converted. Transfers between the user's wallets count on both sides, so
        // every total is the sum of the rows above.
        row += 2;
        SetHeader(
            sheet, row, labels.TotalsByCurrency, labels.Currency, labels.OpeningBalance, labels.Inflow, labels.Outflow, labels.ClosingBalance);

        foreach (var currency in data.Wallets.GroupBy(w => w.Currency).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            row++;
            SetBalances(
                sheet, row, currency.Key,
                currency.Sum(w => w.OpeningBalance), currency.Sum(w => w.Inflow),
                currency.Sum(w => w.Outflow), currency.Sum(w => w.ClosingBalance));
        }
    }

    private static void AddMovements(IXLWorksheet sheet, LedgerAuditData data, ReportLabels labels, TimeZoneInfo zone)
    {
        SetWidths(sheet, 17, 22, 22, 40, 24, 24, 24, 15, 10, 15);
        SetHeader(
            sheet, 1, labels.Date, labels.Wallet, labels.Type, labels.Description, labels.Category,
            labels.Person, labels.Tags, labels.Amount, labels.Currency, labels.Balance);

        var row = 1;

        foreach (var movement in data.Movements)
        {
            row++;
            SetDate(sheet.Cell(row, 1), movement.OccurredAt, zone);
            SetText(sheet.Cell(row, 2), movement.WalletName);
            SetText(sheet.Cell(row, 3), labels.Kind(movement.Kind));
            SetText(sheet.Cell(row, 4), movement.Description);
            SetText(sheet.Cell(row, 5), string.Join(", ", movement.Categories.Select(labels.AccountOf).Distinct()));
            SetText(sheet.Cell(row, 6), string.Join(", ", movement.People));
            SetText(sheet.Cell(row, 7), string.Join(", ", movement.Tags));
            SetAmount(sheet.Cell(row, 8), movement.Amount);
            SetText(sheet.Cell(row, 9), movement.Currency);

            if (movement.Balance is { } balance)
                SetAmount(sheet.Cell(row, 10), balance);
        }

        MakeTable(sheet, row, 10);
    }

    /// <summary>One row per account of each version, so the amounts stay numbers that can be filtered and added.</summary>
    private static void AddHistory(IXLWorksheet sheet, LedgerAuditData data, ReportLabels labels, TimeZoneInfo zone)
    {
        SetWidths(sheet, 11, 10, 14, 21, 21, 20, 36, 20, 22, 36, 26, 22, 15, 10);
        SetHeader(
            sheet, 1, labels.Entry, labels.Revision, labels.Status, labels.MovementDate, labels.RecordedDate, labels.Action,
            labels.Reason, labels.ChangedBy, labels.Type, labels.Description, labels.Account, labels.Person, labels.Amount, labels.Currency);

        var row = 1;

        foreach (var change in data.Changes)
        {
            foreach (var amount in change.Amounts)
            {
                row++;
                SetText(sheet.Cell(row, 1), change.EntryId.ToString("N")[..8]);
                sheet.Cell(row, 2).SetValue(change.Revision);
                SetText(sheet.Cell(row, 3), labels.StatusOf(change.Status));
                SetDate(sheet.Cell(row, 4), change.OccurredAt, zone);
                SetDate(sheet.Cell(row, 5), change.RecordedAt, zone);
                SetText(sheet.Cell(row, 6), labels.ActionOf(change.Action));
                SetText(sheet.Cell(row, 7), change.Reason);
                SetText(sheet.Cell(row, 8), labels.ChangedByOf(change));
                SetText(sheet.Cell(row, 9), labels.Kind(change.Kind));
                SetText(sheet.Cell(row, 10), change.Description);
                SetText(sheet.Cell(row, 11), labels.AccountOf(amount.Account));
                SetText(sheet.Cell(row, 12), amount.Person);
                SetAmount(sheet.Cell(row, 13), amount.Amount);
                SetText(sheet.Cell(row, 14), amount.Currency);
            }
        }

        MakeTable(sheet, row, 14);
    }

    private static void SetBalances(
        IXLWorksheet sheet, int row, string currency, decimal opening, decimal inflow, decimal outflow, decimal closing)
    {
        SetText(sheet.Cell(row, 2), currency);
        SetAmount(sheet.Cell(row, 3), opening);
        SetAmount(sheet.Cell(row, 4), inflow);
        SetAmount(sheet.Cell(row, 5), outflow);
        SetAmount(sheet.Cell(row, 6), closing);
    }

    private static void SetHeader(IXLWorksheet sheet, int row, params string[] titles)
    {
        for (var i = 0; i < titles.Length; i++)
            SetText(sheet.Cell(row, i + 1), titles[i]);

        sheet.Range(row, 1, row, titles.Length).Style
            .Font.SetBold()
            .Fill.SetBackgroundColor(XLColor.FromHtml("#E5E7EB"));
    }

    private static void MakeTable(IXLWorksheet sheet, int lastRow, int columns)
    {
        sheet.SheetView.FreezeRows(1);
        sheet.Range(1, 1, lastRow, columns).SetAutoFilter();
    }

    /// <summary>Fixed widths: measuring every cell is the slowest and most memory-hungry part of a big workbook.</summary>
    private static void SetWidths(IXLWorksheet sheet, params double[] widths)
    {
        for (var i = 0; i < widths.Length; i++)
            sheet.Column(i + 1).Width = widths[i];
    }

    private static void SetAmount(IXLCell cell, decimal amount)
    {
        cell.SetValue(amount);
        cell.Style.NumberFormat.Format = AmountFormat;
    }

    private static void SetDate(IXLCell cell, DateTimeOffset date, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(date, zone).DateTime;

        if (local.Year < FirstExcelYear)
        {
            SetText(cell, local.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture));
            return;
        }

        cell.SetValue(local.AddTicks(-(local.Ticks % TimeSpan.TicksPerSecond)));
        cell.Style.DateFormat.Format = DateFormat;
    }

    private static void SetText(IXLCell cell, string? text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        // Characters a workbook cannot hold (they can arrive through the API).
        if (text.Any(c => char.IsControl(c) && c is not '\n' and not '\t'))
            text = string.Concat(text.Where(c => !char.IsControl(c) || c is '\n' or '\t'));

        cell.SetValue(text);

        // A string value is never a formula; the quote keeps it that way if somebody edits the cell.
        if (text is ['=' or '+' or '-' or '@', ..])
            cell.Style.IncludeQuotePrefix = true;
    }
}
