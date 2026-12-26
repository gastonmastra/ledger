using System.Text.Json;
using Ledger.BuildingBlocks.Application;
using Ledger.Modules.Transactions.Contracts;
using Ledger.Modules.Transactions.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Transactions.Application.Queries;

/// <param name="ObjectKey">Where the data was stored; null when the request was refused.</param>
/// <param name="FailureReason">A code of <see cref="LedgerAuditFailures"/>.</param>
public sealed record LedgerAuditResult(string? ObjectKey, string? FailureReason);

/// <summary>Collects the data of an audit report and stores it for the Reports module. It writes nothing in the ledger.</summary>
public sealed record PrepareLedgerAuditCommand(LedgerAuditDataRequested Request) : ICommand<LedgerAuditResult>;

internal sealed class LedgerAuditHandler(
    ITransactionsDbContext dbContext,
    TransactionMapper mapper,
    PersonNames personNames,
    IObjectStorage storage)
    : ICommandHandler<PrepareLedgerAuditCommand, LedgerAuditResult>
{
    public async Task<LedgerAuditResult> Handle(PrepareLedgerAuditCommand command, CancellationToken cancellationToken)
    {
        var request = command.Request;

        var accounts = await dbContext.LedgerAccounts.AsNoTracking()
            .Where(a => a.OwnerId == request.OwnerId && a.Purpose == LedgerAccountPurpose.Wallet)
            .OrderBy(a => a.Name).ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);

        var filtered = request.WalletIds.Count != 0;

        if (filtered)
        {
            accounts = accounts.Where(a => request.WalletIds.Contains(a.ReferenceId!.Value)).ToList();

            if (accounts.Count != request.WalletIds.Distinct().Count())
                return new LedgerAuditResult(null, LedgerAuditFailures.WalletNotFound);
        }

        var accountIds = accounts.Select(a => a.Id).ToList();
        var openings = await OpeningBalancesAsync(request, accountIds, cancellationToken);
        var movements = await MovementsAsync(request, accounts, filtered, openings, cancellationToken);
        var changes = await ChangesAsync(request, accountIds, filtered, cancellationToken);

        var data = new LedgerAuditData(
            LedgerAuditData.CurrentSchemaVersion,
            WalletsOf(accounts, openings, movements),
            movements,
            changes);

        var key = LedgerAuditData.KeyOf(request.ReportId);

        using var json = new MemoryStream();
        await JsonSerializer.SerializeAsync(json, data, JsonSerializerOptions.Web, cancellationToken);
        json.Position = 0;
        await storage.PutAsync(key, json, "application/json", cancellationToken);

        return new LedgerAuditResult(key, null);
    }

    /// <summary>
    /// Only current versions, as in the movements. The result is the real balance: every reversal has the
    /// date of what it cancels, so both are on the same side of any date.
    /// </summary>
    private async Task<Dictionary<AccountId, decimal>> OpeningBalancesAsync(
        LedgerAuditDataRequested request,
        List<AccountId> accountIds,
        CancellationToken cancellationToken)
        => await (
                from p in dbContext.Postings
                join t in Current(request.OwnerId) on p.TransactionId equals t.Id
                where accountIds.Contains(p.AccountId) && t.OccurredAt < request.From
                group p by p.AccountId into g
                select new { g.Key, Balance = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Balance, cancellationToken);

    private async Task<List<LedgerAuditMovement>> MovementsAsync(
        LedgerAuditDataRequested request,
        List<LedgerAccount> accounts,
        bool filtered,
        Dictionary<AccountId, decimal> openings,
        CancellationToken cancellationToken)
    {
        var transactions = Current(request.OwnerId)
            .Where(t => t.OccurredAt >= request.From && t.OccurredAt <= request.To);

        if (filtered)
        {
            var accountIds = accounts.Select(a => a.Id).ToList();
            transactions = transactions.Where(t => t.Postings.Any(p => accountIds.Contains(p.AccountId)));
        }

        var items = await transactions
            .OrderBy(t => t.OccurredAt).ThenBy(t => t.CreatedAt).ThenBy(t => t.Id)
            .Include(t => t.Postings)
            .ToListAsync(cancellationToken);

        var balances = accounts.ToDictionary(a => a.ReferenceId!.Value, a => openings.GetValueOrDefault(a.Id));
        var rows = new List<LedgerAuditMovement>();

        foreach (var transaction in await mapper.ToDtosAsync(request.OwnerId, items, cancellationToken))
        {
            var walletPostings = transaction.Postings.Where(p => p.WalletId is not null).ToList();

            if (walletPostings.Count == 0)
            {
                rows.AddRange(transaction.Postings
                    .GroupBy(p => p.Currency)
                    .Select(g => Row(transaction, null, AmountWithoutWallet(g.ToList()), g.Key, null)));
                continue;
            }

            // Money leaves one wallet before it enters the other.
            foreach (var posting in walletPostings.OrderBy(p => p.Amount))
            {
                if (!balances.TryGetValue(posting.WalletId!.Value, out var balance))
                    continue; // The other side of a transfer, in a wallet that was not asked for.

                balances[posting.WalletId.Value] = balance += posting.Amount;
                rows.Add(Row(transaction, posting, posting.Amount, posting.Currency, balance));
            }
        }

        return rows;
    }

    private static LedgerAuditMovement Row(
        TransactionDto transaction, PostingDto? wallet, decimal amount, string currency, decimal? balance)
        => new(
            transaction.Id,
            transaction.EntryId,
            transaction.OccurredAt,
            wallet?.WalletId,
            wallet?.AccountName,
            transaction.Kind.ToString(),
            transaction.Description,
            transaction.Postings
                .Where(p => IsIncomeOrExpense(p.AccountPurpose))
                .Select(p => new LedgerAuditAccount(p.AccountName, p.AccountPurpose))
                .Distinct()
                .ToList(),
            transaction.Postings.Select(p => p.CounterpartyName).OfType<string>().Distinct().Order().ToList(),
            transaction.Tags.Select(t => t.Name).ToList(),
            amount,
            currency,
            balance);

    /// <summary>
    /// What a transaction without wallet means for the user, in one currency: income (+) or expense (−);
    /// else what they are owed (+) or owe (−); else the amount moved between accounts.
    /// </summary>
    internal static decimal AmountWithoutWallet(IReadOnlyCollection<PostingDto> postings)
    {
        var result = -postings.Where(p => IsIncomeOrExpense(p.AccountPurpose)).Sum(p => p.Amount);

        if (result == 0)
        {
            result = postings
                .Where(p => p.AccountPurpose is nameof(LedgerAccountPurpose.Receivables) or nameof(LedgerAccountPurpose.Payables))
                .Sum(p => p.Amount);
        }

        return result != 0 ? result : postings.Where(p => p.Amount > 0).Sum(p => p.Amount);
    }

    private static bool IsIncomeOrExpense(string purpose)
        => purpose is nameof(LedgerAccountPurpose.Category)
            or nameof(LedgerAccountPurpose.Uncategorized)
            or nameof(LedgerAccountPurpose.UncategorizedIncome);

    private static List<LedgerAuditWallet> WalletsOf(
        List<LedgerAccount> accounts,
        Dictionary<AccountId, decimal> openings,
        List<LedgerAuditMovement> movements)
    {
        var amounts = movements.Where(m => m.WalletId is not null).ToLookup(m => m.WalletId!.Value, m => m.Amount);

        return accounts
            .Select(a =>
            {
                var opening = openings.GetValueOrDefault(a.Id);
                var inflow = amounts[a.ReferenceId!.Value].Where(x => x > 0).Sum();
                var outflow = -amounts[a.ReferenceId!.Value].Where(x => x < 0).Sum();

                return new LedgerAuditWallet(
                    a.ReferenceId!.Value, a.Name, a.Currency.ToString()!, opening, inflow, outflow, opening + inflow - outflow);
            })
            .ToList();
    }

    /// <summary>
    /// Every version and reversal of the entries that were changed and have some version in the period (and,
    /// when only some wallets were asked for, some version that touches one of them).
    /// </summary>
    private async Task<List<LedgerAuditChange>> ChangesAsync(
        LedgerAuditDataRequested request,
        List<AccountId> accountIds,
        bool filtered,
        CancellationToken cancellationToken)
    {
        var own = dbContext.Transactions.AsNoTracking().Where(t => t.OwnerId == request.OwnerId);

        // Every change starts by reversing a version.
        var changed = own.Where(t => t.ReversedById != null).Select(t => t.EntryId);
        var inPeriod = own.Where(t => t.OccurredAt >= request.From && t.OccurredAt <= request.To).Select(t => t.EntryId);

        var versions = own.Where(t => changed.Contains(t.EntryId) && inPeriod.Contains(t.EntryId));

        if (filtered)
        {
            var touching = own.Where(t => t.Postings.Any(p => accountIds.Contains(p.AccountId))).Select(t => t.EntryId);
            versions = versions.Where(t => touching.Contains(t.EntryId));
        }

        var items = (await versions.Include(t => t.Postings).ToListAsync(cancellationToken))
            .GroupBy(t => t.EntryId)
            .Select(entry => entry
                // Each version followed by the reversal that cancelled it (they share the revision number).
                .OrderBy(t => t.Revision).ThenBy(t => t.IsReversal).ThenBy(t => t.CreatedAt)
                .ToList())
            .OrderBy(entry => entry[0].OccurredAt).ThenBy(entry => entry[0].CreatedAt).ThenBy(entry => entry[0].EntryId.Value)
            .SelectMany(entry => entry)
            .ToList();

        var dtos = await mapper.ToDtosAsync(request.OwnerId, items, cancellationToken);
        var names = await personNames.OfAsync(request.OwnerId, cancellationToken);

        return items
            .Zip(dtos, (transaction, dto) => new LedgerAuditChange(
                dto.Id,
                dto.EntryId,
                dto.Revision,
                dto.Status.ToString(),
                dto.Kind.ToString(),
                dto.OccurredAt,
                transaction.CreatedAt,
                dto.Description,
                transaction.ChangeAction?.ToString(),
                transaction.ChangeReason,
                transaction.ChangedByUserId == request.OwnerId,
                transaction.ChangedByUserId is { } by ? names.GetValueOrDefault(by) : null,
                dto.Postings
                    .Select(p => new LedgerAuditAmount(
                        new LedgerAuditAccount(p.AccountName, p.AccountPurpose), p.CounterpartyName, p.Amount, p.Currency))
                    .ToList()))
            .ToList();
    }

    private IQueryable<Transaction> Current(Guid ownerId)
        => dbContext.Transactions.AsNoTracking()
            .Where(t => t.OwnerId == ownerId
                        && t.ReversedById == null
                        && t.Kind != TransactionKind.Reversal
                        && t.Kind != TransactionKind.OpeningBalanceReversal);
}
