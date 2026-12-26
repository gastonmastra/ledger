import { expect, test } from '@playwright/test';
import { login, selectOptionContaining, unique } from './helpers';

test.describe('Ledger web: analysis', () => {
  test('shows the spending of the month and opens the movements of a category', async ({ page }) => {
    await login(page);
    const dialog = page.getByRole('dialog');
    const walletName = unique('E2E analysis');
    const categoryName = unique('E2E food');
    const description = unique('E2E dinner');

    await page.goto('categories');
    await page.getByRole('button', { name: 'New category' }).first().click();
    await dialog.getByLabel('Name').fill(categoryName);
    await dialog.getByRole('button', { name: 'Create' }).click();
    await expect(page.getByText(categoryName)).toBeVisible();

    await page.goto('wallets');
    await page.getByRole('button', { name: 'New wallet' }).click();
    await dialog.getByLabel('Name').fill(walletName);
    await dialog.getByLabel('Opening balance').fill('100');
    await dialog.getByRole('button', { name: 'Create' }).click();
    await expect(page.getByRole('row', { name: new RegExp(walletName) })).toContainText('Active');

    await page.goto('transactions');
    await page.getByRole('button', { name: 'Expense' }).click();
    await selectOptionContaining(dialog.getByLabel('Wallet'), walletName);
    await dialog.getByLabel(/Amount/).fill('12.5');
    await dialog.getByLabel('Category').selectOption({ label: categoryName });
    await dialog.getByLabel('Description').fill(description);
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(page.getByText('Expense recorded.')).toBeVisible();

    await page.getByRole('link', { name: 'Analysis' }).first().click();
    await expect(page.getByRole('heading', { name: 'Analysis' })).toBeVisible();
    await page.getByLabel('Currency').selectOption('EUR');
    await expect(page.getByRole('row', { name: new RegExp(categoryName) })).toContainText('12.50');
    await expect(page.getByRole('heading', { name: 'What changed it' })).toBeVisible();

    // The calculator: 1,000 with 400 already saved, at 250 a month.
    await page.getByLabel('I need').fill('1000');
    await page.getByLabel('Already saved').fill('400');
    await page.getByLabel('Saved each month').fill('250');
    await expect(page.getByText('In 3 months')).toBeVisible();
    await page.getByLabel('Saved each month').fill('0');
    await expect(page.getByText('You will not get there at this pace.')).toBeVisible();

    await page.getByRole('link', { name: categoryName }).click();
    await expect(page).toHaveURL(/\/transactions\?category=.+&from=\d{4}-\d{2}-01&to=\d{4}-\d{2}-\d{2}$/);
    await expect(page.getByText(`Category: ${categoryName}`)).toBeVisible();
    await expect(page.getByText(description).first()).toBeVisible();
  });
});
