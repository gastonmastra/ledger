import { goalResult } from './goal';

const today = new Date(2026, 11, 31);

describe('goalResult', () => {
  it('rounds the months up and gives the month it is reached', () => {
    expect(goalResult(1000, 100, 300, today)).toEqual({ status: 'months', months: 3, date: new Date(2027, 2, 1) });
    expect(goalResult(1000, 0, 300, today)).toMatchObject({ months: 4 });
  });

  it('has no rounding errors with decimals', () => {
    expect(goalResult(1.1, 0, 0.1, today)).toMatchObject({ months: 11 });
  });

  it('gives no date when nothing is saved', () => {
    expect(goalResult(1000, 0, 0, today)).toEqual({ status: 'never' });
    expect(goalResult(1000, 0, -50, today)).toEqual({ status: 'never' });
    expect(goalResult(1_000_000, 0, 0.01, today)).toEqual({ status: 'never' });
  });

  it('says when it is already reached, whatever is saved each month', () => {
    expect(goalResult(1000, 1000, -50, today)).toEqual({ status: 'reached' });
    expect(goalResult(1000, 1200, null, today)).toEqual({ status: 'reached' });
  });

  it('waits for the amounts', () => {
    expect(goalResult(null, 0, 100, today)).toBeNull();
    expect(goalResult(0, 0, 100, today)).toBeNull();
    expect(goalResult(1000, null, null, today)).toBeNull();
    expect(goalResult(1000, -1, 100, today)).toBeNull();
  });
});
