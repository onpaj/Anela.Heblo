import { test, expect } from '@playwright/test';
import { navigateToCatalog } from '../helpers/e2e-auth-helper';
import { TestCatalogItems } from '../fixtures/test-data';

test.describe('Catalog Product Recommendations Tab', () => {
  test.beforeEach(async ({ page }) => {
    await navigateToCatalog(page);
  });

  test('should add, edit and delete a recommendation', async ({ page }) => {
    test.setTimeout(90000);

    const testProduct = TestCatalogItems.darkovyBalicek;
    if (!testProduct || testProduct.type !== 'Produkt') {
      throw new Error('Test fixture darkovyBalicek (type Produkt) is missing from TestCatalogItems');
    }

    const stamp = Date.now();
    const initialText = `E2E doporučení ${stamp}`;
    const editedText = `${initialText} upraveno`;

    // Open the product detail
    await page.waitForSelector('table', { timeout: 15000 });
    const typeDropdown = page.locator('select').filter({ hasText: 'Všechny typy' }).first();
    await typeDropdown.selectOption({ label: 'Produkt' });
    await page.waitForTimeout(2000);

    const productRow = page.locator('tbody tr').filter({ hasText: testProduct.code }).first();
    await expect(productRow).toBeVisible({ timeout: 10000 });
    await productRow.click();

    // Open the Doporučení tab
    const recommendationsTab = page.getByRole('button', { name: 'Doporučení', exact: true });
    await expect(recommendationsTab).toBeVisible({ timeout: 10000 });
    await recommendationsTab.click();

    // Add a recommendation with two keywords
    await page.getByRole('button', { name: 'Přidat doporučení', exact: true }).click();
    const dialog = page.getByRole('dialog');
    await expect(dialog).toBeVisible();
    await dialog.getByLabel('Doporučení', { exact: true }).fill(initialText);
    const keywordInput = dialog.getByLabel('Klíčová slova', { exact: true });
    await keywordInput.fill('e2e');
    await keywordInput.press('Enter');
    await keywordInput.fill('test');
    await keywordInput.press('Enter');
    await dialog.getByRole('button', { name: 'Uložit', exact: true }).click();
    await expect(dialog).toBeHidden({ timeout: 10000 });

    // It is listed, with its keywords
    const card = page.locator('div.border.rounded-lg').filter({ hasText: initialText }).first();
    await expect(card).toBeVisible({ timeout: 10000 });
    await expect(card.getByText('e2e', { exact: true })).toBeVisible();
    await expect(card.getByText('test', { exact: true })).toBeVisible();

    // Edit the text
    await card.getByRole('button', { name: 'Upravit doporučení', exact: true }).click();
    const editDialog = page.getByRole('dialog');
    await editDialog.getByLabel('Doporučení', { exact: true }).fill(editedText);
    await editDialog.getByRole('button', { name: 'Uložit', exact: true }).click();
    await expect(editDialog).toBeHidden({ timeout: 10000 });

    const editedCard = page.locator('div.border.rounded-lg').filter({ hasText: editedText }).first();
    await expect(editedCard).toBeVisible({ timeout: 10000 });
    await expect(editedCard.getByText(/Upraveno/)).toBeVisible();

    // Delete it via the inline confirm
    await editedCard.getByRole('button', { name: 'Smazat doporučení', exact: true }).click();
    await expect(editedCard.getByText('Opravdu smazat?')).toBeVisible();
    await editedCard.getByRole('button', { name: 'Smazat', exact: true }).click();

    await expect(page.getByText(editedText)).toHaveCount(0, { timeout: 10000 });
  });
});
