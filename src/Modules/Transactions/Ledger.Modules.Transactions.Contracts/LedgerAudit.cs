namespace Ledger.Modules.Transactions.Contracts;

/// <summary>
/// Asks the ledger for the movements of one user in a period and the history of what was changed. The
/// ledger stores them as a <see cref="LedgerAuditData"/> JSON and answers with its key
/// (<see cref="LedgerAuditDataReady"/>), or with <see cref="LedgerAuditDataFailed"/>.
/// </summary>
/// <param name="To">Last instant of the period (included).</param>
/// <param name="WalletIds">Only these wallets; empty means everything.</param>
public sealed record LedgerAuditDataRequested(
    Guid ReportId,
    Guid OwnerId,
    DateTimeOffset From,
    DateTimeOffset To,
    IReadOnlyList<Guid> WalletIds);

/// <param name="ObjectKey">Where the JSON is in the object storage. The data itself never travels in messages.</param>
public sealed record LedgerAuditDataReady(Guid ReportId, string ObjectKey, int SchemaVersion);

/// <summary>The request cannot be answered (a business error; infrastructure failures are retried instead).</summary>
/// <param name="Reason">A stable code, e.g. <see cref="LedgerAuditFailures.WalletNotFound"/>.</param>
public sealed record LedgerAuditDataFailed(Guid ReportId, string Reason);

public static class LedgerAuditFailures
{
    /// <summary>One of the wallets does not exist or belongs to somebody else.</summary>
    public const string WalletNotFound = "report.wallet_not_found";
}

/// <summary>The JSON document behind an audit report.</summary>
public sealed record LedgerAuditData(
    int SchemaVersion,
    IReadOnlyList<LedgerAuditWallet> Wallets,
    IReadOnlyList<LedgerAuditMovement> Movements,
    IReadOnlyList<LedgerAuditChange> Changes)
{
    public const int CurrentSchemaVersion = 1;

    /// <summary>Key of the document of a report. Deterministic: preparing it again replaces it.</summary>
    public static string KeyOf(Guid reportId) => $"tmp/{reportId}.json";
}

/// <summary>A wallet in the period: <c>ClosingBalance = OpeningBalance + Inflow − Outflow</c>.</summary>
/// <param name="OpeningBalance">Balance just before the period.</param>
/// <param name="Outflow">Money that left it, as a positive amount.</param>
public sealed record LedgerAuditWallet(
    Guid WalletId,
    string Name,
    string Currency,
    decimal OpeningBalance,
    decimal Inflow,
    decimal Outflow,
    decimal ClosingBalance);

/// <summary>
/// The current version of a transaction, as one row per wallet it touches (a transfer has two). A
/// transaction that touches no wallet has one row per currency, without wallet and balance.
/// </summary>
/// <param name="Amount">Money into (+) or out of (−) the wallet. Without wallet: income (+) or expense (−), else
/// what others owe the user (+) or the user owes (−), else the amount moved.</param>
/// <param name="Balance">Balance of the wallet after this row.</param>
public sealed record LedgerAuditMovement(
    Guid TransactionId,
    Guid EntryId,
    DateTimeOffset OccurredAt,
    Guid? WalletId,
    string? WalletName,
    string Kind,
    string? Description,
    IReadOnlyList<LedgerAuditAccount> Categories,
    IReadOnlyList<string> People,
    IReadOnlyList<string> Tags,
    decimal Amount,
    string Currency,
    decimal? Balance);

/// <param name="Purpose">What the account is for (Wallet, Category, Uncategorized…): system accounts are translated by it.</param>
public sealed record LedgerAuditAccount(string Name, string Purpose);

/// <summary>One version, or reversal, of an entry that was edited, deleted or restored.</summary>
/// <param name="Status">Current, Changed, Deleted or Reversal.</param>
/// <param name="Action">Edit, Delete, Restore or System; null for the original recording.</param>
/// <param name="ChangedByMe">The owner of the books made the change.</param>
/// <param name="ChangedByName">Name of the contact who made it; null for the owner, the system or somebody unknown.</param>
public sealed record LedgerAuditChange(
    Guid TransactionId,
    Guid EntryId,
    int Revision,
    string Status,
    string Kind,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    string? Description,
    string? Action,
    string? Reason,
    bool ChangedByMe,
    string? ChangedByName,
    IReadOnlyList<LedgerAuditAmount> Amounts);

/// <param name="Amount">Debit-signed amount on the account.</param>
/// <param name="Person">Counterparty of what is owed, if any.</param>
public sealed record LedgerAuditAmount(LedgerAuditAccount Account, string? Person, decimal Amount, string Currency);
