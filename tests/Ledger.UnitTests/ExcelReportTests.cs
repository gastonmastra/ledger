using ClosedXML.Excel;
using Ledger.Modules.Reports.Domain;
using Ledger.Modules.Reports.Infrastructure.Excel;
using Ledger.Modules.Transactions.Contracts;

namespace Ledger.UnitTests;

public class ExcelReportTests
{
    private static readonly Guid Bank = Guid.NewGuid();
    private static readonly DateTimeOffset At = new(2026, 7, 1, 22, 30, 15, TimeSpan.Zero); // July 2nd, 00:30 in Madrid

    private static LedgerAuditMovement Movement(string? description, decimal amount = -30, decimal? balance = 70, params string[] tags)
        => new(
            Guid.NewGuid(), Guid.NewGuid(), At, balance is null ? null : Bank, balance is null ? null : "Bank", "Expense", description,
            [new LedgerAuditAccount("Uncategorized", "Uncategorized")], ["Sofi"], tags, amount, "EUR", balance);

    private static readonly LedgerAuditWallet[] Wallets =
    [
        new(Bank, "Bank", "EUR", 100, 10, 40, 70),
        new(Guid.NewGuid(), "Cash", "EUR", 5, 1, 0, 6),
        new(Guid.NewGuid(), "Dollars", "USD", 0, 44, 0, 44)
    ];

    private static LedgerAuditChange Change(string status, string? action, bool byMe = true, string? by = null) => new(
        Guid.NewGuid(), Guid.Parse("0a1b2c3d-0000-0000-0000-000000000000"), 1, status, "Expense", At, At.AddDays(1), "Dinner",
        action, action is null ? null : "Typo", byMe, by,
        [
            new LedgerAuditAmount(new LedgerAuditAccount("Food", "Category"), null, 30, "EUR"),
            new LedgerAuditAmount(new LedgerAuditAccount("Payables", "Payables"), "Sofi", -30, "EUR")
        ]);

    private static XLWorkbook Render(string language, IReadOnlyList<LedgerAuditMovement> movements, params LedgerAuditChange[] changes)
    {
        var report = ReportFile.Request(
            Guid.NewGuid(), ReportType.LedgerAudit, At.AddDays(-30), At, TimeZoneInfo.FindSystemTimeZoneById("Europe/Madrid"),
            language, [], 0, At);
        var output = new MemoryStream();

        new ExcelReportRenderer().Render(report, new LedgerAuditData(1, Wallets, movements, changes), At, output);
        output.Position = 0;

        return new XLWorkbook(output);
    }

    [Fact]
    public void Movements_hold_dates_in_the_time_zone_and_amounts_as_values()
    {
        using var workbook = Render("en", [Movement("Dinner", tags: ["trip", "food"])]);
        var sheet = workbook.Worksheet("Movements");

        Assert.Equal(XLDataType.DateTime, sheet.Cell(2, 1).DataType);
        Assert.Equal(new DateTime(2026, 7, 2, 0, 30, 15), sheet.Cell(2, 1).GetDateTime());
        Assert.Equal(["Bank", "Expense", "Dinner", "Uncategorized", "Sofi", "trip, food"], sheet.Range(2, 2, 2, 7).Cells().Select(c => c.GetText()));
        Assert.Equal(XLDataType.Number, sheet.Cell(2, 8).DataType);
        Assert.Equal((-30d, "EUR", 70d), (sheet.Cell(2, 8).GetDouble(), sheet.Cell(2, 9).GetText(), sheet.Cell(2, 10).GetDouble()));

        Assert.Equal(1, sheet.SheetView.SplitRow);
        Assert.True(sheet.AutoFilter.IsEnabled);
    }

    [Fact]
    public void A_movement_without_wallet_has_no_wallet_nor_balance()
    {
        using var workbook = Render("en", [Movement("Old debt", balance: null)]);
        var sheet = workbook.Worksheet("Movements");

        Assert.True(sheet.Cell(2, 2).IsEmpty());
        Assert.True(sheet.Cell(2, 10).IsEmpty());
        Assert.Equal(-30, sheet.Cell(2, 8).GetDouble());
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("=HYPERLINK(\"http://example.test\",\"x\")")]
    [InlineData("+34 600")]
    [InlineData("@SUM(A1)")]
    [InlineData("007")]
    [InlineData("2026-01-01")]
    public void Texts_are_never_formulas_nor_converted(string description)
    {
        using var workbook = Render("en", [Movement(description)]);
        var cell = workbook.Worksheet("Movements").Cell(2, 4);

        Assert.False(cell.HasFormula);
        Assert.Equal(XLDataType.Text, cell.DataType);
        Assert.Equal(description, cell.GetText());
    }

    [Fact]
    public void Characters_that_do_not_fit_in_a_workbook_are_dropped()
    {
        using var workbook = Render("en", [Movement("a\u0001b\u001fc 🍕 <&>")]);

        Assert.Equal("abc 🍕 <&>", workbook.Worksheet("Movements").Cell(2, 4).GetText());
    }

    [Fact]
    public void The_summary_lists_wallets_and_adds_them_by_currency()
    {
        using var workbook = Render("en", []);
        var sheet = workbook.Worksheet("Summary");

        Assert.Equal("Europe/Madrid", sheet.Cell("B4").GetText());
        Assert.Equal(["Bank", "Cash", "Dollars"], sheet.Range("A8:A10").Cells().Select(c => c.GetText()));
        Assert.Equal([100d, 10d, 40d, 70d], sheet.Range("C8:F8").Cells().Select(c => c.GetDouble()));

        Assert.Equal("Totals by currency", sheet.Cell("A12").GetText());
        Assert.Equal(["EUR", "USD"], sheet.Range("B13:B14").Cells().Select(c => c.GetText()));
        Assert.Equal([105d, 11d, 40d, 76d], sheet.Range("C13:F13").Cells().Select(c => c.GetDouble()));
    }

    [Fact]
    public void The_history_has_a_row_per_account_of_each_version()
    {
        using var workbook = Render(
            "en", [], Change("Changed", null), Change("Reversal", "Edit"), Change("Current", "Edit", byMe: false, by: "Bob"),
            Change("Current", "System", byMe: false));
        var sheet = workbook.Worksheet("History");

        Assert.Equal(9, sheet.LastRowUsed()!.RowNumber());
        Assert.Equal("0a1b2c3d", sheet.Cell(2, 1).GetText());
        Assert.Equal(("Changed", "Recorded", true), (sheet.Cell(2, 3).GetText(), sheet.Cell(2, 6).GetText(), sheet.Cell(2, 8).IsEmpty()));
        Assert.Equal(("Reversal", "Edited", "Typo", "Me"),
            (sheet.Cell(4, 3).GetText(), sheet.Cell(4, 6).GetText(), sheet.Cell(4, 7).GetText(), sheet.Cell(4, 8).GetText()));
        Assert.Equal(("Bob", "Ledger"), (sheet.Cell(6, 8).GetText(), sheet.Cell(8, 8).GetText()));
        Assert.Equal(("Food", 30d), (sheet.Cell(2, 11).GetText(), sheet.Cell(2, 13).GetDouble()));
        Assert.Equal(("I owe", "Sofi", -30d), (sheet.Cell(3, 11).GetText(), sheet.Cell(3, 12).GetText(), sheet.Cell(3, 13).GetDouble()));
    }

    [Fact]
    public void Spanish_files_have_spanish_sheets_headers_and_values()
    {
        using var workbook = Render("es", [Movement("Cena")], Change("Deleted", null), Change("Reversal", "Delete"));

        Assert.Equal(["Resumen", "Movimientos", "Historial"], workbook.Worksheets.Select(s => s.Name));
        Assert.Equal(
            ["Fecha", "Billetera", "Tipo", "Descripción", "Categoría", "Persona", "Etiquetas", "Importe", "Moneda", "Saldo"],
            workbook.Worksheet("Movimientos").Row(1).CellsUsed().Select(c => c.GetText()));
        Assert.Equal("Gasto", workbook.Worksheet("Movimientos").Cell(2, 3).GetText());
        Assert.Equal("Sin categoría", workbook.Worksheet("Movimientos").Cell(2, 5).GetText());
        Assert.Equal(("Eliminado", "Registrado"), (workbook.Worksheet("Historial").Cell(2, 3).GetText(), workbook.Worksheet("Historial").Cell(2, 6).GetText()));
        Assert.Equal("Yo", workbook.Worksheet("Historial").Cell(4, 8).GetText());
    }
}
