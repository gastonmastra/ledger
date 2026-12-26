import { InvestmentsReport, Report } from '../../core/api/models';
import { netWorthChange } from './net-worth-change';

const report = (openingNetWorth: number, netWorth: number, totalIncome = 0, totalExpenses = 0): Report => ({
  currency: 'EUR', currencies: ['EUR'], granularity: 'Day', totalIncome, totalExpenses, openingNetWorth,
  buckets: [{ start: '2026-12-01T00:00:00Z', income: 0, expenses: 0, netWorth, wallets: netWorth, owedToMe: 0, iOwe: 0 }],
  spendingByCategory: [], walletBalances: [],
});
const investments = (openingValue: number, openingCost: number, value: number, cost: number, realizedGain = 0): InvestmentsReport => ({
  currency: 'EUR', currencies: ['EUR'], granularity: 'Day', openingValue, openingCost, realizedGain, assetValues: [],
  buckets: [{ start: '2026-12-01T00:00:00Z', value, cost }],
});
const none = investments(0, 0, 0, 0);

describe('netWorthChange', () => {
  it('buying an asset whose price does not move changes nothing', () => {
    expect(netWorthChange(report(1000, 800), investments(0, 0, 200, 200))).toEqual({
      start: 1000, end: 1000, total: 0, savings: 0, investments: 0, other: 0,
    });
  });

  it('separates savings, investments and the rest, which add up to the total', () => {
    // Saved 300, the assets went up 50 and an adjustment took 20 away.
    const change = netWorthChange(report(1000, 1280, 500, 200), investments(400, 350, 450, 350));

    expect(change).toEqual({ start: 1400, end: 1730, total: 330, savings: 300, investments: 50, other: -20 });
    expect(change.savings + change.investments + change.other).toBe(change.total);
  });

  it('counts the gain of a sale once', () => {
    // Bought at 100, worth 120 at the start, sold at 150.
    expect(netWorthChange(report(0, 150), investments(120, 100, 0, 0, 50))).toMatchObject({
      total: 30, investments: 30, other: 0,
    });
  });

  it('something already owned is not a gain', () => {
    expect(netWorthChange(report(0, 0), investments(0, 0, 90, 80))).toMatchObject({ total: 90, investments: 10, other: 80 });
  });

  it('ignores rounding noise', () => {
    expect(netWorthChange(report(0.1, 0.3, 0.2), none)).toMatchObject({ total: 0.2, savings: 0.2, other: 0 });
  });
});
