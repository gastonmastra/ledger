import { difference, monthDays, monthKey, savingsRate, shiftMonth } from './comparison';

describe('comparison', () => {
  it('gives the difference and its ratio', () => {
    expect(difference(120, 100)).toEqual({ amount: 20, ratio: 0.2 });
    expect(difference(50, 100)).toEqual({ amount: -50, ratio: -0.5 });
    expect(difference(0.3, 0.1).amount).toBe(0.2);
  });

  it('has no ratio when the reference is zero or negative', () => {
    expect(difference(20, 0)).toEqual({ amount: 20, ratio: null });
    expect(difference(20, -10)).toEqual({ amount: 30, ratio: null });
  });

  it('has no savings rate without income', () => {
    expect(savingsRate(1000, 750)).toBe(0.25);
    expect(savingsRate(100, 150)).toBe(-0.5);
    expect(savingsRate(0, 150)).toBeNull();
  });

  it('moves between months and knows their days', () => {
    expect(monthKey(new Date(2026, 0, 31))).toBe('2026-01');
    expect(shiftMonth('2026-12', 1)).toBe('2027-01');
    expect(shiftMonth('2026-01', -1)).toBe('2025-12');
    expect(monthDays('2028-02')).toEqual({ from: '2028-02-01', to: '2028-02-29' });
  });
});
