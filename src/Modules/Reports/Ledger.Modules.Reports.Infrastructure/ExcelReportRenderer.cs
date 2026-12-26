using Ledger.Modules.Reports.Application;
using Ledger.Modules.Reports.Domain;
using Ledger.Modules.Transactions.Contracts;

namespace Ledger.Modules.Reports.Infrastructure;

internal sealed class ExcelReportRenderer : IReportRenderer
{
    public string ContentType => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public void Render(ReportFile report, LedgerAuditData data, DateTimeOffset generatedAt, Stream output)
        => throw new NotImplementedException("The workbook is written in a later step.");
}
