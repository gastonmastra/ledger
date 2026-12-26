using Ledger.Modules.Reports.Domain;
using Ledger.Modules.Transactions.Contracts;

namespace Ledger.Modules.Reports.Infrastructure.Excel;

/// <summary>Texts of the files in English and Spanish, with the same words the web app uses.</summary>
internal sealed class ReportLabels
{
    private readonly bool _spanish;

    private ReportLabels(bool spanish) => _spanish = spanish;

    public static ReportLabels For(string language) => new(language == ReportLanguages.Spanish);

    public string SummarySheet => Text("Summary", "Resumen");
    public string MovementsSheet => Text("Movements", "Movimientos");
    public string HistorySheet => Text("History", "Historial");

    public string Title => Text("Ledger audit", "Auditoría de movimientos");
    public string From => Text("From", "Desde");
    public string To => Text("To", "Hasta");
    public string TimeZone => Text("Time zone", "Zona horaria");
    public string GeneratedAt => Text("Generated", "Generado");
    public string TotalsByCurrency => Text("Totals by currency", "Totales por moneda");

    public string Wallet => Text("Wallet", "Billetera");
    public string Currency => Text("Currency", "Moneda");
    public string OpeningBalance => Text("Opening balance", "Saldo inicial");
    public string Inflow => Text("Money in", "Entradas");
    public string Outflow => Text("Money out", "Salidas");
    public string ClosingBalance => Text("Closing balance", "Saldo final");

    public string Date => Text("Date", "Fecha");
    public string Type => Text("Type", "Tipo");
    public string Description => Text("Description", "Descripción");
    public string Category => Text("Category", "Categoría");
    public string Person => Text("Person", "Persona");
    public string Tags => Text("Tags", "Etiquetas");
    public string Amount => Text("Amount", "Importe");
    public string Balance => Text("Balance", "Saldo");

    public string Entry => Text("Entry", "Entrada");
    public string Revision => Text("Revision", "Revisión");
    public string Status => Text("Status", "Estado");
    public string MovementDate => Text("Movement date", "Fecha del movimiento");
    public string RecordedDate => Text("Recorded on", "Fecha de registro");
    public string Action => Text("Action", "Acción");
    public string Reason => Text("Reason", "Motivo");
    public string ChangedBy => Text("Changed by", "Cambiado por");
    public string Account => Text("Account", "Cuenta");

    public string Kind(string kind) => kind switch
    {
        "OpeningBalance" => Text("Opening balance", "Saldo inicial"),
        "Income" => Text("Income", "Ingreso"),
        "Expense" => Text("Expense", "Gasto"),
        "Transfer" => Text("Transfer", "Transferencia"),
        "Loan" => Text("Loan", "Préstamo"),
        "Split" => Text("Split", "División"),
        "Settlement" => Text("Settlement", "Liquidación"),
        "WalletAssignment" => Text("Wallet assigned", "Billetera asignada"),
        "OpeningBalanceReversal" => Text("Opening balance replaced", "Saldo inicial reemplazado"),
        "BalanceAdjustment" => Text("Balance adjustment", "Ajuste de saldo"),
        "InitialDebt" => Text("Existing debt", "Deuda existente"),
        "Reversal" => Text("Reversal", "Reversión"),
        "InvestmentBuy" => Text("Investment purchase", "Compra de inversión"),
        "InvestmentSell" => Text("Investment sale", "Venta de inversión"),
        "InvestmentOpening" => Text("Investment already owned", "Inversión que ya tenía"),
        "GroupClosing" => Text("Group closed", "Grupo cerrado"),
        "DebtCancellation" => Text("Cancelled debt", "Deuda perdonada"),
        _ => kind
    };

    public string StatusOf(string status) => status switch
    {
        "Current" => Text("Current", "Vigente"),
        "Changed" => Text("Changed", "Modificado"),
        "Deleted" => Text("Deleted", "Eliminado"),
        "Reversal" => Text("Reversal", "Reversión"),
        _ => status
    };

    public string ActionOf(string? action) => action switch
    {
        null => Text("Recorded", "Registrado"),
        "Edit" => Text("Edited", "Editado"),
        "Delete" => Text("Deleted", "Eliminado"),
        "Restore" => Text("Restored", "Restaurado"),
        "System" => Text("Changed by Ledger", "Cambiado por Ledger"),
        _ => action
    };

    /// <summary>System accounts have fixed English names in the ledger.</summary>
    public string AccountOf(LedgerAuditAccount account) => account.Purpose switch
    {
        "Receivables" => Text("Owed to me", "Me deben"),
        "Payables" => Text("I owe", "Debo"),
        "OpeningBalances" => Text("Opening balances", "Saldos iniciales"),
        "CurrencyExchange" => Text("Currency exchange", "Cambio de moneda"),
        "Uncategorized" => Text("Uncategorized", "Sin categoría"),
        "UncategorizedIncome" => Text("Uncategorized income", "Ingresos sin categoría"),
        "PendingSettlements" => Text("Pending settlements", "Liquidaciones pendientes"),
        "BalanceAdjustments" => Text("Balance adjustments", "Ajustes de saldo"),
        "InvestmentGains" => Text("Investment gains", "Ganancias de inversiones"),
        _ => account.Name
    };

    public string ChangedByOf(LedgerAuditChange change) => change switch
    {
        { Action: null } => "",
        { ChangedByMe: true } => Text("Me", "Yo"),
        { ChangedByName: { } name } => name,
        { Action: "System" } => "Ledger",
        _ => Text("(unknown)", "(desconocido)")
    };

    private string Text(string english, string spanish) => _spanish ? spanish : english;
}
