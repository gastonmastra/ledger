export type GoalResult =
  | { status: 'reached' }
  /** Nothing is saved each month, or so little that a date would mean nothing. */
  | { status: 'never' }
  | { status: 'months'; months: number; date: Date };

/** Beyond a hundred years there is no useful date. */
const MAX_MONTHS = 1200;

/**
 * When a goal is reached saving the same every month: (target − saved) / monthly, rounded up.
 * Null while something is missing or is not a valid amount.
 */
export function goalResult(
  target: number | null,
  saved: number | null,
  monthly: number | null,
  today: Date = new Date(),
): GoalResult | null {
  if (target === null || target <= 0 || (saved ?? 0) < 0) return null;

  // In cents: 1.1 / 0.1 is not exactly 11.
  const missing = cents(target) - cents(saved ?? 0);
  if (missing <= 0) return { status: 'reached' };
  if (monthly === null) return null;
  if (cents(monthly) <= 0) return { status: 'never' };

  const months = Math.ceil(missing / cents(monthly));
  if (months > MAX_MONTHS) return { status: 'never' };

  return { status: 'months', months, date: new Date(today.getFullYear(), today.getMonth() + months, 1) };
}

function cents(amount: number): number {
  return Math.round(amount * 100);
}
