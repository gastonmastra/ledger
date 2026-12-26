// Mirrors of the Ledger HTTP API contracts (JSON, camelCase, enums as strings).

export type Currency = 'EUR' | 'USD' | 'ARS';
export const CURRENCIES: readonly Currency[] = ['EUR', 'USD', 'ARS'];

export interface Me {
  id: string;
  personId: string;
  email: string;
  displayName: string;
}

export type WalletStatus = 'Active' | 'Archived';

export interface Wallet {
  id: string;
  name: string;
  currency: Currency;
  balance: number;
  status: WalletStatus;
  createdAt: string;
  isReady: boolean;
}

export type CategoryType = 'Income' | 'Expense';

export interface Category {
  id: string;
  name: string;
  type: CategoryType;
  isArchived: boolean;
}

export type ContactOrigin = 'Manual' | 'Mirrored';

export interface Contact {
  id: string;
  personId: string;
  name: string;
  email: string | null;
  linkedUserId: string | null;
  isLinked: boolean;
  origin: ContactOrigin;
  isInUse: boolean;
  /** A link request waiting for the user's answer (only for contacts already used in debts). */
  pendingLinkRequestId: string | null;
}

export type LinkRequestStatus = 'Pending' | 'Applying' | 'Applied' | 'Rejected' | 'Cancelled' | 'Failed';

/** Linking a contact that already has debts: the user must accept it. */
export interface LinkRequest {
  id: string;
  /** Incoming: somebody wants to link one of their contacts to me. Outgoing: I asked. */
  direction: 'Incoming' | 'Outgoing';
  contactId: string;
  contactName: string;
  ownerId: string;
  ownerName: string;
  targetUserId: string;
  targetName: string;
  status: LinkRequestStatus;
  failureReason: string | null;
  createdAt: string;
  answeredAt: string | null;
}

export interface LinkPreviewBalance {
  counterpartyId: string;
  name: string;
  kind: 'Person';
  currency: Currency;
  /** Positive: owed to the user; negative: the user owes it. */
  amount: number;
}

/** What accepting a link request copies into the user's books. */
export interface LinkPreview {
  requestId: string;
  operations: number;
  balances: LinkPreviewBalance[];
}

export type TransactionKind =
  | 'OpeningBalance'
  | 'Income'
  | 'Expense'
  | 'Transfer'
  | 'Loan'
  | 'Split'
  | 'Settlement'
  | 'WalletAssignment'
  | 'OpeningBalanceReversal'
  | 'BalanceAdjustment'
  | 'InitialDebt'
  | 'Reversal'
  | 'InvestmentBuy'
  | 'InvestmentSell'
  | 'InvestmentOpening'
  /** The balance an old group left, moved to debts per person when groups were removed. */
  | 'GroupClosing'
  /** A debt that will not be paid: an expense of the creditor, income of the debtor. */
  | 'DebtCancellation';

export type AccountPurpose =
  | 'Wallet'
  | 'Category'
  | 'Receivables'
  | 'Payables'
  | 'OpeningBalances'
  | 'CurrencyExchange'
  | 'Uncategorized'
  | 'UncategorizedIncome'
  | 'PendingSettlements'
  | 'BalanceAdjustments'
  | 'Investment'
  | 'InvestmentGains';

export interface Posting {
  accountId: string;
  accountName: string;
  accountPurpose: AccountPurpose | '';
  walletId: string | null;
  amount: number;
  currency: Currency;
  counterpartyId: string | null;
  counterpartyName: string | null;
  /** Set on category postings. */
  categoryId: string | null;
}

/** Current: the version that counts. Changed/Deleted: replaced or deleted. Reversal: cancels another one. */
export type TransactionStatus = 'Current' | 'Changed' | 'Deleted' | 'Reversal';

/** A private label of mine for income, expenses and splits (e.g. a trip). */
export interface Tag {
  id: string;
  name: string;
}

/** A tag with how many movements have it and what they add up to, per currency. */
export interface TagSummary extends Tag {
  count: number;
  totals: { currency: Currency; income: number; expenses: number }[];
}

export interface Transaction {
  id: string;
  /** Stable id of the entry: every version of a transaction shares it. */
  entryId: string;
  revision: number;
  occurredAt: string;
  description: string | null;
  kind: TransactionKind;
  status: TransactionStatus;
  correlationId: string | null;
  changeReason: string | null;
  /** Income, expense or transfer that can be edited here. */
  editable: boolean;
  deletable: boolean;
  postings: Posting[];
  tags: Tag[];
  /** Only income, expenses and splits can have tags. */
  taggable: boolean;
}

export type ChangeAction = 'Edit' | 'Delete' | 'Restore' | 'System';

export interface TransactionHistoryItem {
  id: string;
  revision: number;
  kind: TransactionKind;
  status: TransactionStatus;
  occurredAt: string;
  recordedAt: string;
  description: string | null;
  action: ChangeAction | null;
  reason: string | null;
  changedByUserId: string | null;
  changedByMe: boolean;
  changedByName: string | null;
  postings: Posting[];
}

export interface TransactionActivity {
  transactionId: string;
  entryId: string;
  kind: TransactionKind;
  action: ChangeAction;
  description: string | null;
  reason: string;
  at: string;
  changedByMe: boolean;
  changedByName: string | null;
}

export interface ReviseTransactionRequest {
  walletId: string;
  amount: number;
  occurredAt: string;
  reason: string;
  toWalletId?: string | null;
  receivedAmount?: number | null;
  categoryId?: string | null;
  description?: string | null;
}

export interface BooksLock {
  lockedUntil: string | null;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface TransactionFilter {
  page: number;
  pageSize: number;
  walletId?: string | null;
  categoryId?: string | null;
  contactId?: string | null;
  tagId?: string | null;
  from?: string | null;
  to?: string | null;
  includeHistory?: boolean;
}

export interface CurrencySummary {
  currency: Currency;
  wallets: number;
  owedToMe: number;
  iOwe: number;
  pending: number;
  net: number;
  /** Net effect of balance adjustments on the wallets (already included in `wallets`). */
  adjustments: number;
}

export interface WalletBalance {
  walletId: string;
  name: string;
  currency: Currency;
  balance: number;
}

export interface CounterpartyBalance {
  counterpartyId: string;
  name: string;
  kind: 'Contact' | 'Group';
  currency: Currency;
  owedToMe: number;
  iOwe: number;
  net: number;
}

export interface Summary {
  totals: CurrencySummary[];
  wallets: WalletBalance[];
  counterparties: CounterpartyBalance[];
}

export interface PendingAssignment {
  id: string;
  operationId: string;
  /** Positive: money I received. Negative: money I paid. */
  amount: number;
  currency: Currency;
  counterpartyId: string | null;
  counterpartyName: string | null;
  description: string | null;
  occurredAt: string;
}

export type OperationKind = 'Loan' | 'Split' | 'Settlement' | 'InitialDebt' | 'DebtCancellation';
export type OperationStatus = 'Pending' | 'Completed' | 'Rejected' | 'Superseded' | 'Deleted';

export interface Operation {
  id: string;
  kind: OperationKind;
  status: OperationStatus;
  rejectionReason: string | null;
  createdAt: string;
  completedAt: string | null;
}

export type DebtDirection = 'OwedToMe' | 'IOwe';
export type DebtStatus = 'Pending' | 'Open' | 'Settled' | 'Rejected' | 'Superseded';

export interface Debt {
  id: string;
  operationId: string;
  counterpartyPersonId: string;
  counterpartyName: string;
  direction: DebtDirection;
  amount: number;
  currency: Currency;
  status: DebtStatus;
  /** A payment still being recorded is paying it. */
  isSettling: boolean;
  /** Paid with money so far. Remaining: what is still owed. */
  paid: number;
  /** Cancelled out with debts in the other direction: no money moved. */
  offset: number;
  /** Closed without money: it will not be charged. */
  cancelled: number;
  /** I may cancel what is left: I am owed, or the creditor has no account. */
  canCancel: boolean;
  remaining: number;
  isPartiallyPaid: boolean;
  /** When the loan, split or existing debt that created it happened. */
  occurredAt: string;
  description: string | null;
  createdAt: string;
  /** A change of its operation is waiting for confirmation. */
  pendingChange: boolean;
  /** Somebody rejected the last change: their books keep the previous version. */
  disputed: boolean;
}

export interface ContactDebts {
  personId: string;
  name: string;
  currency: Currency;
  owedToMe: number;
  iOwe: number;
  net: number;
}

export interface MyDebts {
  debts: Debt[];
  byContact: ContactDebts[];
}

export type SplitMethod = 'Equal' | 'Custom' | 'Percent';

export interface SplitPayer {
  personId: string;
  amount: number;
  walletId?: string | null;
}

export interface SplitParticipant {
  personId: string;
  value?: number | null;
}

export interface OpeningBalance {
  amount: number;
  occurredAt: string | null;
}

export type InitialDebtDirection = 'IOwe' | 'TheyOweMe';

export interface InitialDebtRequest {
  contactId: string;
  direction: InitialDebtDirection;
  amount: number;
  currency: Currency;
  occurredAt?: string | null;
  description?: string | null;
}

export type ReportGranularity = 'Day' | 'Month';

export interface ReportBucket {
  start: string;
  income: number;
  expenses: number;
  /** wallets + owedToMe − iOwe, at the end of the bucket. */
  netWorth: number;
  /** Money in wallets (pending settlements included). */
  wallets: number;
  owedToMe: number;
  /** What I owe (positive). */
  iOwe: number;
}

export interface CategoryAmount {
  accountId: string;
  name: string;
  purpose: AccountPurpose;
  amount: number;
}

export interface ReportWallet {
  walletId: string;
  name: string;
  balance: number;
}

export interface Report {
  currency: Currency;
  currencies: Currency[];
  granularity: ReportGranularity;
  totalIncome: number;
  totalExpenses: number;
  buckets: ReportBucket[];
  spendingByCategory: CategoryAmount[];
  walletBalances: ReportWallet[];
  /** Net worth in money just before the period starts. */
  openingNetWorth: number;
}

export interface PeriodAmounts {
  income: number;
  expenses: number;
}

export interface CategoryComparison {
  accountId: string;
  name: string;
  purpose: AccountPurpose;
  current: number;
  previous: number;
  average: number | null;
}

/** A month against the previous one and the average of the last complete months. */
export interface Analysis {
  currency: Currency;
  currencies: Currency[];
  /** yyyy-MM. */
  month: string;
  /** Days that are compared: up to today, or the whole month. */
  comparedDays: number;
  isPartial: boolean;
  /** Complete months in the average, 0 to 3. */
  averageMonths: number;
  current: PeriodAmounts;
  previous: PeriodAmounts;
  average: PeriodAmounts | null;
  /** Income − expenses of those months, always complete. */
  averageMonthlySavings: number | null;
  /** Accumulated spending, days 1 to 31; current is null for the days that have not arrived. */
  pace: { day: number; current: number | null; average: number | null }[];
  categories: CategoryComparison[];
  /** The 12 months up to the selected one. */
  months: (PeriodAmounts & { month: string })[];
}

export interface SplitRequest {
  total: number;
  currency: Currency;
  method: SplitMethod;
  payers: SplitPayer[];
  participants: SplitParticipant[];
  categoryId?: string | null;
  description?: string | null;
  occurredAt?: string | null;
  /** My tags for my part of it (nobody else sees them). */
  tagIds?: string[];
}

/** Debt and Contact: full settlements recorded before partial payments. GroupPair: payments of old groups. */
export type SettlementScope = 'Debt' | 'Contact' | 'GroupPair' | 'Payment';

export type PaymentDirection = 'TheyPaidMe' | 'IPaidThem';

/** Money paid between me and a contact: it pays our debts oldest first. */
export interface RecordPaymentRequest {
  contactId: string;
  currency: Currency;
  direction: PaymentDirection;
  amount: number;
  walletId: string;
  occurredAt?: string | null;
  description?: string | null;
}

/** A new payment (contactId, currency, direction) or an edit of one (operationId). */
export interface PreviewPaymentRequest {
  amount: number;
  contactId?: string;
  currency?: Currency;
  direction?: PaymentDirection;
  operationId?: string;
}

export interface PaymentPreviewLine {
  debtId: string;
  operationId: string;
  description: string | null;
  occurredAt: string;
  direction: DebtDirection;
  debtAmount: number;
  remainingBefore: number;
  paid: number;
  remainingAfter: number;
}

/** Balances: positive when they owe me. Extra: paid beyond what was owed (a new debt). */
export interface PaymentPreview {
  lines: PaymentPreviewLine[];
  extra: number;
  extraDirection: DebtDirection | null;
  balanceBefore: number;
  balanceAfter: number;
}

/** A debt a payment paid (part of). */
export interface PaymentAllocation {
  debtId: string;
  operationId: string;
  description: string | null;
  occurredAt: string;
  direction: DebtDirection;
  debtAmount: number;
  amount: number;
}

/** A payment that paid (part of) a debt. */
/** A payment of a debt, or its cancellation (kind). */
export interface DebtPayment {
  kind: OperationKind;
  settlementOperationId: string;
  entryId: string;
  status: OperationStatus;
  occurredAt: string;
  description: string | null;
  amount: number;
}
export type ChangeKind = 'Revise' | 'Delete' | 'Restore';
export type ChangeStatus = 'Pending' | 'Applying' | 'Applied' | 'Failed';
export type ApprovalStatus = 'Pending' | 'Accepted' | 'Rejected';

export interface PersonAmount {
  personId: string;
  name: string;
  amount: number;
  /** Only my own wallet, and only if I recorded the operation. */
  walletId: string | null;
}

export interface PendingChange {
  changeId: string;
  kind: ChangeKind;
  requestedByName: string;
  requestedByMe: boolean;
  reason: string;
  waitingFor: string[];
  waitingForMe: boolean;
}

/**
 * A loan, existing debt, split or settlement from my point of view. contactId, walletId and
 * categoryId are only set if I recorded it (they are mine).
 */
export interface OperationDetails extends Operation {
  entryId: string;
  revision: number;
  occurredAt: string;
  description: string | null;
  currency: Currency;
  total: number;
  /** Expenses and payments of an old group: kept as history, they cannot change. */
  groupId: string | null;
  groupName: string | null;
  method: SplitMethod | null;
  scope: SettlementScope | null;
  recordedByMe: boolean;
  recordedByName: string;
  fromPersonId: string | null;
  fromName: string | null;
  toPersonId: string | null;
  toName: string | null;
  counterpartyPersonId: string | null;
  counterpartyName: string | null;
  contactId: string | null;
  direction: InitialDebtDirection | null;
  walletId: string | null;
  categoryId: string | null;
  payers: PersonAmount[];
  shares: PersonAmount[];
  isDisputed: boolean;
  pendingChange: PendingChange | null;
  canEdit: boolean;
  canDelete: boolean;
  canRestore: boolean;
  /** Why it cannot change now (an error code). */
  blockedReason: string | null;
  /** Payments (or settlements) to change or undo before changing it. */
  settlementOperationIds: string[];
  /** Payments and cancelled debts: the debts they closed and how much of each. */
  allocations: PaymentAllocation[] | null;
  /** Payments: paid beyond what was owed (it became a debt of the payee to the payer). */
  extraAmount: number;
}

export interface OperationFilter {
  kind?: OperationKind | null;
  personId?: string | null;
  includeHistory?: boolean;
  page: number;
  pageSize: number;
}

export interface ChangeSnapshot {
  total: number;
  currency: Currency;
  occurredAt: string;
  description: string | null;
  fromName: string | null;
  toName: string | null;
  payers: PersonAmount[];
  shares: PersonAmount[];
}

export interface Approval {
  userId: string;
  name: string;
  status: ApprovalStatus;
  reason: string | null;
  respondedAt: string | null;
}

export interface OperationChange {
  id: string;
  operationId: string;
  entryId: string;
  operationKind: OperationKind;
  kind: ChangeKind;
  status: ChangeStatus;
  requestedByName: string;
  requestedByMe: boolean;
  reason: string;
  createdAt: string;
  appliedAt: string | null;
  failureReason: string | null;
  newOperationId: string | null;
  approvals: Approval[];
  myApproval: ApprovalStatus | null;
  disputed: boolean;
  current: ChangeSnapshot;
  /** Null for a delete. */
  proposed: ChangeSnapshot | null;
}

export interface OperationHistory {
  versions: OperationDetails[];
  changes: OperationChange[];
}

export interface ChangeResult {
  changeId: string;
  operationId: string;
  kind: ChangeKind;
  status: ChangeStatus;
  newOperationId: string | null;
  /** Names of the people who still have to answer. */
  waitingFor: string[];
}

/** What is left of a debt will not be paid. categoryId: expense if I was owed, income if I owed. */
export interface CancelDebtRequest {
  categoryId?: string | null;
  occurredAt?: string | null;
  description?: string | null;
}

/** New values of an operation (every field of its kind is sent again) and why it changes. */
export interface ReviseOperationRequest {
  reason: string;
  occurredAt: string;
  description?: string | null;
  amount?: number | null;
  currency?: Currency | null;
  contactId?: string | null;
  direction?: InitialDebtDirection | null;
  walletId?: string | null;
  method?: SplitMethod | null;
  payers?: SplitPayer[] | null;
  participants?: SplitParticipant[] | null;
  categoryId?: string | null;
}

/** RFC 7807 problem details returned by the API. */
export interface ProblemDetails {
  title?: string;
  detail?: string;
  status?: number;
  code?: string;
  errors?: Record<string, string[]>;
}

// Investments

export type AssetType = 'Stock' | 'Etf' | 'Crypto' | 'Bond' | 'Fund' | 'Other';
export const ASSET_TYPES: readonly AssetType[] = ['Stock', 'Etf', 'Crypto', 'Bond', 'Fund', 'Other'];
export type AssetStatus = 'Active' | 'Archived';
export type ValuationSource = 'Sell' | 'Buy' | 'Cost';
export type TradeKind = 'Buy' | 'Sell' | 'Opening';
export type TradeStatus = 'Pending' | 'Completed' | 'Rejected';
export type PriceSide = 'Buy' | 'Sell';
export type PriceSource = 'Trade' | 'Manual';

/** An asset and my holding of it, valued now. */
export interface Asset {
  id: string;
  name: string;
  symbol: string | null;
  type: AssetType;
  currency: Currency;
  status: AssetStatus;
  quantity: number;
  costBasis: number;
  averageCost: number | null;
  buyPrice: number | null;
  sellPrice: number | null;
  /** Price used for the market value: the latest sell price, else the latest buy price, else the average cost. */
  valuationPrice: number | null;
  valuationSource: ValuationSource | null;
  marketValue: number;
  unrealizedGain: number;
  realizedGain: number;
  lastTradeAt: string | null;
  hasPendingTrade: boolean;
  createdAt: string;
}

export interface Trade {
  id: string;
  assetId: string;
  assetName: string;
  assetSymbol: string | null;
  kind: TradeKind;
  quantity: number;
  unitPrice: number;
  total: number;
  currency: Currency;
  walletId: string | null;
  walletCurrency: Currency | null;
  walletAmount: number | null;
  costRemoved: number;
  realizedGain: number;
  counterPrice: number | null;
  occurredAt: string;
  description: string | null;
  status: TradeStatus;
  rejectionReason: string | null;
  createdAt: string;
}

export interface AssetPrice {
  id: string;
  side: PriceSide;
  price: number;
  occurredAt: string;
  source: PriceSource;
  tradeId: string | null;
}

export interface InvestmentsTotal {
  currency: Currency;
  value: number;
  cost: number;
  unrealizedGain: number;
  realizedGain: number;
}

export interface InvestmentsBucket {
  start: string;
  value: number;
  cost: number;
}

export interface InvestmentsReport {
  currency: Currency;
  currencies: Currency[];
  granularity: ReportGranularity;
  buckets: InvestmentsBucket[];
  assetValues: { assetId: string; name: string; symbol: string | null; value: number }[];
  realizedGain: number;
  /** Value and cost of the holdings just before the period starts. */
  openingValue: number;
  openingCost: number;
}

export interface CreateAssetRequest {
  name: string;
  symbol?: string | null;
  type: AssetType;
  currency: Currency;
}

/** Buy, sell or already owned holding. `walletAmount` is required when the wallet's currency differs from the asset's. */
export interface TradeRequest {
  assetId: string;
  quantity: number;
  unitPrice: number;
  walletId?: string | null;
  walletAmount?: number | null;
  /** Buy and opening: the current sell price. Sell: use `buyPrice`. */
  sellPrice?: number | null;
  buyPrice?: number | null;
  occurredAt?: string | null;
  description?: string | null;
}

export type ReportFileType = 'LedgerAudit';
export type ReportFileStatus = 'Pending' | 'Completed' | 'Failed' | 'Expired';

/** A report generated in the background as a file, kept for a few days. */
export interface ReportFile {
  id: string;
  type: ReportFileType;
  from: string;
  to: string;
  /** IANA time zone of the period and of the dates in the file. */
  timeZone: string;
  language: string;
  /** Empty: everything. */
  walletIds: string[];
  status: ReportFileStatus;
  /** A stable code (e.g. "report.timed_out"), translated with `codeMessage`. */
  failureReason: string | null;
  fileName: string;
  sizeBytes: number | null;
  createdAt: string;
  completedAt: string | null;
  expiresAt: string | null;
}

export interface ReportFileRequest {
  type: ReportFileType;
  from: string;
  to: string;
  timeZone: string;
  language: string;
  walletIds?: string[];
}
