import { InvestmentsBucket, ReportBucket } from '../../core/api/models';

/**
 * The lines of the "Net worth over time" chart: each part on its own, and their sum. The buckets that have not
 * started yet are null, so that the lines stop today while the axis shows the whole period.
 */
export interface NetWorthSeries {
  /** Money in wallets (pending settlements included). */
  wallets: (number | null)[];
  owedToMe: (number | null)[];
  /** What I owe, as negative values (it lowers the net worth). */
  iOwe: (number | null)[];
  /** Market value of the investments; null when there are none in the period. */
  investments: (number | null)[] | null;
  /** wallets + owed to me − I owe + investments. */
  total: (number | null)[];
}

/**
 * Splits the net worth of every bucket into its parts. The investments buckets must be the same periods as
 * the report's (same request); otherwise they are left out.
 */
export function netWorthSeries(
  buckets: ReportBucket[],
  investments: InvestmentsBucket[] | null,
  now: Date = new Date(),
): NetWorthSeries {
  const aligned = investments && investments.length === buckets.length ? investments : null;
  const value = (i: number) => aligned?.[i].value ?? 0;

  return {
    wallets: untilNow(buckets, (b) => b.wallets, now),
    owedToMe: untilNow(buckets, (b) => b.owedToMe, now),
    iOwe: untilNow(buckets, (b) => (b.iOwe === 0 ? 0 : -b.iOwe), now),
    investments: aligned && untilNow(aligned, (b) => b.value, now),
    total: untilNow(buckets, (b, i) => b.wallets + b.owedToMe - b.iOwe + value(i), now),
  };
}

/** The value of every bucket; null for those that start after now. */
export function untilNow<T extends { start: string }>(
  buckets: T[],
  value: (bucket: T, index: number) => number,
  now: Date = new Date(),
): (number | null)[] {
  return buckets.map((bucket, i) => (new Date(bucket.start).getTime() > now.getTime() ? null : value(bucket, i)));
}
